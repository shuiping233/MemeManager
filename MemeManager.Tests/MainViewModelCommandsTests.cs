using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Xunit;

namespace MemeManager.Tests;

public sealed class MainViewModelCommandsTests : IDisposable
{
    private readonly string _rootDir;
    private readonly string _dataDir;
    private readonly MemeDataEngine _engine;
    private readonly ConfigService _configService;
    private readonly MainViewModel _vm;

    public MainViewModelCommandsTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), "MemeManager_VmCommands_" + Guid.NewGuid().ToString("N"));
        _dataDir = Path.Combine(_rootDir, "data");
        Directory.CreateDirectory(_rootDir);
        Directory.CreateDirectory(_dataDir);

        var configPath = Path.Combine(_rootDir, "config.json");
        File.WriteAllText(
            configPath,
            JsonSerializer.Serialize(new AppConfig { StoragePath = _dataDir }, AppConstants.JsonOptions));

        _configService = new ConfigService(configPath);
        _engine = new MemeDataEngine(_configService);
        _vm = new MainViewModel(_engine, new SearchService(_engine), new ClipboardService(), new CategoryService(_engine));
    }

    public void Dispose()
    {
        try { _engine.Watcher?.Dispose(); } catch { }
        try { Directory.Delete(_rootDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task DeleteCategoryCommand_RemovesCategorySwitchesCurrentAndNotifiesRefresh()
    {
        await _engine.InitializeAsync();
        await _engine.AddCategoryAsync("Cats");
        await _engine.AddCategoryAsync("Dogs");
        _vm.SetAllCategoryNames(_engine.GetCategories());
        _vm.CurrentCategory = "Cats";

        int refreshNotified = 0;
        _vm.CategoriesChangedRequested = () => refreshNotified++;
        _vm.ConfirmDeleteCategoryRequested = _ => Task.FromResult(false);

        await _vm.DeleteCategoryCommand.ExecuteAsync(_vm.CategoryList.First(c => c.Name == "Cats"));
        Assert.Equal(0, refreshNotified);
        Assert.Contains("Cats", _vm.AllCategoryNames);

        _vm.ConfirmDeleteCategoryRequested = _ => Task.FromResult(true);
        await _vm.DeleteCategoryCommand.ExecuteAsync(_vm.CategoryList.First(c => c.Name == "Cats"));

        Assert.Equal(1, refreshNotified);
        Assert.DoesNotContain("Cats", _vm.AllCategoryNames);
        Assert.Equal("Dogs", _vm.CurrentCategory);
    }

    [Fact]
    public async Task RenameCategoryCommand_RejectsDuplicatesAndUpdatesCurrentCategory()
    {
        await _engine.InitializeAsync();
        await _engine.AddCategoryAsync("Cats");
        await _engine.AddCategoryAsync("Dogs");
        _vm.SetAllCategoryNames(new[] { "Cats", "Dogs" });
        _vm.CurrentCategory = "Cats";

        int existsNotified = 0;
        string? invalidNotifiedName = null;
        int failedNotified = 0;
        int changedNotified = 0;
        _vm.RenameCategoryExistsRequested = _ => existsNotified++;
        _vm.InvalidCategoryNameRequested = name => { invalidNotifiedName = name; return Task.CompletedTask; };
        _vm.RenameCategoryFailedRequested = () => failedNotified++;
        _vm.CategoriesChangedRequested = () => changedNotified++;

        var catsVm = _vm.CategoryList[0];

        // 空白取消：既不弹失败也不修改
        _vm.PromptRenameCategoryRequested = _ => Task.FromResult<string?>("   ");
        await _vm.RenameCategoryCommand.ExecuteAsync(catsVm);
        Assert.Equal(0, existsNotified);
        Assert.Null(invalidNotifiedName);
        Assert.Equal(0, failedNotified);
        Assert.Equal(0, changedNotified);

        // 非法名称：触发非法名称提示，不走重名或改名
        _vm.PromptRenameCategoryRequested = _ => Task.FromResult<string?>("bad:name");
        await _vm.RenameCategoryCommand.ExecuteAsync(catsVm);
        Assert.Equal("bad:name", invalidNotifiedName);
        Assert.Equal(0, existsNotified);
        Assert.Equal(0, changedNotified);

        // 与已有分类重复：触发重名提示
        _vm.PromptRenameCategoryRequested = _ => Task.FromResult<string?>("dogs");
        await _vm.RenameCategoryCommand.ExecuteAsync(catsVm);
        Assert.Equal(1, existsNotified);
        Assert.Equal(0, failedNotified);
        Assert.Equal(0, changedNotified);

        // 合法改名：同步 VM 名称、CurrentCategory 并通知刷新
        _vm.PromptRenameCategoryRequested = _ => Task.FromResult<string?>("Kitties");
        await _vm.RenameCategoryCommand.ExecuteAsync(catsVm);

        Assert.Equal("Kitties", catsVm.Name);
        Assert.Equal("Kitties", _vm.CurrentCategory);
        Assert.Equal(1, changedNotified);
        Assert.Contains("Kitties", _vm.AllCategoryNames);
    }

    [Fact]
    public async Task RenameMemeCommand_UpdatesEngineAndViewModelTitle_UnlessBlank()
    {
        await _engine.InitializeAsync();
        var src = Path.Combine(_rootDir, "m.png");
        await File.WriteAllBytesAsync(src, [1, 2, 3], TestContext.Current.CancellationToken);
        var (model, _) = await _engine.ImportMemeAsync(src, "Cats", "Original");
        Assert.NotNull(model);

        var memeVm = new MemeViewModel(model!, _configService);
        _vm.PromptRenameMemeRequested = _ => Task.FromResult<string?>("  ");
        await _vm.RenameMemeCommand.ExecuteAsync(memeVm);
        Assert.Equal("Original", memeVm.Title);
        Assert.Equal("Original", model!.Title);

        _vm.PromptRenameMemeRequested = _ => Task.FromResult<string?>("Renamed");
        await _vm.RenameMemeCommand.ExecuteAsync(memeVm);
        Assert.Equal("Renamed", memeVm.Title);
        Assert.Equal("Renamed", model.Title);
        Assert.Equal(new[] { model.FileName }, _engine.ReverseLookupByTitle("Renamed"));
    }
}
