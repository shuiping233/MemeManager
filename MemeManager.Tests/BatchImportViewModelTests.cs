using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Xunit;

namespace MemeManager.Tests;

public class BatchImportViewModelTests
{
    private sealed class FakeOcrService : IOcrService
    {
        public Task<OcrResult> RecognizeAsync(string imagePath, string? title = null, CancellationToken ct = default) =>
            Task.FromResult(new OcrResult(OcrStatus.Success, "OCR_" + Path.GetFileNameWithoutExtension(imagePath), TimeSpan.FromMilliseconds(10)));

        public void UnloadModel() { }
        public void ScheduleUnload(TimeSpan delay) { }
        public void CancelScheduledUnload() { }
    }

    [Fact]
    public void Grouping_CategoryMove_DuplicateOverwriteAndBatchOcr_WorkAsExpected()
    {
        var items = new[]
        {
            new PreparedImportItem("a.png", "h1", ".png", "TitleA"),
            new PreparedImportItem("b.png", "h2", ".png", "TitleB"),
        };

        var existingA = new MemeModel { Hash = "h1", Extension = ".png", Category = "Cats", Title = "OldA" };
        var vm = new BatchImportViewModel(
            items,
            ["Cats", "Dogs"],
            "Cats",
            (cat, fileName) => cat == "Cats" && fileName == "h1.png" ? existingA : null,
            new FakeOcrService());

        // h1 在 Cats 重复，默认跳过且不可编辑；h2 为新增
        var dup = Assert.Single(vm.DuplicateItems);
        var added = Assert.Single(vm.NewItems);
        Assert.Equal("OldA", dup.ExistingTitle);
        Assert.True(dup.SkipDuplicate);
        Assert.False(dup.CanEdit);
        Assert.True(added.CanEdit);

        // 切到覆盖后可编辑，再改到 Dogs 后自动移入新增组
        dup.OverwriteDuplicate = true;
        Assert.True(dup.CanEdit);
        dup.Category = "Dogs";
        Assert.Empty(vm.DuplicateItems);
        Assert.Equal(2, vm.NewItems.Count);
        Assert.False(dup.IsDuplicate);

        // 新建分类校验
        Assert.False(vm.TryAddCategory("bad:name", out _));
        Assert.True(vm.TryAddCategory("Birds", out var created));
        Assert.Equal("Birds", created);
        Assert.Contains("Birds", vm.Categories);
    }

    [Fact]
    public async Task RunBatchOcrAsync_UpdatesOnlyCheckedEditableItems()
    {
        var items = new[]
        {
            new PreparedImportItem("a.png", "h1", ".png", "TitleA"),
            new PreparedImportItem("b.png", "h2", ".png", "TitleB"),
        };

        var vm = new BatchImportViewModel(
            items,
            ["Cats"],
            "Cats",
            (_, _) => null,
            new FakeOcrService());

        vm.NewItems[0].IsChecked = false;
        await vm.RunBatchOcrAsync(vm.GetCheckedEditableItems(), CancellationToken.None);

        Assert.Equal("TitleA", vm.NewItems[0].Title);
        Assert.Equal("OCR_b", vm.NewItems[1].Title);
        Assert.Contains("1/1", vm.OcrStatusText);
    }

    [Fact]
    public void BatchRenameMode_UsesSingleGroupAndDefaultsOverwriteTrue()
    {
        var items = new[]
        {
            new PreparedImportItem("a.png", "h1", ".png", "OldA"),
            new PreparedImportItem("b.png", "h2", ".png", "OldB"),
        };

        var vm = new BatchImportViewModel(
            items,
            ["Cats"],
            "Cats",
            (_, _) => null,
            new FakeOcrService(),
            isBatchRenameMode: true,
            defaultOverwriteDuplicates: true);

        Assert.True(vm.IsBatchRenameMode);
        Assert.False(vm.IsNotBatchRenameMode);
        Assert.Empty(vm.NewItems);
        Assert.Equal(2, vm.DuplicateItems.Count);
        Assert.True(vm.DuplicateGroupOverwrite);
        Assert.All(vm.DuplicateItems, item =>
        {
            Assert.False(item.IsNotBatchRenameMode);
            Assert.True(item.OverwriteDuplicate);
            Assert.True(item.CanEdit);
            Assert.Equal(item.Title, item.ExistingTitle);
        });
    }

    [Fact]
    public async Task OcrPostProcessRules_ApplyOnlyToSubsequentOcrAndAllowEmptyResult()
    {
        var items = new[]
        {
            new PreparedImportItem("a.png", "h1", ".png", "OrigA"),
            new PreparedImportItem("b.png", "h2", ".png", "OrigB"),
        };
        var initialRules = new Dictionary<string, OcrRuleConfig>
        {
            [OcrTextPostProcessor.RemoveSpacesRule] = new OcrRuleConfig { Enabled = true },
        };

        var vm = new BatchImportViewModel(
            items,
            (string[])["Cats"],
            "Cats",
            (_, _) => null,
            new StubOcrService(path => path == "a.png" ? "你好 世界！" : "  ...！！ "),
            initialOcrRules: initialRules);

        Assert.True(vm.OcrRemoveSpaces);
        Assert.False(vm.OcrRemoveEnglishPunctuation);
        Assert.False(vm.OcrRemoveChinesePunctuation);

        await vm.RunOcrForItemAsync(vm.NewItems[0], CancellationToken.None);
        Assert.Equal("你好世界！", vm.NewItems[0].Title);
        Assert.Equal(OcrStatus.Success, vm.NewItems[0].LastOcrStatus);
        Assert.NotNull(vm.NewItems[0].OcrElapsedSeconds);
        Assert.False(vm.NewItems[0].IsOcrRunning);
        Assert.True(vm.NewItems[0].CanClickOcr);

        vm.OcrRemoveEnglishPunctuation = true;
        vm.OcrRemoveChinesePunctuation = true;
        Assert.Equal("你好世界！", vm.NewItems[0].Title);

        await vm.RunOcrForItemAsync(vm.NewItems[1], CancellationToken.None);
        Assert.Equal(string.Empty, vm.NewItems[1].Title);
        Assert.Equal(OcrStatus.Success, vm.NewItems[1].LastOcrStatus);
    }

    [Fact]
    public void MoveMode_ClassifiesDuplicates_IgnoresSameSourceCategory_AndBuildsMoveSpecs()
    {
        var m1 = new MemeModel { Hash = "h1", Extension = ".png", Category = "Cats", LocalPath = "cats/h1.png", Title = "One" };
        var m2 = new MemeModel { Hash = "h2", Extension = ".png", Category = "Cats", LocalPath = "cats/h2.png", Title = "Two" };
        var existingDog = new MemeModel { Hash = "h1", Extension = ".png", Category = "Dogs", LocalPath = "dogs/h1.png", Title = "ExistingDog" };

        var prepared = new[]
        {
            new PreparedImportItem(m1.LocalPath, m1.Hash, m1.Extension, m1.Title),
            new PreparedImportItem(m2.LocalPath, m2.Hash, m2.Extension, m2.Title),
        };
        var byPath = new Dictionary<string, MemeModel>(StringComparer.OrdinalIgnoreCase)
        {
            [m1.LocalPath] = m1,
            [m2.LocalPath] = m2,
        };

        var vm = new BatchImportViewModel(
            prepared,
            (string[])["Cats", "Dogs"],
            "Dogs",
            (cat, file) => cat == "Dogs" && file == "h1.png" ? existingDog : (cat == "Cats" && file == "h1.png" ? m1 : null),
            new StubOcrService(_ => string.Empty),
            mode: BatchOverlayMode.Move,
            defaultMovePolicy: BatchMoveDuplicateSourcePolicy.RemoveSource,
            sourceMemesByPath: byPath);

        Assert.True(vm.IsBatchMoveMode);
        Assert.True(vm.IsNotBatchRenameMode);
        Assert.True(vm.IsMovePolicyRemoveSource);
        Assert.Single(vm.DuplicateItems);
        Assert.Single(vm.NewItems);

        // 将重复项改回原分类 Cats 时，不应被误判为重复项
        vm.DuplicateItems[0].Category = "Cats";
        Assert.Empty(vm.DuplicateItems);
        Assert.Equal(2, vm.NewItems.Count);

        vm.IsMovePolicyKeepSource = true;
        Assert.Equal(BatchMoveDuplicateSourcePolicy.KeepSource, vm.MoveDuplicatePolicy);

        var specs = vm.BuildMoveSpecs();
        Assert.Equal(2, specs.Count);
        Assert.Contains(specs, s => ReferenceEquals(s.SourceMeme, m1) && s.TargetCategory == "Cats");
        Assert.Contains(specs, s => ReferenceEquals(s.SourceMeme, m2) && s.TargetCategory == "Dogs");
    }

    private sealed class StubOcrService(Func<string, string> recognize) : IOcrService
    {
        public Task<OcrResult> RecognizeAsync(string imagePath, string? title = null, CancellationToken ct = default) =>
            Task.FromResult(new OcrResult(OcrStatus.Success, recognize(imagePath), TimeSpan.FromMilliseconds(1)));
        public void UnloadModel() { }
        public void ScheduleUnload(TimeSpan delay) { }
        public void CancelScheduledUnload() { }
    }
}
