using MemeManager.Infrastructure;
using Windows.Graphics.Imaging;

namespace MemeManager.Services;

public sealed class WicImagePixelDecoder : IImagePixelDecoder
{
    public async Task<OcrImageData?> DecodeAsync(string imagePath, CancellationToken ct = default)
    {
        try
        {
            await using var fileStream = File.OpenRead(imagePath);
            using var randomStream = fileStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(randomStream).AsTask(ct).ConfigureAwait(false);
            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);

            var pixels = pixelData.DetachPixelData();
            int width = checked((int)decoder.OrientedPixelWidth);
            int height = checked((int)decoder.OrientedPixelHeight);
            return new OcrImageData(pixels, width, height, width * 4, OcrPixelFormat.Bgra32);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Log($"[OCR] 解码图片失败({imagePath}): {ex.Message}");
            return null;
        }
    }
}
