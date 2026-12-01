namespace MemeManager.Services;

public enum OcrPixelFormat
{
    Bgr24,
    Rgb24,
    Bgra32,
    Rgba32
}

public readonly record struct OcrImageData(
    byte[] Pixels,
    int Width,
    int Height,
    int Stride,
    OcrPixelFormat Format);

public interface IImagePixelDecoder
{
    Task<OcrImageData?> DecodeAsync(string imagePath, CancellationToken ct = default);
}

public interface IOcrService
{
    Task<string> RecognizeTextAsync(string imagePath, CancellationToken ct = default);
}
