using System.Diagnostics;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

[Collection(OcrCollection.Name)]
public class OcrBenchmarkTests
{
    private const int WarmupRuns = 2;
    private const int MeasuredRuns = 5;

    private readonly ITestOutputHelper _output;

    public OcrBenchmarkTests(ITestOutputHelper output) => _output = output;

    [Fact(Explicit = true)]
    [Trait("Category", "OcrBenchmark")]
    public async Task Benchmark_ColdStartWarmThroughputAndMemory_PrintsMetrics()
    {
        using var ocr = new SimdPaddleOcrService(new TestImageDecoder());
        var path = OcrTestImages.PathOf("en_hello_world");
        var ct = TestContext.Current.CancellationToken;

        Measure("before load");

        var cold = await ocr.RecognizeAsync(path, "cold", ct);
        Assert.NotEqual(OcrStatus.Failed, cold.Status);
        _output.WriteLine(
            $"[OcrBenchmark] cold (first recognition incl. model load): {cold.Elapsed.TotalMilliseconds:F1} ms, status={cold.Status}");
        Measure("after first recognition");

        for (int i = 0; i < WarmupRuns; i++)
        {
            var warmup = await ocr.RecognizeAsync(path, $"warmup-{i}", ct);
            Assert.NotEqual(OcrStatus.Failed, warmup.Status);
        }
        Measure("after warmup");

        var samples = new List<double>(MeasuredRuns);
        for (int i = 0; i < MeasuredRuns; i++)
        {
            var result = await ocr.RecognizeAsync(path, $"measured-{i}", ct);
            Assert.NotEqual(OcrStatus.Failed, result.Status);
            samples.Add(result.Elapsed.TotalMilliseconds);
        }

        samples.Sort();
        _output.WriteLine(
            $"[OcrBenchmark] warm x{MeasuredRuns}: total={samples.Sum():F1} ms, avg={samples.Average():F1} ms, " +
            $"min={samples[0]:F1} ms, max={samples[^1]:F1} ms, p50={Percentile(samples, 0.50):F1} ms, p95={Percentile(samples, 0.95):F1} ms");

        ocr.UnloadModel();
        Measure("after unload");
    }

    private void Measure(string stage)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        using var process = Process.GetCurrentProcess();
        process.Refresh();

        _output.WriteLine(
            $"[OcrBenchmark] memory {stage}: managed={ToMiB(GC.GetTotalMemory(true)):F1} MiB, " +
            $"workingSet={ToMiB(process.WorkingSet64):F1} MiB, private={ToMiB(process.PrivateMemorySize64):F1} MiB");
    }

    private static double ToMiB(long bytes) => bytes / 1024.0 / 1024.0;

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0)
            return 0;

        int index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}
