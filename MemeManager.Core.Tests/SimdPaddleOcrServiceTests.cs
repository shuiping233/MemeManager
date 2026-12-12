using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public class SimdPaddleOcrServiceTests
{
    private sealed class NullDecoder : IImagePixelDecoder
    {
        public Task<OcrImageData?> DecodeAsync(string imagePath, string? title = null, CancellationToken ct = default) =>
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
    public async Task RecognizeAsync_ReturnsFailedWhenFileMissingOrDecodeFails()
    {
        using var ocr = new SimdPaddleOcrService(new NullDecoder());
        var missing = await ocr.RecognizeAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png"), "Missing", TestContext.Current.CancellationToken);
        Assert.Equal(OcrStatus.Failed, missing.Status);
        Assert.Equal(string.Empty, missing.Text);
        Assert.Equal("FileNotFound", missing.Error);

        var tempFile = Path.GetTempFileName();
        try
        {
            var decodeFailed = await ocr.RecognizeAsync(tempFile, "Temp", TestContext.Current.CancellationToken);
            Assert.Equal(OcrStatus.Failed, decodeFailed.Status);
            Assert.Equal(string.Empty, decodeFailed.Text);
            Assert.Equal("DecodeFailed", decodeFailed.Error);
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

    [Fact]
    public void UnloadModel_IsSafeWhenNotLoaded()
    {
        using var ocr = new SimdPaddleOcrService(new NullDecoder());
        ocr.UnloadModel();
        ocr.ScheduleUnload(AppConstants.OcrModelUnloadDelay);
        ocr.CancelScheduledUnload();
    }
}
