using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace CtxDrop.Core;

/// <summary>YAML formatting through parsing events. Never deserializes objects or expands aliases.</summary>
public static class YamlFormatting
{
    /// <summary>Formats to block or compact flow YAML. Comments are removed; values and explicit standard tags remain.</summary>
    public static string Format(string text, bool compact, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (text.Length > TextUtilities.MaxInputChars) throw new ToolException("This action accepts at most 4 million text characters.");
        var parser = new Parser(new StringReader(text));
        using var output = new LimitedWriter(ct);
        var settings = new EmitterSettings(2, int.MaxValue, false, 1024, newLine: "\n");
        var emitter = new Emitter(output, settings);
        int depth = 0, count = 0;
        try
        {
            // Event-only round trip follows the pinned library's Core/Events constructors.
            // https://github.com/YamlDotNet/YamlDotNet/tree/v18.1.1/YamlDotNet/Core/Events
            while (parser.MoveNext())
            {
                ct.ThrowIfCancellationRequested();
                if (++count > 100000) throw new ToolException("The YAML file exceeds 100000 events.");
                var value = parser.Current!;
                depth += value.NestingIncrease;
                if (depth > 64) throw new ToolException("YAML nesting exceeds 64 levels.");
                if (value is AnchorAlias || value is NodeEvent node && !node.Anchor.IsEmpty)
                    throw new ToolException("YAML anchors and aliases are not supported by this formatter.");
                if (value is NodeEvent tagged && !tagged.Tag.IsEmpty && !tagged.Tag.IsNonSpecific
                    && !tagged.Tag.Value.StartsWith("tag:yaml.org,2002:", StringComparison.Ordinal))
                    throw new ToolException("Custom YAML tags are not supported by this formatter.");
                value = value switch
                {
                    MappingStart map => new MappingStart(map.Anchor, map.Tag, map.IsImplicit, compact ? MappingStyle.Flow : MappingStyle.Block),
                    SequenceStart sequence => new SequenceStart(sequence.Anchor, sequence.Tag, sequence.IsImplicit, compact ? SequenceStyle.Flow : SequenceStyle.Block),
                    Scalar scalar when compact && scalar.Style is ScalarStyle.Literal or ScalarStyle.Folded =>
                        new Scalar(scalar.Anchor, scalar.Tag, scalar.Value, ScalarStyle.DoubleQuoted, scalar.IsPlainImplicit, scalar.IsQuotedImplicit),
                    _ => value,
                };
                emitter.Emit(value);
            }
        }
        catch (YamlException ex) { throw new ToolException("Not valid YAML: " + ex.Message); }
        return output.ToString();
    }

    sealed class LimitedWriter(CancellationToken ct) : TextWriter
    {
        readonly StringBuilder _text = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value)
        {
            ct.ThrowIfCancellationRequested();
            if (_text.Length >= TextUtilities.MaxOutputChars) throw new ToolException("The formatted YAML is too large.");
            _text.Append(value);
        }
        public override void Write(string? value) { if (value is not null) foreach (char c in value) Write(c); }
        public override void Write(char[] buffer, int index, int count) { foreach (char c in buffer.AsSpan(index, count)) Write(c); }
        public override string ToString() => _text.ToString();
    }
}
