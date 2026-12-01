using MemeManager.Infrastructure;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;

namespace MemeManager.Services;

public sealed class SimdPaddleOcrService : IOcrService, IDisposable
{
    private readonly IImagePixelDecoder _decoder;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private PaddleOcrAll? _engine;
    private bool _disposed;

    public SimdPaddleOcrService(IImagePixelDecoder decoder)
    {
        _decoder = decoder;
    }

    public async Task<string> RecognizeTextAsync(string imagePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return string.Empty;

        var image = await _decoder.DecodeAsync(imagePath, ct).ConfigureAwait(false);
        if (image is not { Pixels.Length: > 0, Width: > 0, Height: > 0 } data)
            return string.Empty;

        var engine = await GetOrCreateEngineAsync(ct).ConfigureAwait(false);
        var pixelFormat = MapFormat(data.Format);

        var result = await Task.Run(
            () => engine.Run(data.Pixels, data.Width, data.Height, data.Stride, pixelFormat),
            ct).ConfigureAwait(false);

        if (result?.Lines is null || result.Lines.Length == 0)
            return string.Empty;

        return FormatLines(result.Lines.Select(l => l.Text));
    }

    public static string FormatLines(IEnumerable<string?> lines)
    {
        var parts = lines
            .Select(l => (l ?? string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim())
            .Where(l => l.Length > 0);
        return MemeDataEngine.NormalizeMemeTitle(string.Join(" ", parts));
    }

    private async Task<PaddleOcrAll> GetOrCreateEngineAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_engine is not null)
            return _engine;

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_engine is not null)
                return _engine;

            _engine = await PaddleOcrAll.LoadAsync(ChineseV6TinyModels.Default, cancellationToken: ct)
                .ConfigureAwait(false);
            return _engine;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private static ImagePixelFormat MapFormat(OcrPixelFormat format) => format switch
    {
        OcrPixelFormat.Bgr24 => ImagePixelFormat.Bgr24,
        OcrPixelFormat.Rgb24 => ImagePixelFormat.Rgb24,
        OcrPixelFormat.Bgra32 => ImagePixelFormat.Bgra32,
        OcrPixelFormat.Rgba32 => ImagePixelFormat.Rgba32,
        _ => ImagePixelFormat.Bgra32
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine?.Dispose();
        _engine = null;
        _initLock.Dispose();
    }
}
