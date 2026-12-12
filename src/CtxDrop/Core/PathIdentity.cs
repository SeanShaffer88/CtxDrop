namespace CtxDrop.Core;

/// <summary>Lexical path comparison follows the host's case rules. It does not resolve links or compare filesystem file IDs.</summary>
public static class PathIdentity
{
    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
