using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public class SimdPaddleOcrServiceTests
{
    private sealed class NullDecoder : IImagePixelDecoder
    {
        public Task<OcrImageData?> DecodeAsync(string imagePath, CancellationToken ct = default) =>
            Task.FromResult<OcrImageData?>(null);
    }

    [Fact]
    public void FormatLines_JoinsNonEmptyLinesStripsNewlinesAndTruncates()
    {
        var formatted = SimdPaddleOcrService.FormatLines(["  第一行\r\n", "  ", null, "第二行\n"]);
        Assert.Equal("第一行 第二行", formatted);

        var longLine = new string('字', AppConstants.MaxMemeTitleLength + 20);
        var truncated = SimdPaddleOcrService.FormatLines([longLine]);
        Assert.Equal(AppConstants.MaxMemeTitleLength, truncated.Length);
    }

    [Fact]
    public async Task RecognizeTextAsync_ReturnsEmptyWhenFileMissingOrDecodeFails()
    {
        using var ocr = new SimdPaddleOcrService(new NullDecoder());
        Assert.Equal(string.Empty, await ocr.RecognizeTextAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png")));

        var tempFile = Path.GetTempFileName();
        try
        {
            Assert.Equal(string.Empty, await ocr.RecognizeTextAsync(tempFile));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void AppConfig_AutoOcrOnImport_DefaultsToTrue()
    {
        var cfg = new AppConfig();
        Assert.True(cfg.AutoOcrOnImport);
    }
}
