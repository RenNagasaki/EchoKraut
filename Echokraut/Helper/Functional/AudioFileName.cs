using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Echokraut.Helper.Functional;

/// <summary>
/// File name stem of a generated WAV. Texts up to <see cref="MaxStemLength"/> normalized chars keep
/// the plain normalized name; longer texts get a prefix, '_' and a hash of the full normalized text,
/// so two long lines of one NPC never share a file.
/// </summary>
public static partial class AudioFileName
{
    public const int MaxStemLength = 120;
    public const int HashedPrefixLength = 111;
    public const int HashLength = 8;

    [GeneratedRegex(@"_\d+$")]
    private static partial Regex ImportSuffixRegex();

    public static string Normalize(string text)
    {
        var parts = text.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries);
        return string.Join("", parts).ToLower().Replace(" ", "").Replace(".", "").Replace("!", "").Replace(",", "").Replace("-", "").Replace("_", "");
    }

    public static string Stem(string text)
    {
        var normalized = Normalize(text);
        if (normalized.Length <= MaxStemLength)
            return normalized;

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        return $"{normalized[..HashedPrefixLength]}_{hash[..HashLength]}";
    }

    /// <summary>
    /// True for a stem the pre-hash naming truncated to <see cref="MaxStemLength"/> chars, also with
    /// the numeric suffix an <c>.ekpack</c> import appends on a name clash. Shape only: an untruncated
    /// text of exactly that length looks the same.
    /// </summary>
    public static bool IsLegacyTruncatedStem(string stem)
    {
        var core = ImportSuffixRegex().Replace(stem, "", 1);
        return core.Length == MaxStemLength && !core.Contains('_');
    }
}
