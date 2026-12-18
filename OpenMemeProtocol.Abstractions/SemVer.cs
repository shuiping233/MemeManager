using System.Globalization;

namespace OpenMemeProtocol.Abstractions;

public readonly record struct SemVer(
    int Major,
    int Minor,
    int Patch,
    string? PreRelease = null,
    string? BuildMetadata = null) : IComparable<SemVer>
{
    /// <summary>
    /// Parses strict SemVer 2.0.0 (MAJOR.MINOR.PATCH[-PRERELEASE][+BUILD]). Shorthand like "1.0" is rejected.
    /// </summary>
    public static bool TryParse(string? input, out SemVer version)
    {
        version = default;
        if (string.IsNullOrEmpty(input))
            return false;

        var span = input.AsSpan();
        string? build = null;
        int plusIdx = span.IndexOf('+');
        if (plusIdx >= 0)
        {
            var buildSpan = span[(plusIdx + 1)..];
            if (!IsValidDotSeparatedIdentifiers(buildSpan, allowLeadingZeroDigits: true))
                return false;
            build = buildSpan.ToString();
            span = span[..plusIdx];
        }

        string? pre = null;
        int dashIdx = span.IndexOf('-');
        if (dashIdx >= 0)
        {
            var preSpan = span[(dashIdx + 1)..];
            if (!IsValidDotSeparatedIdentifiers(preSpan, allowLeadingZeroDigits: false))
                return false;
            pre = preSpan.ToString();
            span = span[..dashIdx];
        }

        int dot1 = span.IndexOf('.');
        if (dot1 <= 0)
            return false;
        var rest = span[(dot1 + 1)..];
        int dot2 = rest.IndexOf('.');
        if (dot2 <= 0)
            return false;

        var majorSpan = span[..dot1];
        var minorSpan = rest[..dot2];
        var patchSpan = rest[(dot2 + 1)..];

        if (!TryParseNumericCorePart(majorSpan, out int major) ||
            !TryParseNumericCorePart(minorSpan, out int minor) ||
            !TryParseNumericCorePart(patchSpan, out int patch))
        {
            return false;
        }

        version = new SemVer(major, minor, patch, pre, build);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        if (PreRelease is null && other.PreRelease is null) return 0;
        if (PreRelease is null) return 1;
        if (other.PreRelease is null) return -1;
        return string.CompareOrdinal(PreRelease, other.PreRelease);
    }

    public override string ToString()
    {
        var core = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
        if (PreRelease is not null)
            core += "-" + PreRelease;
        if (BuildMetadata is not null)
            core += "+" + BuildMetadata;
        return core;
    }

    private static bool TryParseNumericCorePart(ReadOnlySpan<char> part, out int value)
    {
        value = 0;
        if (part.IsEmpty)
            return false;
        if (part.Length > 1 && part[0] == '0')
            return false;
        foreach (char c in part)
        {
            if (c is < '0' or > '9')
                return false;
        }
        return int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidDotSeparatedIdentifiers(ReadOnlySpan<char> span, bool allowLeadingZeroDigits)
    {
        if (span.IsEmpty)
            return false;

        int start = 0;
        while (start <= span.Length)
        {
            int relDot = span[start..].IndexOf('.');
            var segment = relDot < 0 ? span[start..] : span.Slice(start, relDot);
            if (segment.IsEmpty)
                return false;

            bool allDigits = true;
            foreach (char c in segment)
            {
                bool isDigit = c is >= '0' and <= '9';
                bool isAllowed = isDigit || c is >= 'a' and <= 'z' || c is >= 'A' and <= 'Z' || c == '-';
                if (!isAllowed)
                    return false;
                if (!isDigit)
                    allDigits = false;
            }

            if (!allowLeadingZeroDigits && allDigits && segment.Length > 1 && segment[0] == '0')
                return false;

            if (relDot < 0)
                break;
            start += relDot + 1;
        }

        return true;
    }
}
