using MemeManager.Services;

namespace MemeManager.Tests;

public sealed class OcrEngineFixture : IDisposable
{
    public SimdPaddleOcrService Service { get; } = new(new TestImageDecoder());

    public void Dispose() => Service.Dispose();
}
