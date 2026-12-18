using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenMemeProtocol.Abstractions;

public static partial class OmpValidation
{
    private const string SplitPartPattern = @"^(.+)\.part(\d{3,4})\.omp$";

    [GeneratedRegex(SplitPartPattern, RegexOptions.CultureInvariant)]
    private static partial Regex SplitPartRegex();

    public static bool IsValidSha256(ReadOnlySpan<char> value)
    {
        if (value.Length != 64)
            return false;

        foreach (char c in value)
        {
            if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Validates ^images/[0-9a-f]{64}(\.[a-z0-9]{1,16})?$ without regex backtracking.
    /// </summary>
    public static bool IsValidImageFilePath(ReadOnlySpan<char> filepath, out ReadOnlySpan<char> sha256Part)
    {
        sha256Part = default;
        if (!filepath.StartsWith(OmpConstants.ImagesDirectoryPrefix, StringComparison.Ordinal))
            return false;

        var fileName = filepath[OmpConstants.ImagesDirectoryPrefix.Length..];
        if (fileName.Length < 64)
            return false;

        var hash = fileName[..64];
        if (!IsValidSha256(hash))
            return false;

        var ext = fileName[64..];
        if (!ext.IsEmpty)
        {
            if (ext[0] != '.' || ext.Length < 2 || ext.Length > 17)
                return false;

            for (int i = 1; i < ext.Length; i++)
            {
                char c = ext[i];
                if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'z')))
                    return false;
            }
        }

        sha256Part = hash;
        return true;
    }

    public static bool IsValidComponentKey(ReadOnlySpan<char> key)
    {
        int slashIdx = key.IndexOf('/');
        if (slashIdx <= 0 || slashIdx == key.Length - 1)
            return false;

        var ns = key[..slashIdx];
        var name = key[(slashIdx + 1)..];
        return IsValidComponentSegment(ns) && IsValidComponentSegment(name);
    }

    public static bool TryParseSplitPartFileName(string? fileName, out string baseName, out int partNumber)
    {
        baseName = string.Empty;
        partNumber = 0;
        if (string.IsNullOrEmpty(fileName))
            return false;

        var match = SplitPartRegex().Match(fileName);
        if (!match.Success)
            return false;

        var digits = match.Groups[2].Value;
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
            return false;

        if (parsed < 1 || parsed > OmpConstants.MaxSplitParts)
            return false;

        if (parsed < 1000 && digits.Length != 3)
            return false;

        if (parsed >= 1000 && digits.Length != 4)
            return false;

        baseName = match.Groups[1].Value;
        partNumber = parsed;
        return true;
    }

    public static string FormatSplitPartFileName(string baseName, int partNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        if (partNumber < 1 || partNumber > OmpConstants.MaxSplitParts)
            throw new ArgumentOutOfRangeException(nameof(partNumber), partNumber, $"Part number must be between 1 and {OmpConstants.MaxSplitParts}.");

        return partNumber < 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{baseName}.part{partNumber:D3}{OmpConstants.PackageExtension}")
            : string.Create(CultureInfo.InvariantCulture, $"{baseName}.part{partNumber}{OmpConstants.PackageExtension}");
    }

    public static string NormalizeTextNfc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return value.Trim().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Strips C0/C1 control characters and Unicode Bidi override characters for display safety.
    /// </summary>
    public static string SanitizeDisplayText(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        StringBuilder? sb = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (IsUnsafeControlOrBidi(c))
            {
                sb ??= new StringBuilder(value.Length).Append(value, 0, i);
                continue;
            }
            sb?.Append(c);
        }

        return sb?.ToString() ?? value;
    }

    private static bool IsValidComponentSegment(ReadOnlySpan<char> segment)
    {
        foreach (char c in segment)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-';
            if (!ok)
                return false;
        }
        return true;
    }

    private static bool IsUnsafeControlOrBidi(char c) =>
        c < 0x20 ||
        c == 0x7F ||
        (c >= 0x80 && c <= 0x9F) ||
        c is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or
             '\u2066' or '\u2067' or '\u2068' or '\u2069' or
             '\u200E' or '\u200F';
}
