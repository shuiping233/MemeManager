using System.Diagnostics;
using MemeManager.Infrastructure;
using Windows.Graphics.Imaging;

namespace MemeManager.Services;

public sealed class WicImagePixelDecoder : IImagePixelDecoder
{
    public async Task<OcrImageData?> DecodeAsync(string imagePath, string? title = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var ext = Path.GetExtension(imagePath);
        long? fileSize = TryGetFileSize(imagePath);
        string? actualFormat = null;
        string? imageType = null;

        try
        {
            await using var fileStream = File.OpenRead(imagePath);
            using var randomStream = fileStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(randomStream).AsTask(ct).ConfigureAwait(false);
            actualFormat = FormatDecoderInfo(decoder.DecoderInformation);

            var pixelData = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);

            var pixels = pixelData.DetachPixelData();
            int width = checked((int)decoder.OrientedPixelWidth);
            int height = checked((int)decoder.OrientedPixelHeight);
            imageType = $"{OcrPixelFormat.Bgra32} {width}x{height}";

            sw.Stop();
            LogDecode(title, fileSize, imageType, ext, actualFormat, sw.ElapsedMilliseconds, null);
            return new OcrImageData(pixels, width, height, width * 4, OcrPixelFormat.Bgra32);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogDecode(title, fileSize, imageType, ext, actualFormat, sw.ElapsedMilliseconds, ex.Message);
            return null;
        }
    }

    private static string? FormatDecoderInfo(BitmapCodecInformation? info)
    {
        if (info == null) return null;
        var mime = info.MimeTypes?.FirstOrDefault();
        return string.IsNullOrEmpty(mime) ? info.FriendlyName : $"{info.FriendlyName} ({mime})";
    }

    private static long? TryGetFileSize(string? path)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? new FileInfo(path).Length : null;
        }
        catch
        {
            return null;
        }
    }

    private static void LogDecode(
        string? title, long? fileSize, string? type, string? ext,
        string? actualFormat, long elapsedMs, string? error) =>
        Logger.Log($"[OCR] 图片解码: title={Fmt(title)}, fileSize={Fmt(fileSize)}, type={Fmt(type)}, ext={Fmt(ext)}, actualFormat={Fmt(actualFormat)}, elapsedMs={elapsedMs}, error={Fmt(error)}");

    private static string Fmt(object? value) => value switch
    {
        null => "null",
        string s when string.IsNullOrEmpty(s) => "null",
        _ => value.ToString() ?? "null"
    };
}
