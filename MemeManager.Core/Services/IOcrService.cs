namespace MemeManager.Services;

public enum OcrPixelFormat
{
    Bgr24,
    Rgb24,
    Bgra32,
    Rgba32
}

public enum OcrStatus
{
    Success,
    Empty,
    Failed
}

public readonly record struct OcrImageData(
    byte[] Pixels,
    int Width,
    int Height,
    int Stride,
    OcrPixelFormat Format);

public readonly record struct OcrResult(
    OcrStatus Status,
    string Text,
    TimeSpan Elapsed,
    string? Error = null);

public interface IImagePixelDecoder
{
    Task<OcrImageData?> DecodeAsync(string imagePath, string? title = null, CancellationToken ct = default);
}

public interface IOcrService
{
    Task<OcrResult> RecognizeAsync(string imagePath, string? title = null, CancellationToken ct = default);
    void UnloadModel();
    void ScheduleUnload(TimeSpan delay);
    void CancelScheduledUnload();
}
