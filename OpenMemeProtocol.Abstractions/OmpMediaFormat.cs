namespace OpenMemeProtocol.Abstractions;

public enum OmpMediaKind
{
    Unknown = 0,
    Png = 1,
    Jpeg = 2,
    Gif = 3,
    WebP = 4,
    Bmp = 5,
    Tiff = 6,
    AvifOrHeif = 7,
    DangerousBlocked = 99
}

public static class OmpMediaFormat
{
    public static OmpMediaKind DetectFromHeader(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
            return OmpMediaKind.Unknown;

        if (LooksLikeDangerousPayload(header))
            return OmpMediaKind.DangerousBlocked;

        if (header.Length >= 8 &&
            header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
            header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            return OmpMediaKind.Png;
        }

        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return OmpMediaKind.Jpeg;

        if (header.Length >= 6 &&
            header[0] == (byte)'G' && header[1] == (byte)'I' && header[2] == (byte)'F' &&
            header[3] == (byte)'8' && (header[4] == (byte)'7' || header[4] == (byte)'9') && header[5] == (byte)'a')
        {
            return OmpMediaKind.Gif;
        }

        if (header.Length >= 12 &&
            header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
            header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P')
        {
            return OmpMediaKind.WebP;
        }

        if (header.Length >= 2 && header[0] == (byte)'B' && header[1] == (byte)'M')
            return OmpMediaKind.Bmp;

        if (header.Length >= 4 &&
            ((header[0] == 0x49 && header[1] == 0x49 && header[2] == 0x2A && header[3] == 0x00) ||
             (header[0] == 0x4D && header[1] == 0x4D && header[2] == 0x00 && header[3] == 0x2A)))
        {
            return OmpMediaKind.Tiff;
        }

        if (header.Length >= 12 &&
            header[4] == (byte)'f' && header[5] == (byte)'t' && header[6] == (byte)'y' && header[7] == (byte)'p')
        {
            var brand = header.Slice(8, 4);
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8) ||
                brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) ||
                brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8))
            {
                return OmpMediaKind.AvifOrHeif;
            }
        }

        return OmpMediaKind.Unknown;
    }

    public static bool IsAllowedStandardMedia(OmpMediaKind kind) =>
        kind != OmpMediaKind.DangerousBlocked && kind != OmpMediaKind.Unknown;

    private static bool LooksLikeDangerousPayload(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 2 && header[0] == (byte)'M' && header[1] == (byte)'Z')
            return true;

        if (header.Length >= 4 && header[0] == 0x7F && header[1] == (byte)'E' && header[2] == (byte)'L' && header[3] == (byte)'F')
            return true;

        if (header.Length >= 4 && header[0] == (byte)'#' && header[1] == (byte)'!')
            return true;

        var trimmed = TrimLeadingAsciiWhitespace(header);
        if (StartsWithAsciiIgnoreCase(trimmed, "<svg"u8) ||
            StartsWithAsciiIgnoreCase(trimmed, "<?xml"u8) ||
            StartsWithAsciiIgnoreCase(trimmed, "<!doctype html"u8) ||
            StartsWithAsciiIgnoreCase(trimmed, "<html"u8) ||
            StartsWithAsciiIgnoreCase(trimmed, "<script"u8))
        {
            return true;
        }

        return false;
    }

    private static bool StartsWithAsciiIgnoreCase(ReadOnlySpan<byte> data, ReadOnlySpan<byte> lowerAsciiPrefix)
    {
        if (data.Length < lowerAsciiPrefix.Length)
            return false;

        for (int i = 0; i < lowerAsciiPrefix.Length; i++)
        {
            byte b = data[i];
            if (b is >= (byte)'A' and <= (byte)'Z')
                b = (byte)(b + 32);
            if (b != lowerAsciiPrefix[i])
                return false;
        }
        return true;
    }

    private static ReadOnlySpan<byte> TrimLeadingAsciiWhitespace(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            bytes = bytes[3..];

        int i = 0;
        while (i < bytes.Length && bytes[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            i++;
        return bytes[i..];
    }
}
