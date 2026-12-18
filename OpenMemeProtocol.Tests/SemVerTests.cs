using OpenMemeProtocol.Abstractions;
using Xunit;

namespace OpenMemeProtocol.Tests;

public class SemVerTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0, null, null)]
    [InlineData("0.1.2", 0, 1, 2, null, null)]
    [InlineData("2.10.3-alpha.1", 2, 10, 3, "alpha.1", null)]
    [InlineData("1.2.3+build.45", 1, 2, 3, null, "build.45")]
    [InlineData("1.2.3-rc.1+001", 1, 2, 3, "rc.1", "001")]
    public void TryParse_ValidStrictSemVer_Succeeds(
        string input, int major, int minor, int patch, string? pre, string? build)
    {
        Assert.True(SemVer.TryParse(input, out var ver));
        Assert.Equal(major, ver.Major);
        Assert.Equal(minor, ver.Minor);
        Assert.Equal(patch, ver.Patch);
        Assert.Equal(pre, ver.PreRelease);
        Assert.Equal(build, ver.BuildMetadata);
        Assert.Equal(input, ver.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("v1.0.0")]
    [InlineData("01.0.0")]
    [InlineData("1.02.0")]
    [InlineData("1.0.03")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0.0")]
    public void TryParse_InvalidOrShorthand_Fails(string? input)
    {
        Assert.False(SemVer.TryParse(input, out _));
    }
}
