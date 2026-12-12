using System.Security.Cryptography;

namespace CtxDrop.Core;

/// <summary>Explicit local model identity checks. A hash does not establish model trust or redistribution rights.</summary>
internal static class LocalModelIdentity
{
    internal static async Task<string> VerifyAsync(string path, string expected, long maximumBytes, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path) || expected.Length != 64 || expected.Any(c => !Uri.IsHexDigit(c)))
            throw new ToolException("Supply an existing absolute local model file and its full expected SHA-256.");
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (file.Length < 1 || file.Length > maximumBytes) throw new ToolException("The local model exceeds the supported byte limit.");
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
        if (!hash.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new ToolException("The local model SHA-256 does not match the expected identity.");
        return hash;
    }
}
