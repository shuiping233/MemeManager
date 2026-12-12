using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public class TestImageDecoderTests
{
    [Fact]
    public async Task Decode_GeneratedImage_ReturnsTopDownBgr24Pixels()
    {
        var decoder = new TestImageDecoder();
        var data = await decoder.DecodeAsync(
            OcrTestImages.PathOf("en_hello_world"), ct: TestContext.Current.CancellationToken);

        Assert.NotNull(data);
        var image = data.Value;
        Assert.Equal(480, image.Width);
        Assert.Equal(160, image.Height);
        Assert.Equal(OcrPixelFormat.Bgr24, image.Format);
        Assert.Equal(image.Width * 3, image.Stride);
        Assert.Equal(image.Stride * image.Height, image.Pixels.Length);

        Assert.True(image.Pixels[0] > 200, $"corner pixel should be light, got {image.Pixels[0]}");

        bool hasDarkText = false;
        for (int i = 0; i < image.Pixels.Length; i += 3)
        {
            if (image.Pixels[i] < 64 && image.Pixels[i + 1] < 64 && image.Pixels[i + 2] < 64)
            {
                hasDarkText = true;
                break;
            }
        }

        Assert.True(hasDarkText, "expected dark text pixels");
    }
}
