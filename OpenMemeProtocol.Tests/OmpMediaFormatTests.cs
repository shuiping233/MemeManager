using OpenMemeProtocol.Abstractions;
using Xunit;

namespace OpenMemeProtocol.Tests;

public class OmpMediaFormatTests
{
    [Fact]
    public void DetectFromHeader_RecognizesStandardFormats()
    {
        Assert.Equal(OmpMediaKind.Png, OmpMediaFormat.DetectFromHeader([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.Equal(OmpMediaKind.Jpeg, OmpMediaFormat.DetectFromHeader([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal(OmpMediaKind.Gif, OmpMediaFormat.DetectFromHeader("GIF89a..."u8));
        Assert.Equal(OmpMediaKind.WebP, OmpMediaFormat.DetectFromHeader("RIFF\0\0\0\0WEBP"u8));
        Assert.Equal(OmpMediaKind.Bmp, OmpMediaFormat.DetectFromHeader("BM\0\0"u8));
        Assert.Equal(OmpMediaKind.AvifOrHeif, OmpMediaFormat.DetectFromHeader([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f']));
    }

    [Fact]
    public void DetectFromHeader_BlocksDangerousPayloads()
    {
        Assert.Equal(OmpMediaKind.DangerousBlocked, OmpMediaFormat.DetectFromHeader("MZ\x90\0"u8));
        Assert.Equal(OmpMediaKind.DangerousBlocked, OmpMediaFormat.DetectFromHeader([0x7F, (byte)'E', (byte)'L', (byte)'F']));
        Assert.Equal(OmpMediaKind.DangerousBlocked, OmpMediaFormat.DetectFromHeader("  <svg xmlns='...'>"u8));
        Assert.Equal(OmpMediaKind.DangerousBlocked, OmpMediaFormat.DetectFromHeader("<!DOCTYPE html>"u8));
        Assert.Equal(OmpMediaKind.DangerousBlocked, OmpMediaFormat.DetectFromHeader("<?xml version='1.0'?>"u8));
    }
}
