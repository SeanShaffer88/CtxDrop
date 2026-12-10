namespace CtxDrop.Core;

/// <summary>
/// The name math behind <c>file.rename</c>: find and replace inside a file's stem (the
/// name without its extension). Pure — no disk — so every rule is unit-testable: the
/// handler turns an <see cref="Ok"/> result into a planned move and a
/// <see cref="SkipReason"/> result into a skipped job with that plain reason.
/// </summary>
public static class FileRename
{
    /// <summary>The outcome of one transform: the new stem, or the reason there is none.</summary>
    public sealed record Result(string? NewStem, string? SkipReason)
    {
        public bool Ok => NewStem is not null;
    }

    public static Result Transform(string stem, string find, string? replace)
    {
        if (string.IsNullOrEmpty(find))
            return new(null, "Enter the text to find.");
        if (!stem.Contains(find, StringComparison.Ordinal))
            return new(null, $"The name does not contain '{find}'.");
        var next = stem.Replace(find, replace ?? "", StringComparison.Ordinal);
        if (next == stem)
            return new(null, "The name would not change.");
        if (string.IsNullOrWhiteSpace(next))
            return new(null, "That would leave the file with no name.");
        var at = next.IndexOfAny(Path.GetInvalidFileNameChars());
        if (at >= 0)
            return new(null, $"The new name has a character Windows does not allow: '{next[at]}'.");
        if (next.EndsWith('.') || next.EndsWith(' '))
            return new(null, "The new name cannot end with a dot or a space.");
        return new(next, null);
    }
}
