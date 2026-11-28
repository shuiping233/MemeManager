using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public sealed class MemeDataEngineTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _dataDir;
    private readonly string _configPath;
    private readonly List<MemeDataEngine> _engines = new();

    public MemeDataEngineTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "MemeManager_EngineTests_" + Guid.NewGuid().ToString("N"));
        _dataDir = Path.Combine(_rootDir, "data");
        _configPath = Path.Combine(_rootDir, "config.json");
        Directory.CreateDirectory(_rootDir);
        Directory.CreateDirectory(_dataDir);

        File.WriteAllText(
            _configPath,
            JsonSerializer.Serialize(new AppConfig { StoragePath = _dataDir }, AppConstants.JsonOptions));
    }

    public void Dispose()
    {
        foreach (var e in _engines)
        {
            try { e.Watcher?.Dispose(); } catch { }
        }
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    private MemeDataEngine CreateEngine()
    {
        var engine = new MemeDataEngine(new ConfigService(_configPath));
        _engines.Add(engine);
        return engine;
    }

    private string CreateSourceImage(string name, params byte[] bytes)
    {
        var path = Path.Combine(_rootDir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task InitializeAsync_LoadsValidEntriesAndSkipsUnsafeOrMissingFiles()
    {
        var catDir = Path.Combine(_dataDir, "Cats");
        Directory.CreateDirectory(catDir);
        File.WriteAllBytes(Path.Combine(catDir, "hash1.png"), [1, 2, 3]);

        var meta = new CategoryMetadata
        {
            Items =
            {
                ["hash1.png"] = new MemeMetaEntry { Title = "ValidCat", Priority = 3 },
                ["missing.png"] = new MemeMetaEntry { Title = "Missing", Priority = 2 },
                ["../evil.png"] = new MemeMetaEntry { Title = "Escape", Priority = 1 }
            }
        };
        await File.WriteAllTextAsync(
            Path.Combine(catDir, AppConstants.MetadataFileName),
            JsonSerializer.Serialize(meta, AppConstants.JsonOptions));

        var engine = CreateEngine();
        await engine.InitializeAsync();

        var all = engine.GetAllMemes();
        var loaded = Assert.Single(all);
        Assert.Equal("ValidCat", loaded.Title);
        Assert.Equal("Cats", loaded.Category);
        Assert.NotNull(engine.Watcher);
    }

    [Fact]
    public async Task InitializeAsync_CorruptedMetadataJson_FallsBackGracefully()
    {
        var catDir = Path.Combine(_dataDir, "Broken");
        Directory.CreateDirectory(catDir);
        await File.WriteAllTextAsync(Path.Combine(catDir, AppConstants.MetadataFileName), "{not valid json");

        var engine = CreateEngine();
        await engine.InitializeAsync();

        Assert.Empty(engine.GetAllMemes());
        Assert.Contains("Broken", engine.GetCategories());
    }

    [Fact]
    public async Task ImportMemeAsync_ImportsDeduplicatesAndRecoversZombieCache()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var txt = CreateSourceImage("note.txt", 1, 2, 3);
        var (rejected, _) = await engine.ImportMemeAsync(txt, "Cats");
        Assert.Null(rejected);

        var img = CreateSourceImage("cat.png", 10, 20, 30, 40);
        var (first, dup1) = await engine.ImportMemeAsync(img, "Cats", "Meow");
        Assert.NotNull(first);
        Assert.False(dup1);
        Assert.True(File.Exists(first!.LocalPath));

        var (second, dup2) = await engine.ImportMemeAsync(img, "Cats");
        Assert.Same(first, second);
        Assert.True(dup2);

        // 模拟外部删掉磁盘文件但缓存未清的僵尸项，再次导入应自动恢复
        File.Delete(first.LocalPath);
        var (reimported, dup3) = await engine.ImportMemeAsync(img, "Cats", "MeowAgain");
        Assert.NotNull(reimported);
        Assert.False(dup3);
        Assert.True(File.Exists(reimported!.LocalPath));
        Assert.Single(engine.GetMemes("Cats"));
    }

    [Fact]
    public async Task ImportMemesAsync_BatchImportsAndReportsDuplicateCount()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var a = CreateSourceImage("a.png", 1, 1, 1);
        var b = CreateSourceImage("b.jpg", 2, 2, 2);
        var createdCats = new List<string>();

        await engine.ImportMemesAsync([a], "BatchCat", onCategoryCreated: createdCats.Add);
        var result = await engine.ImportMemesAsync([a, b], "BatchCat", onCategoryCreated: createdCats.Add);

        Assert.Equal(new[] { "BatchCat" }, createdCats);
        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.Duplicate);
        Assert.Single(result.Added);
        Assert.Equal(2, engine.GetMemes("BatchCat").Count);
    }

    [Fact]
    public async Task RenameAndDeleteCategory_UpdatesDiskCacheConfigAndOrder()
    {
        var cfgService = new ConfigService(_configPath);
        var engine = new MemeDataEngine(cfgService);
        _engines.Add(engine);
        await engine.InitializeAsync();

        var img = CreateSourceImage("c.png", 7, 8, 9);
        var (meme, _) = await engine.ImportMemeAsync(img, "Cats");
        Assert.NotNull(meme);

        await engine.UpdateConfigAsync(c => c.LastCategory = "Cats");
        await engine.ReorderCategoriesAsync(new[] { "Cats" });

        bool renamed = await engine.RenameCategoryAsync("Cats", "Kitties");
        Assert.True(renamed);
        Assert.False(Directory.Exists(Path.Combine(_dataDir, "Cats")));
        Assert.True(Directory.Exists(Path.Combine(_dataDir, "Kitties")));
        Assert.Equal("Kitties", cfgService.Config.LastCategory);
        Assert.Equal("Kitties", meme!.Category);
        Assert.True(File.Exists(meme.LocalPath));

        bool deleted = await engine.DeleteCategoryAsync("Kitties");
        Assert.True(deleted);
        Assert.False(Directory.Exists(Path.Combine(_dataDir, "Kitties")));
        Assert.Empty(engine.GetAllMemes());
    }

    [Fact]
    public async Task RenameMemeMoveAndDelete_SyncDiskMetadataAndCache()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var img = CreateSourceImage("pic.png", 5, 6, 7);
        var (meme, _) = await engine.ImportMemeAsync(img, "Cats", "OldName");
        Assert.NotNull(meme);

        await engine.RenameMemeAsync(meme!, "NewName");
        Assert.Empty(engine.ReverseLookupByTitle("OldName"));
        Assert.Equal(new[] { meme.FileName }, engine.ReverseLookupByTitle("NewName"));

        await engine.MoveMemesToCategoryAsync([meme], "Dogs");
        Assert.Empty(engine.GetMemes("Cats"));
        var moved = Assert.Single(engine.GetMemes("Dogs"));
        Assert.Equal("Dogs", moved.Category);
        Assert.True(File.Exists(moved.LocalPath));

        // 另一张同内容图片导入 Cats 后再检测移动到 Dogs 的冲突
        var dupSrc = CreateSourceImage("pic_copy.png", 5, 6, 7);
        var (catCopy, _) = await engine.ImportMemeAsync(dupSrc, "Cats");
        Assert.NotNull(catCopy);
        Assert.Equal("Dogs", await engine.FindMoveConflictAsync([catCopy!], "Dogs"));

        await engine.DeleteMemesAsync([moved, catCopy!]);
        Assert.Empty(engine.GetAllMemes());
        Assert.False(File.Exists(moved.LocalPath));
    }
}
