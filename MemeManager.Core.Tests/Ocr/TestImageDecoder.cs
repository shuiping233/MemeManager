using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MemeManager.Services;

namespace MemeManager.Tests;

public sealed class TestImageDecoder : IImagePixelDecoder
{
    public Task<OcrImageData?> DecodeAsync(string imagePath, string? title = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(imagePath))
            return Task.FromResult<OcrImageData?>(null);

        using var source = new Bitmap(imagePath);
        using var normalized = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(normalized))
        {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, 0, 0, source.Width, source.Height);
        }

        var bounds = new Rectangle(0, 0, normalized.Width, normalized.Height);
        var locked = normalized.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            int rowBytes = normalized.Width * 3;
            int stride = Math.Abs(locked.Stride);
            var raw = new byte[stride * normalized.Height];
            Marshal.Copy(locked.Scan0, raw, 0, raw.Length);

            var pixels = new byte[rowBytes * normalized.Height];
            for (int y = 0; y < normalized.Height; y++)
            {
                int sourceRow = locked.Stride >= 0 ? y : normalized.Height - 1 - y;
                Buffer.BlockCopy(raw, sourceRow * stride, pixels, y * rowBytes, rowBytes);
            }

            return Task.FromResult<OcrImageData?>(new OcrImageData(
                pixels, normalized.Width, normalized.Height, rowBytes, OcrPixelFormat.Bgr24));
        }
        finally
        {
            normalized.UnlockBits(locked);
        }
    }
}
