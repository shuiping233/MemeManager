using OpenMemeProtocol.Abstractions;
using Xunit;

namespace OpenMemeProtocol.Tests;

public class OmpValidationTests
{
    private const string SampleHash = "59e4d4309f0259e63f4f3359dc04dc4da9b32caf3abf1fb34003e5de26fee0e8";

    [Fact]
    public void IsValidSha256_ValidAndInvalidCases()
    {
        Assert.True(OmpValidation.IsValidSha256(SampleHash));
        Assert.False(OmpValidation.IsValidSha256(SampleHash.ToUpperInvariant()));
        Assert.False(OmpValidation.IsValidSha256(SampleHash.AsSpan()[..63]));
        Assert.False(OmpValidation.IsValidSha256(SampleHash + "a"));
        Assert.False(OmpValidation.IsValidSha256(new string('g', 64)));
    }

    [Theory]
    [InlineData($"images/{SampleHash}.jpg", true)]
    [InlineData($"images/{SampleHash}", true)]
    [InlineData($"images/{SampleHash}.webp", true)]
    [InlineData($"images/{SampleHash}.JPG", false)]
    [InlineData($"Images/{SampleHash}.jpg", false)]
    [InlineData($"images\\{SampleHash}.jpg", false)]
    [InlineData($"images/sub/{SampleHash}.jpg", false)]
    [InlineData($"images/short.jpg", false)]
    public void IsValidImageFilePath_ValidatesFormat(string path, bool expected)
    {
        bool actual = OmpValidation.IsValidImageFilePath(path, out var sha);
        Assert.Equal(expected, actual);
        if (expected)
            Assert.Equal(SampleHash, sha.ToString());
    }

    [Theory]
    [InlineData("OMP/metadata", true)]
    [InlineData("com.mememanager/ocr_v1", true)]
    [InlineData("OMP", false)]
    [InlineData("/metadata", false)]
    [InlineData("OMP/", false)]
    [InlineData("OMP/a/b", false)]
    [InlineData("OMP/bad key", false)]
    public void IsValidComponentKey_ValidatesNamespace(string key, bool expected)
    {
        Assert.Equal(expected, OmpValidation.IsValidComponentKey(key));
    }

    [Theory]
    [InlineData("memes.part001.omp", true, "memes", 1)]
    [InlineData("memes.part999.omp", true, "memes", 999)]
    [InlineData("memes.part1000.omp", true, "memes", 1000)]
    [InlineData("memes.part1024.omp", true, "memes", 1024)]
    [InlineData("my.pack.v1.part042.omp", true, "my.pack.v1", 42)]
    [InlineData("memes.part000.omp", false, "", 0)]
    [InlineData("memes.part1025.omp", false, "", 0)]
    [InlineData("memes.part1.omp", false, "", 0)]
    [InlineData("memes.part01.omp", false, "", 0)]
    [InlineData("memes.part0001.omp", false, "", 0)]
    [InlineData("memes.omp", false, "", 0)]
    public void TryParseSplitPartFileName_ValidatesStrictly(
        string fileName, bool expected, string expectedBase, int expectedPart)
    {
        bool actual = OmpValidation.TryParseSplitPartFileName(fileName, out string baseName, out int part);
        Assert.Equal(expected, actual);
        if (expected)
        {
            Assert.Equal(expectedBase, baseName);
            Assert.Equal(expectedPart, part);
        }
    }

    [Fact]
    public void FormatSplitPartFileName_FormatsAndValidatesRange()
    {
        Assert.Equal("pack.part001.omp", OmpValidation.FormatSplitPartFileName("pack", 1));
        Assert.Equal("pack.part999.omp", OmpValidation.FormatSplitPartFileName("pack", 999));
        Assert.Equal("pack.part1000.omp", OmpValidation.FormatSplitPartFileName("pack", 1000));
        Assert.Equal("pack.part1024.omp", OmpValidation.FormatSplitPartFileName("pack", 1024));
        Assert.Throws<ArgumentOutOfRangeException>(() => OmpValidation.FormatSplitPartFileName("pack", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => OmpValidation.FormatSplitPartFileName("pack", 1025));
    }

    [Fact]
    public void SanitizeDisplayText_RemovesControlAndBidiChars()
    {
        string dirty = "hello\u202Eworld\n!\u0000";
        Assert.Equal("helloworld!", OmpValidation.SanitizeDisplayText(dirty));
    }
}
