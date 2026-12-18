using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Exporter;
using Xunit;

namespace MemeManager.Core.Tests;

public sealed class OmpPackageServiceTests : IDisposable
{
    private readonly string _rootDir;
    private readonly List<MemeDataEngine> _engines = new();

    public OmpPackageServiceTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "OmpPackageServiceTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootDir);
    }

    public void Dispose()
    {
        foreach (var engine in _engines)
        {
            try { engine.Watcher?.Dispose(); } catch { }
        }
        try
        {
            if (Directory.Exists(_rootDir))
                Directory.Delete(_rootDir, recursive: true);
        }
        catch { }
    }

    private async Task<MemeDataEngine> CreateEngineAsync(string name)
    {
        string dir = Path.Combine(_rootDir, name);
        string dataDir = Path.Combine(dir, "Data");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(dataDir);
        string cfgPath = Path.Combine(dir, "config.json");
        await File.WriteAllTextAsync(
            cfgPath,
            JsonSerializer.Serialize(new AppConfig { StoragePath = dataDir }, AppConstants.JsonOptions));
        var engine = new MemeDataEngine(new ConfigService(cfgPath));
        await engine.InitializeAsync();
        _engines.Add(engine);
        return engine;
    }

    private async Task<string> CreateSamplePngFileAsync(string name, byte seed)
    {
        string path = Path.Combine(_rootDir, name);
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, seed, (byte)(seed + 1), (byte)(seed + 2), (byte)(seed + 3)];
        await File.WriteAllBytesAsync(path, bytes);
        return path;
    }

    [Fact]
    public async Task ExportInspectClassifyAndCommit_RoundTripsAcrossEngines()
    {
        var sourceEngine = await CreateEngineAsync("src");
        string img1 = await CreateSamplePngFileAsync("img1.png", 10);
        string img2 = await CreateSamplePngFileAsync("img2.png", 20);

        await sourceEngine.AddCategoryAsync("Funny");
        var (m1, _) = await sourceEngine.ImportMemeAsync(img1, "Funny", "Laughing");
        var (m2, _) = await sourceEngine.ImportMemeAsync(img2, "Default", "Neutral");
        Assert.NotNull(m1);
        Assert.NotNull(m2);

        var sourceOmp = new OmpPackageService(sourceEngine);
        string exportDir = Path.Combine(_rootDir, "out");
        var exportResult = await sourceOmp.ExportToOmpAsync(
            [m1, m2],
            new OmpExportOptions { OutputDirectory = exportDir, BaseFileName = "backup" },
            OmpProfile.Backup,
            "MemeManager.Tests/1.0",
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(2, exportResult.TotalItems);
        Assert.Single(exportResult.Packages);

        var targetEngine = await CreateEngineAsync("dst");
        var targetOmp = new OmpPackageService(targetEngine);

        var inspect = await targetOmp.InspectOmpAsync(
            [exportResult.Packages[0].FilePath],
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(OmpProfile.Backup, inspect.Profile);
        Assert.Equal(2, inspect.Items.Count);

        var statuses = targetOmp.ClassifyItems(inspect);
        Assert.All(statuses.Values, s => Assert.Equal(OmpImportItemStatus.New, s));

        var selections = inspect.Items
            .Select(item => new OmpImportSelection(
                item,
                item.Categories.FirstOrDefault()?.Name ?? "Default",
                item.Name,
                OmpDuplicatePolicy.Skip,
                ImportMetadata: true))
            .ToList();

        var commitResult = await targetOmp.CommitOmpImportAsync(
            inspect,
            selections,
            OmpCategoryMergePolicy.OverwriteExisting,
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(2, commitResult.ImportResult.Imported);
        Assert.Contains("Funny", targetEngine.GetCategories());
        Assert.Equal(2, targetEngine.GetAllMemes().Count);

        // Re-inspecting against targetEngine should classify both as ExistingDuplicate
        var secondStatuses = targetOmp.ClassifyItems(inspect);
        Assert.All(secondStatuses.Values, s => Assert.Equal(OmpImportItemStatus.ExistingDuplicate, s));
    }
}
