using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

[Collection(OcrCollection.Name)]
public class OcrIntegrationTests : IClassFixture<OcrEngineFixture>
{
    private static readonly string[] UnusualImages =
    [
        "multiline_mixed",
        "ring_en",
        "u_shape_en",
        "diagonal_15",
        "diagonal_30",
        "diagonal_45",
        "rotated_90",
        "rotated_180",
        "rotated_270",
        "light_on_dark",
        "low_contrast",
        "noisy",
        "tiny_32x32",
        "wide_strip",
        "tall_strip",
        "font_simsun_zh",
        "font_consolas_en",
        "font_kaiti_zh",
        "mixed_font_sizes",
        "blank_white"
    ];

    private readonly SimdPaddleOcrService _ocr;
    private readonly ITestOutputHelper _output;

    public OcrIntegrationTests(OcrEngineFixture fixture, ITestOutputHelper output)
    {
        _ocr = fixture.Service;
        _output = output;
    }

    [Fact(Explicit = true)]
    [Trait("Category", "OcrIntegration")]
    public Task Recognize_EnglishHelloWorld_ContainsKeywords() =>
        AssertSimpleAsync("en_hello_world", "hello", "world");

    [Fact(Explicit = true)]
    [Trait("Category", "OcrIntegration")]
    public Task Recognize_ChineseHelloWorld_ContainsKeywords() =>
        AssertSimpleAsync("zh_nihao_shijie", "你好", "世界");

    [Fact(Explicit = true)]
    [Trait("Category", "OcrIntegration")]
    public Task Recognize_MixedLettersChineseDigits_ContainsKeywords() =>
        AssertSimpleAsync("mixed_abc_zh_123", "abc", "你好", "123");

    [Fact(Explicit = true)]
    [Trait("Category", "OcrIntegration")]
    public async Task Recognize_UnusualImages_CompletesWithoutFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var name in UnusualImages)
        {
            var result = await _ocr.RecognizeAsync(OcrTestImages.PathOf(name), name, ct);
            _output.WriteLine(
                $"{name}: status={result.Status}, elapsed={result.Elapsed.TotalMilliseconds:F1}ms, text={result.Text}");

            Assert.True(
                result.Status != OcrStatus.Failed,
                $"{name} failed: {result.Error}");
        }
    }

    [Fact(Explicit = true)]
    [Trait("Category", "OcrIntegration")]
    public async Task UnloadModel_ThenRecognize_ReloadsAndSucceeds()
    {
        using var ocr = new SimdPaddleOcrService(new TestImageDecoder());
        var path = OcrTestImages.PathOf("en_hello_world");
        var ct = TestContext.Current.CancellationToken;

        var first = await ocr.RecognizeAsync(path, "first", ct);
        Assert.Equal(OcrStatus.Success, first.Status);

        ocr.UnloadModel();

        var second = await ocr.RecognizeAsync(path, "second", ct);
        Assert.Equal(OcrStatus.Success, second.Status);
        Assert.Contains("hello", OcrTestImages.Normalize(second.Text), StringComparison.Ordinal);
    }

    private async Task AssertSimpleAsync(string name, params string[] keywords)
    {
        var result = await _ocr.RecognizeAsync(
            OcrTestImages.PathOf(name), name, TestContext.Current.CancellationToken);

        _output.WriteLine(
            $"{name}: status={result.Status}, elapsed={result.Elapsed.TotalMilliseconds:F1}ms, text={result.Text}");

        Assert.Equal(OcrStatus.Success, result.Status);

        var normalized = OcrTestImages.Normalize(result.Text);
        foreach (var keyword in keywords)
        {
            Assert.Contains(OcrTestImages.Normalize(keyword), normalized, StringComparison.Ordinal);
        }
    }
}
