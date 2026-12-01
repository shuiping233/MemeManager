using System.Diagnostics;
using MemeManager.Infrastructure;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.ModelProvider;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;

namespace MemeManager.Services;

public sealed class SimdPaddleOcrService : IOcrService, IDisposable
{
    private const string ModelName = "ChineseV6Tiny";
    private readonly IImagePixelDecoder _decoder;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private readonly object _unloadSync = new();
    private CancellationTokenSource? _unloadCts;
    private PaddleOcrAll? _engine;
    private int _activeRuns;
    private bool _disposed;

    public SimdPaddleOcrService(IImagePixelDecoder decoder)
    {
        _decoder = decoder;
    }

    public async Task<OcrResult> RecognizeAsync(string imagePath, string? title = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        long? fileSize = TryGetFileSize(imagePath);

        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            const string err = "FileNotFound";
            sw.Stop();
            LogOcr(title, fileSize, null, err, sw.ElapsedMilliseconds);
            return new OcrResult(OcrStatus.Failed, string.Empty, sw.Elapsed, err);
        }

        try
        {
            var image = await _decoder.DecodeAsync(imagePath, title, ct).ConfigureAwait(false);
            if (image is not { Pixels.Length: > 0, Width: > 0, Height: > 0 } data)
            {
                const string err = "DecodeFailed";
                sw.Stop();
                LogOcr(title, fileSize, null, err, sw.ElapsedMilliseconds);
                return new OcrResult(OcrStatus.Failed, string.Empty, sw.Elapsed, err);
            }

            var engine = await GetOrCreateEngineAsync(ct).ConfigureAwait(false);
            var pixelFormat = MapFormat(data.Format);
            var pixels = data.Pixels;
            int width = data.Width;
            int height = data.Height;
            int stride = data.Stride;
            image = null;
            data = default;

            Interlocked.Increment(ref _activeRuns);
            PaddleOcrResult? result;
            try
            {
                result = await Task.Run(
                    () => engine.Run(pixels, width, height, stride, pixelFormat),
                    ct).ConfigureAwait(false);
            }
            finally
            {
                pixels = Array.Empty<byte>();
                if (Interlocked.Decrement(ref _activeRuns) == 0 && !ReferenceEquals(_engine, engine))
                    engine.Dispose();
            }

            sw.Stop();
            var text = (result?.Lines is { Length: > 0 })
                ? FormatLines(result.Lines.Select(l => l.Text))
                : string.Empty;

            if (string.IsNullOrEmpty(text))
            {
                LogOcr(title, fileSize, null, null, sw.ElapsedMilliseconds);
                return new OcrResult(OcrStatus.Empty, string.Empty, sw.Elapsed);
            }

            LogOcr(title, fileSize, text, null, sw.ElapsedMilliseconds);
            return new OcrResult(OcrStatus.Success, text, sw.Elapsed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogOcr(title, fileSize, null, ex.Message, sw.ElapsedMilliseconds);
            return new OcrResult(OcrStatus.Failed, string.Empty, sw.Elapsed, ex.Message);
        }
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
        CancelScheduledUnload();
        if (_engine is not null)
            return _engine;

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_engine is not null)
                return _engine;

            var sw = Stopwatch.StartNew();
            var bundle = ChineseV6TinyModels.Default;
            long? modelBytes = TryGetModelSizeBytes(bundle);
            _engine = await PaddleOcrAll.LoadAsync(bundle, cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();
            Logger.Log($"[OCR] 模型加载完成: model={ModelName}, sizeBytes={(modelBytes?.ToString() ?? "null")}, elapsedMs={sw.ElapsedMilliseconds}");
            return _engine;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private static long? TryGetModelSizeBytes(PaddleOcrModelBundle bundle)
    {
        try
        {
            long total = 0;
            foreach (var provider in new[] { bundle.Detection, bundle.Recognition, bundle.Dictionary })
            {
                if (provider is null) continue;
                using var stream = provider.OpenRead();
                total += stream.Length;
            }
            return total;
        }
        catch
        {
            return null;
        }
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

    private static void LogOcr(string? title, long? fileSize, string? result, string? error, long elapsedMs) =>
        Logger.Log($"[OCR] 识别日志: title={Fmt(title)}, fileSize={Fmt(fileSize)}, result={Fmt(result)}, error={Fmt(error)}, elapsedMs={elapsedMs}");

    private static string Fmt(object? value) => value switch
    {
        null => "null",
        string s when string.IsNullOrEmpty(s) => "null",
        _ => value.ToString() ?? "null"
    };

    private static ImagePixelFormat MapFormat(OcrPixelFormat format) => format switch
    {
        OcrPixelFormat.Bgr24 => ImagePixelFormat.Bgr24,
        OcrPixelFormat.Rgb24 => ImagePixelFormat.Rgb24,
        OcrPixelFormat.Bgra32 => ImagePixelFormat.Bgra32,
        OcrPixelFormat.Rgba32 => ImagePixelFormat.Rgba32,
        _ => ImagePixelFormat.Bgra32
    };

    public void ScheduleUnload(TimeSpan delay)
    {
        if (_disposed || _engine is null) return;
        if (delay <= TimeSpan.Zero)
        {
            UnloadModel();
            return;
        }

        CancellationToken token;
        lock (_unloadSync)
        {
            if (_disposed || _engine is null) return;
            _unloadCts?.Cancel();
            _unloadCts?.Dispose();
            _unloadCts = new CancellationTokenSource();
            token = _unloadCts.Token;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (!token.IsCancellationRequested)
                    UnloadModel();
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    public void CancelScheduledUnload()
    {
        lock (_unloadSync)
        {
            _unloadCts?.Cancel();
            _unloadCts?.Dispose();
            _unloadCts = null;
        }
    }

    public void UnloadModel()
    {
        if (_disposed || _engine is null) return;
        if (!_initLock.Wait(0)) return;
        try
        {
            var old = _engine;
            if (old is null) return;
            _engine = null;
            if (Volatile.Read(ref _activeRuns) == 0)
                old.Dispose();
            Logger.Log($"[OCR] 模型已卸载释放: model={ModelName}");
        }
        finally
        {
            _initLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelScheduledUnload();
        _engine?.Dispose();
        _engine = null;
        _initLock.Dispose();
    }
}
