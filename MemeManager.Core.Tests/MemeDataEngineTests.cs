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
            JsonSerializer.Serialize(meta, AppConstants.JsonOptions), TestContext.Current.CancellationToken);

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
        await File.WriteAllTextAsync(Path.Combine(catDir, AppConstants.MetadataFileName), "{not valid json", TestContext.Current.CancellationToken);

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

    [Fact]
    public async Task ReorderMemesAsync_UpdatesPrioritiesInCacheAndMetadata()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var a = CreateSourceImage("r1.png", 1, 1);
        var b = CreateSourceImage("r2.png", 2, 2);
        var c = CreateSourceImage("r3.png", 3, 3);
        var (m1, _) = await engine.ImportMemeAsync(a, "Cats", "One");
        var (m2, _) = await engine.ImportMemeAsync(b, "Cats", "Two");
        var (m3, _) = await engine.ImportMemeAsync(c, "Cats", "Three");
        Assert.NotNull(m1);
        Assert.NotNull(m2);
        Assert.NotNull(m3);

        await engine.ReorderMemesAsync("Cats", new[] { m3!.FileName, m1!.FileName, m2!.FileName });

        var ordered = engine.GetMemes("Cats");
        Assert.Equal(new[] { m3.Hash, m1.Hash, m2.Hash }, ordered.Select(x => x.Hash));

        // 校验写回磁盘后的优先级顺序（重启引擎加载后仍保持）
        var engineReloaded = CreateEngine();
        await engineReloaded.InitializeAsync();
        Assert.Equal(
            new[] { m3.Hash, m1.Hash, m2.Hash },
            engineReloaded.GetMemes("Cats").Select(x => x.Hash));
    }

    [Fact]
    public async Task ExportMemesAsync_CopiesExistingFilesAndSkipsMissing()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var src = CreateSourceImage("exp.png", 9, 8, 7, 6);
        var (meme, _) = await engine.ImportMemeAsync(src, "Cats");
        Assert.NotNull(meme);

        var ghost = new MemeModel
        {
            Category = "Cats",
            Hash = "missing",
            Extension = ".png",
            LocalPath = Path.Combine(_dataDir, "Cats", "missing.png")
        };

        var exportDir = Path.Combine(_rootDir, "exported");
        var reports = new List<BatchProgress>();
        await engine.ExportMemesAsync([meme!, ghost], exportDir, new Progress<BatchProgress>(reports.Add));

        Assert.True(File.Exists(Path.Combine(exportDir, meme!.FileName)));
        Assert.False(File.Exists(Path.Combine(exportDir, ghost.FileName)));
    }

    [Fact]
    public async Task AddCategoryAsync_And_EnsureDefaultCategory_PersistAndValidate()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        engine.EnsureDefaultCategory();
        Assert.Contains(AppConstants.DefaultCategory, engine.GetCategories());

        Assert.False(await engine.AddCategoryAsync(""));
        Assert.False(await engine.AddCategoryAsync("../escape"));
        Assert.True(await engine.AddCategoryAsync("  Pets  "));
        Assert.False(await engine.AddCategoryAsync("Pets"));
        Assert.Contains("Pets", engine.GetCategories());
    }

    [Fact]
    public async Task ImportMemesSafeAsync_RejectsConcurrentWriteWhenBusy()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var img = CreateSourceImage("safe.png", 4, 5, 6);
        var busyField = typeof(MemeDataEngine).GetField("_writeBusy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        busyField.SetValue(engine, 1);

        var blocked = await engine.ImportMemesSafeAsync([img], "Cats");
        Assert.Equal(0, blocked.Imported);
        Assert.Empty(blocked.Added);

        busyField.SetValue(engine, 0);
        var ok = await engine.ImportMemesSafeAsync([img], "Cats");
        Assert.Equal(1, ok.Imported);
        Assert.False(engine.IsBusyWriting);
    }

    [Fact]
    public async Task UpdateConfigAsync_SwitchingStoragePathReloadsNewDirectory()
    {
        var secondDataDir = Path.Combine(_rootDir, "data2");
        var catDir = Path.Combine(secondDataDir, "NewRootCat");
        Directory.CreateDirectory(catDir);
        await File.WriteAllBytesAsync(Path.Combine(catDir, "second.png"), [1, 2], TestContext.Current.CancellationToken);
        var meta = new CategoryMetadata
        {
            Items = { ["second.png"] = new MemeMetaEntry { Title = "FromSecond", Priority = 1 } }
        };
        await File.WriteAllTextAsync(
            Path.Combine(catDir, AppConstants.MetadataFileName),
            JsonSerializer.Serialize(meta, AppConstants.JsonOptions), TestContext.Current.CancellationToken);

        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.ImportMemeAsync(CreateSourceImage("first.png", 3, 4), "FirstRootCat");
        Assert.Single(engine.GetAllMemes());

        await engine.UpdateConfigAsync(c => c.StoragePath = secondDataDir);

        Assert.Equal(secondDataDir, engine.BaseDir);
        var reloaded = Assert.Single(engine.GetAllMemes());
        Assert.Equal("FromSecond", reloaded.Title);
    }

    [Fact]
    public async Task SearchService_TracksHighlightsAndClearsOnBlankQuery()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        var (meme, _) = await engine.ImportMemeAsync(CreateSourceImage("music.png", 11, 22), "Cats", "开心音乐");
        Assert.NotNull(meme);

        var search = new SearchService(engine);
        var hits = search.Query("Cats", "yinyue");
        Assert.Single(hits);
        Assert.Equal("yinyue", search.Keyword);
        var spans = search.GetTitleHighlights(meme!.Hash);
        Assert.Single(spans);
        Assert.Equal("音乐", meme.Title.Substring(spans[0].Start, spans[0].Length));

        // 清空搜索词后立即清除高亮表
        var all = search.Query("Cats", "   ");
        Assert.Single(all);
        Assert.Null(search.Keyword);
        Assert.Empty(search.GetTitleHighlights(meme.Hash));
    }

    [Fact]
    public async Task LongMemeTitle_TruncatedTo256OnLoadAndRename()
    {
        var catDir = Path.Combine(_dataDir, "Cats");
        Directory.CreateDirectory(catDir);
        await File.WriteAllBytesAsync(Path.Combine(catDir, "img1.png"), [1, 2, 3], TestContext.Current.CancellationToken);

        var overTitle = new string('A', AppConstants.MaxMemeTitleLength + 20);
        var meta = new CategoryMetadata
        {
            Items = { ["img1.png"] = new MemeMetaEntry { Title = overTitle, Priority = 1 } }
        };
        await File.WriteAllTextAsync(
            Path.Combine(catDir, AppConstants.MetadataFileName),
            JsonSerializer.Serialize(meta, AppConstants.JsonOptions), TestContext.Current.CancellationToken);

        var engine = CreateEngine();
        await engine.InitializeAsync();
        var loaded = Assert.Single(engine.GetAllMemes());
        Assert.Equal(AppConstants.MaxMemeTitleLength, loaded.Title.Length);

        var overRename = new string('B', AppConstants.MaxMemeTitleLength + 15);
        await engine.RenameMemeAsync(loaded, overRename);
        Assert.Equal(AppConstants.MaxMemeTitleLength, loaded.Title.Length);
        Assert.Equal(new string('B', AppConstants.MaxMemeTitleLength), loaded.Title);
    }

    [Fact]
    public async Task RenameCategoryAsync_RejectsOverlongAndInvalidNames()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        Assert.True(await engine.AddCategoryAsync("Cats"));

        var overlong = new string('a', AppConstants.MaxCategoryNameUtf8Bytes + 1);
        Assert.False(await engine.RenameCategoryAsync("Cats", overlong));
        Assert.False(await engine.RenameCategoryAsync("Cats", "bad:name"));
        Assert.True(Directory.Exists(Path.Combine(_dataDir, "Cats")));
    }

    [Fact]
    public async Task PrepareAndImportBatchSpecs_SupportsCustomCategoryTitleAndDuplicateOverwrite()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("Cats");
        await engine.AddCategoryAsync("Dogs");

        var f1 = Path.Combine(_rootDir, "f1.png");
        var f2 = Path.Combine(_rootDir, "f2.png");
        await File.WriteAllBytesAsync(f1, [1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [4, 5, 6], TestContext.Current.CancellationToken);

        var (existing, _) = await engine.ImportMemeAsync(f1, "Cats", "OldTitle");
        Assert.NotNull(existing);

        var preparedResult = await engine.PrepareImportItemsAsync([f1, f2], ct: TestContext.Current.CancellationToken);
        var prepared = preparedResult.Items;
        Assert.Equal(2, prepared.Count);
        Assert.Equal(0, preparedResult.DuplicateCount);
        Assert.NotNull(engine.FindExistingMemeInCategory("Cats", $"{prepared[0].Hash}{prepared[0].Extension}"));

        var specs = new[]
        {
            new BatchImportItemSpec(prepared[0].SourcePath, prepared[0].Hash, prepared[0].Extension, "Cats", "OverwrittenTitle", true),
            new BatchImportItemSpec(prepared[1].SourcePath, prepared[1].Hash, prepared[1].Extension, "Dogs", "NewDogTitle", false),
        };
        var result = await engine.ImportBatchSpecsAsync(specs);
        Assert.Equal(2, result.Imported);
        Assert.Equal("OverwrittenTitle", existing!.Title);
        Assert.Single(engine.GetMemes("Dogs"));
        Assert.Equal("NewDogTitle", engine.GetMemes("Dogs")[0].Title);
    }

    [Fact]
    public async Task RenameMemesAsync_UpdatesMultipleTitlesInMetadataAndCache()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("Cats");

        var f1 = Path.Combine(_rootDir, "r1.png");
        var f2 = Path.Combine(_rootDir, "r2.png");
        await File.WriteAllBytesAsync(f1, [1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [4, 5, 6], TestContext.Current.CancellationToken);
        var (m1, _) = await engine.ImportMemeAsync(f1, "Cats", "Old1");
        var (m2, _) = await engine.ImportMemeAsync(f2, "Cats", "Old2");

        await engine.RenameMemesAsync([(m1!, "New1"), (m2!, "New2")]);
        Assert.Equal("New1", m1!.Title);
        Assert.Equal("New2", m2!.Title);
    }

    [Fact]
    public async Task PrepareImportItemsAsync_DeduplicatesWithinBatch_AndReturnsDetails()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();

        var f1 = Path.Combine(_rootDir, "first.png");
        var f2 = Path.Combine(_rootDir, "dup.png");
        var f3 = Path.Combine(_rootDir, "unique.png");
        await File.WriteAllBytesAsync(f1, [10, 20, 30], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [10, 20, 30], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f3, [40, 50, 60], TestContext.Current.CancellationToken);

        var result = await engine.PrepareImportItemsAsync([f1, f2, f3], ct: TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Items.Count);
        Assert.Equal(f1, result.Items[0].SourcePath);
        Assert.Equal(f3, result.Items[1].SourcePath);
        Assert.Equal(1, result.DuplicateCount);
        Assert.Single(result.Duplicates);
        Assert.Equal(f2, result.Duplicates[0].SourcePath);
        Assert.Equal(result.Items[0].Hash, result.Duplicates[0].Hash);
    }

    [Fact]
    public async Task ImportBatchSpecsAsync_DeduplicatesWithinSameCategoryBatch()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("Cats");
        await engine.AddCategoryAsync("Dogs");

        var f1 = Path.Combine(_rootDir, "b1.png");
        var f2 = Path.Combine(_rootDir, "b2.png");
        await File.WriteAllBytesAsync(f1, [7, 8, 9], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [7, 8, 9], TestContext.Current.CancellationToken);

        var prep = await engine.PrepareImportItemsAsync([f1], ct: TestContext.Current.CancellationToken);
        var hash = prep.Items[0].Hash;

        var specs = new[]
        {
            new BatchImportItemSpec(f1, hash, ".png", "Cats", "First", false),
            new BatchImportItemSpec(f2, hash, ".png", "Cats", "SecondSameCat", false),
            new BatchImportItemSpec(f2, hash, ".png", "Dogs", "OtherCatAllowed", false),
        };

        var result = await engine.ImportBatchSpecsAsync(specs);

        Assert.Equal(2, result.Imported);
        Assert.Equal(1, result.Duplicate);
        Assert.Single(result.DuplicateItems);
        Assert.Equal(f2, result.DuplicateItems[0].SourcePath);
        Assert.Equal(hash, result.DuplicateItems[0].Hash);
        Assert.Single(engine.GetMemes("Cats"));
        Assert.Equal("First", engine.GetMemes("Cats")[0].Title);
        Assert.Single(engine.GetMemes("Dogs"));
    }

    [Fact]
    public async Task ImportMemesAsync_DeduplicatesWithinBatch_AndReturnsDetails()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("Cats");

        var f1 = Path.Combine(_rootDir, "m1.png");
        var f2 = Path.Combine(_rootDir, "m2.png");
        await File.WriteAllBytesAsync(f1, [11, 22, 33], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [11, 22, 33], TestContext.Current.CancellationToken);

        var result = await engine.ImportMemesAsync([f1, f2], "Cats");

        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.Duplicate);
        Assert.Single(result.Added);
        Assert.Single(result.DuplicateItems);
        Assert.Equal(f2, result.DuplicateItems[0].SourcePath);
        Assert.Single(engine.GetMemes("Cats"));
    }

    [Fact]
    public async Task MoveBatchSpecsAsync_RespectsDuplicatePolicy_AndSkipsSameCategory()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("Cats");
        await engine.AddCategoryAsync("Dogs");

        var f1 = Path.Combine(_rootDir, "mv1.png");
        var f2 = Path.Combine(_rootDir, "mv2.png");
        var f3 = Path.Combine(_rootDir, "mv3.png");
        await File.WriteAllBytesAsync(f1, [1, 1, 1], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [2, 2, 2], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f3, [3, 3, 3], TestContext.Current.CancellationToken);

        var (c1, _) = await engine.ImportMemeAsync(f1, "Cats", "Cat1");
        var (c2, _) = await engine.ImportMemeAsync(f2, "Cats", "Cat2");
        var (c3, _) = await engine.ImportMemeAsync(f3, "Cats", "Cat3");
        var (d1, _) = await engine.ImportMemeAsync(f1, "Dogs", "Dog1");

        var specs = new[]
        {
            new BatchMoveItemSpec(c1!, "Dogs", "Dog1New", OverwriteDuplicate: true),
            new BatchMoveItemSpec(c2!, "Dogs", "Moved2", OverwriteDuplicate: false),
            new BatchMoveItemSpec(c3!, "Cats", "StayCat3", OverwriteDuplicate: false),
        };

        var result = await engine.MoveBatchSpecsAsync(specs, BatchMoveDuplicateSourcePolicy.RemoveSource);

        Assert.Equal(1, result.Moved);
        Assert.Equal(1, result.Overwritten);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, result.RemovedDuplicates);
        Assert.Equal(2, result.RemovedSourceMemes.Count);
        Assert.Equal("Dog1New", d1!.Title);
        Assert.Single(engine.GetMemes("Cats"));
        Assert.Equal(c3!.Hash, engine.GetMemes("Cats")[0].Hash);
        Assert.Equal(2, engine.GetMemes("Dogs").Count);
        Assert.False(File.Exists(Path.Combine(engine.BaseDir, "Cats", c1!.FileName)));
    }

    [Fact]
    public async Task DeleteCategoryAsync_DeletesAllFilesConcurrently_ReportsProgress_AndRemovesDirectory()
    {
        var engine = CreateEngine();
        await engine.InitializeAsync();
        await engine.AddCategoryAsync("TempCat");

        var f1 = Path.Combine(_rootDir, "dc1.png");
        var f2 = Path.Combine(_rootDir, "dc2.png");
        await File.WriteAllBytesAsync(f1, [1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(f2, [4, 5, 6], TestContext.Current.CancellationToken);
        await engine.ImportMemeAsync(f1, "TempCat", "One");
        await engine.ImportMemeAsync(f2, "TempCat", "Two");

        var reported = new List<BatchProgress>();
        var progress = new SyncProgress<BatchProgress>(p => reported.Add(p));

        bool ok = await engine.DeleteCategoryAsync("TempCat", progress);

        Assert.True(ok);
        Assert.False(Directory.Exists(Path.Combine(engine.BaseDir, "TempCat")));
        Assert.Empty(engine.GetMemes("TempCat"));
        Assert.NotEmpty(reported);
        Assert.Contains(reported, p => p.Completed == p.Total && p.Total >= 2);
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
