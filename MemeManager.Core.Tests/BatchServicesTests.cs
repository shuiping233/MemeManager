using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Tests;

public sealed class BatchServicesTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _dataDir;
    private readonly MemeDataEngine _engine;

    public BatchServicesTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "MemeManager_BatchServices_" + Guid.NewGuid().ToString("N"));
        _dataDir = Path.Combine(_rootDir, "data");
        Directory.CreateDirectory(_rootDir);
        Directory.CreateDirectory(_dataDir);

        var configPath = Path.Combine(_rootDir, "config.json");
        File.WriteAllText(
            configPath,
            JsonSerializer.Serialize(new AppConfig { StoragePath = _dataDir }, AppConstants.JsonOptions));

        _engine = new MemeDataEngine(new ConfigService(configPath));
    }

    public void Dispose()
    {
        try { _engine.Watcher?.Dispose(); } catch { }
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    private string CreateSourceImage(string name, params byte[] bytes)
    {
        var path = Path.Combine(_rootDir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private sealed class FakeBatchRunner : IBatchOperationRunner
    {
        public bool IsWriteActive { get; set; }
        public int RunCalls { get; private set; }
        public BatchOperationKind? LastKind { get; private set; }

        public async Task RunAsync(
            BatchOperationKind kind,
            int totalCount,
            Func<IProgress<BatchProgress>, Task> work,
            IEnumerable<MemeModel>? affectedModels = null,
            string? targetCategory = null,
            Action? onUiComplete = null,
            string? titleOverride = null,
            bool occupyWriteLock = true)
        {
            RunCalls++;
            LastKind = kind;
            await work(new Progress<BatchProgress>());
            onUiComplete?.Invoke();
        }

        public async Task RunAsync<TResult>(
            BatchOperationKind kind,
            int totalCount,
            Func<IProgress<BatchProgress>, Task<TResult>> work,
            IEnumerable<MemeModel>? affectedModels = null,
            string? targetCategory = null,
            Action? onUiComplete = null,
            string? titleOverride = null,
            bool occupyWriteLock = true)
        {
            RunCalls++;
            LastKind = kind;
            await work(new Progress<BatchProgress>());
            onUiComplete?.Invoke();
        }
    }

    private sealed class FakeOperationUi : IMemeOperationUi
    {
        public bool ConfirmSingleResult { get; set; } = true;
        public bool ConfirmBatchResult { get; set; } = true;
        public int WriteBusyCount { get; private set; }
        public int DeleteCompleteCount { get; private set; }
        public string? ConflictTarget { get; private set; }
        public List<(string src, string dst)> ConflictPairs { get; } = new();
        public int PromptBatchMoveCalls { get; private set; }
        public Func<IReadOnlyList<MemeModel>, string, BatchMovePromptResult?>? BatchMovePromptHandler { get; set; }
        public List<MemeModel> RemovedFromSource { get; } = new();
        public List<string> CreatedCategories { get; } = new();

        public Task<bool> ConfirmDeleteMemeAsync(string title) => Task.FromResult(ConfirmSingleResult);
        public Task<bool> ConfirmDeleteMemesAsync(int count) => Task.FromResult(ConfirmBatchResult);

        public Task ShowMoveConflictAsync(string targetCategory, IEnumerable<(string src, string dst)> pairs)
        {
            ConflictTarget = targetCategory;
            ConflictPairs.AddRange(pairs);
            return Task.CompletedTask;
        }

        public Task<BatchMovePromptResult?> PromptBatchMoveAsync(IReadOnlyList<MemeModel> memes, string defaultCategory)
        {
            PromptBatchMoveCalls++;
            return Task.FromResult(BatchMovePromptHandler?.Invoke(memes, defaultCategory));
        }

        public void OnBatchMoveComplete(IReadOnlyList<MemeModel> removedFromSource, IReadOnlyList<string> createdCategories)
        {
            RemovedFromSource.AddRange(removedFromSource);
            CreatedCategories.AddRange(createdCategories);
        }

        public void OnDeleteComplete() => DeleteCompleteCount++;

        public Task ShowWriteBusyAsync()
        {
            WriteBusyCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeImportExportUi : IImportExportUi
    {
        public int WriteBusyCount { get; private set; }
        public MemeModel? LastDuplicate { get; private set; }
        public MemeModel? LastSingleImport { get; private set; }

        public Task ShowWriteBusyAsync()
        {
            WriteBusyCount++;
            return Task.CompletedTask;
        }

        public Task ShowSingleImportDuplicateAsync(MemeModel duplicate)
        {
            LastDuplicate = duplicate;
            return Task.CompletedTask;
        }

        public Task PromptSingleImportRenameAsync(MemeModel imported)
        {
            LastSingleImport = imported;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<BatchImportItemSpec>?> PromptBatchImportAsync(
            IReadOnlyList<string> imagePaths, string defaultCategory) =>
            Task.FromResult<IReadOnlyList<BatchImportItemSpec>?>(null);
    }

    [Fact]
    public async Task MemeOperationService_DeleteMemeAsync_RespectsConfirmationAndWriteGuard()
    {
        await _engine.InitializeAsync();
        var (meme, _) = await _engine.ImportMemeAsync(CreateSourceImage("a.png", 1, 2), "Cats", "Kitty");
        Assert.NotNull(meme);

        var runner = new FakeBatchRunner();
        var ui = new FakeOperationUi { ConfirmSingleResult = false };
        var service = new MemeOperationService(_engine, runner, ui);

        await service.DeleteMemeAsync(meme!);
        Assert.Equal(0, runner.RunCalls);
        Assert.Single(_engine.GetAllMemes());

        ui.ConfirmSingleResult = true;
        runner.IsWriteActive = true;
        await service.DeleteMemeAsync(meme!);
        Assert.Equal(1, ui.WriteBusyCount);
        Assert.Equal(0, runner.RunCalls);

        runner.IsWriteActive = false;
        await service.DeleteMemeAsync(meme!);
        Assert.Equal(1, runner.RunCalls);
        Assert.Empty(_engine.GetAllMemes());
    }

    [Fact]
    public async Task MemeOperationService_DeleteMemesAsync_SkipsEmptyAndCallsOnDeleteComplete()
    {
        await _engine.InitializeAsync();
        var (meme, _) = await _engine.ImportMemeAsync(CreateSourceImage("b.png", 2, 3), "Cats");
        Assert.NotNull(meme);

        var runner = new FakeBatchRunner();
        var ui = new FakeOperationUi();
        var service = new MemeOperationService(_engine, runner, ui);

        await service.DeleteMemesAsync(Array.Empty<MemeModel>());
        Assert.Equal(0, runner.RunCalls);

        await service.DeleteMemesAsync([meme!]);
        Assert.Equal(1, runner.RunCalls);
        Assert.Equal(1, ui.DeleteCompleteCount);
        Assert.Empty(_engine.GetAllMemes());
    }

    [Fact]
    public async Task MemeOperationService_MoveMemesAsync_DetectsConflictAndTruncatesLongLabels()
    {
        await _engine.InitializeAsync();
        var longSrcTitle = new string('S', 40);
        var longDstTitle = new string('D', 40);
        var (src, _) = await _engine.ImportMemeAsync(CreateSourceImage("s.png", 9, 9), "Cats", longSrcTitle);
        var (dst, _) = await _engine.ImportMemeAsync(CreateSourceImage("d.png", 9, 9), "Dogs", longDstTitle);
        Assert.NotNull(src);
        Assert.NotNull(dst);

        var runner = new FakeBatchRunner();
        var ui = new FakeOperationUi();
        var service = new MemeOperationService(_engine, runner, ui);

        await service.MoveMemesAsync([src!], "Dogs");

        Assert.Equal(0, runner.RunCalls);
        Assert.Equal("Dogs", ui.ConflictTarget);
        var pair = Assert.Single(ui.ConflictPairs);
        Assert.Equal(33, pair.src.Length);
        Assert.EndsWith("…", pair.src);
        Assert.Equal(33, pair.dst.Length);
        Assert.EndsWith("…", pair.dst);
        Assert.Single(_engine.GetMemes("Cats"));
    }

    [Fact]
    public async Task ImportExportService_RunBatchImportAsync_GuardsBusyAndSingleDuplicate()
    {
        await _engine.InitializeAsync();
        var img = CreateSourceImage("dup.png", 8, 8, 8);
        var runner = new FakeBatchRunner { IsWriteActive = true };
        var ui = new FakeImportExportUi();
        var service = new ImportExportService(_engine, runner, ui);

        await service.RunBatchImportAsync([img], "NewCat");
        Assert.Equal(1, ui.WriteBusyCount);
        Assert.Equal(0, runner.RunCalls);

        runner.IsWriteActive = false;
        var created = new List<string>();
        await service.RunBatchImportAsync([img], "NewCat", created.Add);
        Assert.Equal(new[] { "NewCat" }, created);
        Assert.Null(ui.LastDuplicate);

        // 再次导入单张重复图：应触发单张重复弹窗回调
        await service.RunBatchImportAsync([img], "NewCat");
        Assert.NotNull(ui.LastDuplicate);
    }

    [Fact]
    public async Task ImportExportService_BatchExportCoreAsync_ExportsEvenWhenWriteBusy()
    {
        await _engine.InitializeAsync();
        var (meme, _) = await _engine.ImportMemeAsync(CreateSourceImage("e.png", 5, 5), "Cats");
        Assert.NotNull(meme);

        var exportDir = Path.Combine(_rootDir, "out");
        var runner = new FakeBatchRunner { IsWriteActive = true };
        var ui = new FakeImportExportUi();
        var service = new ImportExportService(_engine, runner, ui);

        await service.BatchExportCoreAsync(Array.Empty<MemeModel>(), exportDir);
        Assert.Equal(0, runner.RunCalls);

        await service.BatchExportCoreAsync([meme!], exportDir);
        Assert.Equal(1, runner.RunCalls);
        Assert.Equal(BatchOperationKind.Export, runner.LastKind);
        Assert.Equal(0, ui.WriteBusyCount);
        Assert.True(File.Exists(Path.Combine(exportDir, meme!.FileName)));
    }

    [Fact]
    public async Task MemeOperationService_MoveMemesAsync_BatchPromptsAndAppliesSourcePolicy()
    {
        await _engine.InitializeAsync();
        var (src1, _) = await _engine.ImportMemeAsync(CreateSourceImage("m1.png", 1, 2), "Cats", "DupTitle");
        var (src2, _) = await _engine.ImportMemeAsync(CreateSourceImage("m2.png", 3, 4), "Cats", "NewTitle");
        var (dstDup, _) = await _engine.ImportMemeAsync(CreateSourceImage("d1.png", 1, 2), "Dogs", "OldDogTitle");
        Assert.NotNull(src1);
        Assert.NotNull(src2);
        Assert.NotNull(dstDup);

        var runner = new FakeBatchRunner();
        var ui = new FakeOperationUi
        {
            BatchMovePromptHandler = (memes, target) => new BatchMovePromptResult(
                new[]
                {
                    new BatchMoveItemSpec(memes[0], target, "UpdatedDogTitle", OverwriteDuplicate: true),
                    new BatchMoveItemSpec(memes[1], target, "MovedNewTitle", OverwriteDuplicate: false),
                },
                BatchMoveDuplicateSourcePolicy.KeepSource)
        };
        var service = new MemeOperationService(_engine, runner, ui);

        // 全部已在目标分类时直接跳过，不弹窗
        await service.MoveMemesAsync([dstDup!], "Dogs");
        Assert.Equal(0, ui.PromptBatchMoveCalls);

        await service.MoveMemesAsync([src1!, src2!], "Dogs");
        Assert.Equal(1, ui.PromptBatchMoveCalls);
        Assert.Equal(1, runner.RunCalls);
        Assert.Equal("UpdatedDogTitle", dstDup!.Title);
        Assert.Single(_engine.GetMemes("Cats"));
        Assert.Equal(src1!.Hash, _engine.GetMemes("Cats")[0].Hash);
        Assert.Equal(2, _engine.GetMemes("Dogs").Count);
        Assert.Single(ui.RemovedFromSource);
        Assert.Equal(src2!.Hash, ui.RemovedFromSource[0].Hash);
    }
}
