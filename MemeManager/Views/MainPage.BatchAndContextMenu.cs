using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Exporter;
using OpenMemeProtocol.Importer;
using Windows.Storage.Pickers;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    // ---------- 右键菜单（XAML ContextFlyout 绑定）----------

    // 表情右键菜单打开时：记录当前表情，并动态填充“移动到其他分类”子菜单
    private void MemeItemContextFlyout_Opening(object? sender, object e)
    {
        if (sender is not MenuFlyout flyout || flyout.Target is not FrameworkElement fe)
            return;
        if (fe.DataContext is not MemeViewModel vm)
            return;

        Log("右键单击表情项: " + vm.Title);

        // 动态子菜单：列出除当前分类外的所有分类
        // 注意：DataTemplate 内的 x:Name 不会提升为页面字段，这里从 flyout 里按类型/文本查找。
        var moveSub = flyout.Items
            .OfType<MenuFlyoutSubItem>()
            .FirstOrDefault(s => s.Text == Localization.Get("Meme_MoveToOtherCategory"));
        if (moveSub == null) return;

        moveSub.Items.Clear();

        // “全部表情”视图下项来自不同分类，禁止移动归属：子菜单保留可点，
        // 点击弹出模态提示说明不允许。
        if (IsAllMemesView)
        {
            var blockedItem = new MenuFlyoutItem { Text = Localization.Get("AllMemes_MoveDisabledTip") };
            blockedItem.Click += async (_, __) =>
                await DialogHelper.ShowInfoAsync(this.XamlRoot,
                    Localization.Get("AllMemes_MoveBlockedTitle"),
                    Localization.Get("AllMemes_MoveBlockedMessage"));
            moveSub.Items.Add(blockedItem);
            moveSub.IsEnabled = true;
            return;
        }

        bool hasTarget = false;
        // 目标分类取全量名单：搜索态下被过滤掉的分类同样可选（移动能力不受分类搜索影响）。
        foreach (var catName in ViewModel.AllCategoryNames)
        {
            if (catName.Equals(vm.Category, StringComparison.OrdinalIgnoreCase)) continue;
            hasTarget = true;
            var targetName = catName;
            var moveItem = new MenuFlyoutItem { Text = catName };
            CategoryMenuFlyout.ConfigureCategoryMenuItem(moveItem, catName, constrainSubMenuPresenter: true);
            moveItem.Click += async (_, __) => MoveMemeToCategory(vm, targetName);
            moveSub.Items.Add(moveItem);
        }
        moveSub.IsEnabled = hasTarget;
    }

    // 删除单张表情（由 VM DeleteMemeCommand 经事件转发；含确认弹窗 + 写锁 + 后台删除）
    private async Task DeleteMemeCoreAsync(MemeViewModel vm)
        => await _memeOps.DeleteMemeAsync(vm.Model);

    // IMemeOperationUi：单张删除确认弹窗（服务不引用 XamlRoot，经此回调甩回 Page）。
    public Task<bool> ConfirmDeleteMemeAsync(string title) =>
        DialogHelper.ConfirmDeleteMemeAsync(this.XamlRoot, title).ContinueWith(t => t.Result == ContentDialogResult.Primary, TaskScheduler.Default);

    // 移动表情到其他分类（编辑模式且有选中项则移动所有选中项，否则只移动当前项）
    private async void MoveMemeToCategory(MemeViewModel vm, string targetName)
    {
        List<MemeViewModel> toMove;
        var selected = MemeGridView.SelectedItems.Cast<MemeViewModel>().ToList();
        if (ViewModel.EditMode && selected.Count > 0)
            toMove = selected;
        else
            toMove = new List<MemeViewModel> { vm };

        // 写锁守卫 + 冲突守卫 + 后台移动均委托 MemeOperationService（含 GuardMoveConflictAsync）。
        await _memeOps.MoveMemesAsync(toMove.Select(m => m.Model), targetName);
    }

    // IMemeOperationUi：批量删除确认弹窗。
    public Task<bool> ConfirmDeleteMemesAsync(int count) =>
        DialogHelper.ConfirmDeleteMemesAsync(this.XamlRoot, count).ContinueWith(t => t.Result == ContentDialogResult.Primary, TaskScheduler.Default);

    // IMemeOperationUi：移动冲突弹窗。
    public Task ShowMoveConflictAsync(string targetCategory, IEnumerable<(string src, string dst)> pairs) =>
        DialogHelper.ShowMoveConflictAsync(this.XamlRoot, targetCategory, pairs);

    // IMemeOperationUi：批量移动（≥2 张）弹出主窗口内模态遮罩，复用 BatchImportDialog。
    public async Task<BatchMovePromptResult?> PromptBatchMoveAsync(
        IReadOnlyList<MemeModel> memes, string defaultCategory)
    {
        if (memes.Count == 0) return null;

        var prepared = memes
            .Select(m => new PreparedImportItem(m.LocalPath, m.Hash, m.Extension, m.Title))
            .ToList();
        var byPath = new Dictionary<string, MemeModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in memes)
            byPath.TryAdd(m.LocalPath, m);

        var vm = new BatchImportViewModel(
            prepared,
            ViewModel.AllCategoryNames,
            defaultCategory,
            (cat, fileName) => _engine.FindExistingMemeInCategory(cat, fileName),
            App.GetService<IOcrService>(),
            progress => string.Format(Localization.Get("BatchImport_OcrProgressPrefix"), progress),
            mode: BatchOverlayMode.Move,
            defaultMovePolicy: ConfigService.Config.BatchMoveDuplicatePolicy,
            initialOcrRules: ConfigService.Config.OcrPostProcessRules,
            sourceMemesByPath: byPath);

        var overlay = new BatchImportDialog(
            vm,
            ConfigService,
            autoRunOcr: false);

        if (!await App.MainWindow.ShowBatchOverlayAsync(overlay))
            return null;

        return new BatchMovePromptResult(vm.BuildMoveSpecs(), vm.MoveDuplicatePolicy);
    }

    // IMemeOperationUi：批量移动完成后，把新建分类加入左侧栏、从当前视图移除已移走/已删除源重复的项，并刷新计数。
    public void OnBatchMoveComplete(IReadOnlyList<MemeModel> removedFromSource, IReadOnlyList<string> createdCategories)
    {
        foreach (var createdName in createdCategories)
        {
            if (!ViewModel.AllCategoryNames.Any(n => n.Equals(createdName, StringComparison.OrdinalIgnoreCase)))
            {
                ViewModel.InsertCategory(createdName);
                RefreshCategoryPaneUi();
            }
        }

        if (removedFromSource.Count > 0)
            RemoveFromCurrentView(removedFromSource);
        UpdateCategoryCounts();
    }

    // IMemeOperationUi：删除完成后清空网格选中态。
    // 走 ClearGridSelection：批量删除进行中用户可能关闭主窗口（x:Load 卸载网格），
    // 完成回调此时到达 x:Name 可能为 null；且删除后列表为空时直接 Clear 会抛 E_UNEXPECTED。
    public void OnDeleteComplete() => ClearGridSelection();

    private async Task BatchImportCoreAsync()
    {
        var files = await PickerHelper.PickMultipleFilesAsync(
            App.MainWindow,
            PickerLocationId.PicturesLibrary,
            (Localization.Get("Meme_ImageFileType"), ".png"), (Localization.Get("Meme_ImageFileType"), ".jpg"), (Localization.Get("Meme_ImageFileType"), ".jpeg"),
            (Localization.Get("Meme_ImageFileType"), ".gif"), (Localization.Get("Meme_ImageFileType"), ".webp"), (Localization.Get("Meme_ImageFileType"), ".bmp"),
            (Localization.Get("Omp_PackageFileType"), ".omp"));

        if (files.Count == 0) return;

        await RunBatchImportAsync(files, ImportTargetCategory);
    }

    // 写操作入口守卫：若已有用户主动发起的写任务（导入/移动/删除）在跑，
    // 弹出“操作进行中”模态提示并放弃本次操作；否则返回 true 放行。
    // 导出（copy 语义）与文件监听触发的导入不走此守卫。
    private bool TryGuardWrite()
        => _importExport.TryGuardWrite();

    // IImportExportUi：写锁忙提示（服务不引用 XamlRoot，经此回调甩回 Page）。
    public Task ShowWriteBusyAsync() => DialogHelper.ShowWriteBusyAsync(this.XamlRoot);

    // 是否应拦截用户输入（拖入/F5 等）：有任意模态弹窗未处理、已有写任务在跑，
    // 或网格正处于拖拽重排中（拖拽中重建 ItemsSource 会令 WinUI 崩溃）。
    // 模态窗优先（避免叠加弹窗），写锁与拖拽次之。
    private bool IsBusyBlockingInput() =>
        DialogHelper.IsModalOpen || _batchRunner.IsWriteActive || ViewModel.DraggingMemes != null || ViewModel.Reloading;

    // 后台批量导入：委托 ImportExportService（实际编排仍走 _batchRunner）。
    // 导入过程中新建分类时，经 onCategoryCreated 回调把新分类加入左侧栏（ViewModel 状态）。
    private async Task RunBatchImportAsync(IEnumerable<string> files, string category)
    {
        var fileList = files.ToList();
        var ompFiles = fileList.Where(f => f.EndsWith(".omp", StringComparison.OrdinalIgnoreCase)).ToList();
        var imageFiles = fileList.Where(f => !f.EndsWith(".omp", StringComparison.OrdinalIgnoreCase)).ToList();

        if (ompFiles.Count > 0)
            await RunOmpImportAsync(ompFiles, category);

        if (imageFiles.Count > 0)
        {
            await _importExport.RunBatchImportAsync(imageFiles, category, onCategoryCreated: createdName =>
            {
                if (!ViewModel.AllCategoryNames.Any(n => n.Equals(createdName, StringComparison.OrdinalIgnoreCase)))
                {
                    ViewModel.InsertCategory(createdName);
                    RefreshCategoryPaneUi();
                }
            });
        }
    }

    private async Task RunOmpImportAsync(IReadOnlyList<string> ompFiles, string defaultCategory)
    {
        if (!TryGuardWrite()) return;

        IReadOnlyList<string> packagesToInspect = ompFiles;
        if (ompFiles.Count == 1)
        {
            var discovered = OmpSplitDiscovery.DiscoverSiblingParts(ompFiles[0]);
            if (discovered.Count > 1)
            {
                var confirmResult = await DialogHelper.ConfirmAsync(
                    this.XamlRoot,
                    Localization.Get("OmpImport_DiscoverPartsTitle"),
                    string.Format(Localization.Get("OmpImport_DiscoverPartsMessage"), discovered.Count),
                    Localization.Get("OmpImport_MergeAllParts"),
                    Localization.Get("OmpImport_OnlyCurrentPart"));
                if (confirmResult == ContentDialogResult.Primary)
                    packagesToInspect = discovered;
            }
        }

        var ompService = App.GetService<OmpPackageService>();
        OmpInspectResult inspectResult;
        try
        {
            inspectResult = await ompService.InspectOmpAsync(packagesToInspect);
        }
        catch (Exception ex)
        {
            await DialogHelper.ShowErrorAsync(
                this.XamlRoot,
                Localization.Get("OmpImport_InvalidPackageTitle"),
                ex.Message);
            return;
        }

        string previewStageDir = Path.Combine(Path.GetTempPath(), "MemeManager_OmpPreview_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(previewStageDir);

        try
        {
            var prepared = new List<PreparedImportItem>(inspectResult.Items.Count);
            var ompByHash = new Dictionary<string, OmpItem>(StringComparer.OrdinalIgnoreCase);
            var importer = new OmpImporter();

            await foreach (var verified in importer.ReadVerifiedMediaAsync(inspectResult))
            {
                await using (verified)
                {
                    string ext = Path.GetExtension(verified.Item.FilePath);
                    if (string.IsNullOrEmpty(ext)) ext = ".png";
                    string stagedPath = Path.Combine(previewStageDir, $"{verified.Item.Sha256}{ext}");
                    await using (var fs = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                        await verified.ContentStream.CopyToAsync(fs);

                    prepared.Add(new PreparedImportItem(stagedPath, verified.Item.Sha256, ext, verified.Item.Name));
                    ompByHash[verified.Item.Sha256] = verified.Item;
                }
            }

            if (prepared.Count == 0) return;

            var categoryNames = new List<string>(ViewModel.AllCategoryNames);
            foreach (var cat in inspectResult.Categories)
            {
                if (!string.IsNullOrWhiteSpace(cat.Name) && !categoryNames.Contains(cat.Name, StringComparer.OrdinalIgnoreCase))
                    categoryNames.Add(cat.Name);
            }

            var vm = new BatchImportViewModel(
                prepared,
                categoryNames,
                defaultCategory,
                (cat, fileName) => _engine.FindExistingMemeInCategory(cat, fileName),
                App.GetService<IOcrService>(),
                progress => string.Format(Localization.Get("BatchImport_OcrProgressPrefix"), progress),
                isBatchRenameMode: false,
                defaultOverwriteDuplicates: inspectResult.Profile == OmpProfile.Backup,
                initialOcrRules: ConfigService.Config.OcrPostProcessRules,
                mode: BatchOverlayMode.OmpImport);

            vm.ConfigureOmpImport(inspectResult);

            var overlay = new BatchImportDialog(vm, ConfigService, autoRunOcr: false);
            if (!await App.MainWindow.ShowBatchOverlayAsync(overlay)) return;

            var specs = vm.BuildSpecs();
            if (specs.Count == 0) return;

            var selections = new List<OmpImportSelection>(specs.Count);
            foreach (var spec in specs)
            {
                if (!ompByHash.TryGetValue(spec.Hash, out var ompItem)) continue;
                selections.Add(new OmpImportSelection(
                    ompItem,
                    spec.TargetCategory,
                    spec.Title,
                    vm.OmpDuplicatePolicy,
                    vm.OmpImportMetadata));
            }

            if (selections.Count == 0) return;

            OmpCommitResult? commitResult = null;
            await _batchRunner.RunAsync(
                BatchOperationKind.Import,
                selections.Count,
                async progress =>
                {
                    commitResult = await ompService.CommitOmpImportAsync(
                        inspectResult,
                        selections,
                        vm.OmpCategoryMergePolicy,
                        onCategoryCreated: createdName =>
                        {
                            DispatcherQueue.TryEnqueue(() =>
                            {
                                if (!ViewModel.AllCategoryNames.Any(n => n.Equals(createdName, StringComparison.OrdinalIgnoreCase)))
                                {
                                    ViewModel.InsertCategory(createdName);
                                    RefreshCategoryPaneUi();
                                }
                            });
                        },
                        progress: progress);
                    return commitResult.ImportResult;
                },
                targetCategory: defaultCategory,
                onUiComplete: () =>
                {
                    if (commitResult != null)
                        Log($"OMP 导入完成: 新增/覆盖 {commitResult.ImportResult.Imported} 个, 跳过 {commitResult.ImportResult.Duplicate} 个");
                });
        }
        finally
        {
            try { if (Directory.Exists(previewStageDir)) Directory.Delete(previewStageDir, recursive: true); } catch { }
        }
    }

    // IImportExportUi：单张导入重复的提示弹窗（服务不引用 XamlRoot，经此回调甩回 Page）。
    public Task ShowSingleImportDuplicateAsync(MemeModel existing) =>
        DialogHelper.ShowImageDuplicateAsync(
            this.XamlRoot,
            ImportTargetCategory,
            DialogHelper.TruncateLabel(string.IsNullOrWhiteSpace(existing.Title) ? existing.FileName : existing.Title));

    // IImportExportUi：单张导入成功后弹出重命名弹窗（开启自动 OCR 时自动识别并填入）。
    public async Task PromptSingleImportRenameAsync(MemeModel imported)
    {
        var newTitle = await DialogHelper.PromptRenameMemeAsync(
            this.XamlRoot,
            imported.Title,
            ct => App.GetService<IOcrService>().RecognizeAsync(imported.LocalPath, imported.Title, ct),
            autoRunOcr: ConfigService.Config.AutoOcrOnImport,
            initialOcrRules: ConfigService.Config.OcrPostProcessRules);

        if (string.IsNullOrWhiteSpace(newTitle)) return;

        await _engine.RenameMemeAsync(imported, newTitle);
        var vm = ViewModel.MemeList.FirstOrDefault(m =>
            ReferenceEquals(m.Model, imported) || m.Model.Hash.Equals(imported.Hash, StringComparison.OrdinalIgnoreCase));
        if (vm != null)
            vm.Title = imported.Title;
    }

    // IImportExportUi：批量导入（≥2 张）立即弹出主窗口内模态遮罩（哈希预计算在内部异步带进度条执行）。
    public async Task<IReadOnlyList<BatchImportItemSpec>?> PromptBatchImportAsync(
        IReadOnlyList<string> imagePaths, string defaultCategory)
    {
        if (imagePaths.Count == 0) return null;

        var vm = new BatchImportViewModel(
            Array.Empty<PreparedImportItem>(),
            ViewModel.AllCategoryNames,
            defaultCategory,
            (cat, fileName) => _engine.FindExistingMemeInCategory(cat, fileName),
            App.GetService<IOcrService>(),
            progress => string.Format(Localization.Get("BatchImport_OcrProgressPrefix"), progress),
            initialOcrRules: ConfigService.Config.OcrPostProcessRules);

        var overlay = new BatchImportDialog(
            vm,
            ConfigService,
            autoRunOcr: ConfigService.Config.AutoOcrOnImport,
            prepareWork: (progress, ct) => _engine.PrepareImportItemsAsync(imagePaths, progress, ct));

        bool confirmed = await App.MainWindow.ShowBatchOverlayAsync(overlay);
        return confirmed ? vm.BuildSpecs() : null;
    }

    private async Task BatchRenameCoreAsync()
    {
        var selected = SelectedMemeViewModels();
        if (selected.Count == 0) return;

        var prepared = selected
            .Select(m => new PreparedImportItem(m.Model.LocalPath, m.Model.Hash, m.Model.Extension, m.Title))
            .ToList();
        var byPath = selected.ToDictionary(m => m.Model.LocalPath, m => m, StringComparer.OrdinalIgnoreCase);

        var vm = new BatchImportViewModel(
            prepared,
            ViewModel.AllCategoryNames,
            ImportTargetCategory,
            (_, _) => null,
            App.GetService<IOcrService>(),
            progress => string.Format(Localization.Get("BatchImport_OcrProgressPrefix"), progress),
            isBatchRenameMode: true,
            defaultOverwriteDuplicates: true,
            initialOcrRules: ConfigService.Config.OcrPostProcessRules);

        var overlay = new BatchImportDialog(
            vm,
            ConfigService,
            autoRunOcr: false);

        if (!await App.MainWindow.ShowBatchOverlayAsync(overlay)) return;

        var specs = vm.BuildSpecs();
        var updates = new List<(MemeModel Meme, string NewTitle)>();
        var targetVms = new List<MemeViewModel>();
        foreach (var spec in specs)
        {
            if (!spec.OverwriteDuplicate || string.IsNullOrWhiteSpace(spec.Title)) continue;
            if (byPath.TryGetValue(spec.SourcePath, out var itemVm) &&
                !spec.Title.Equals(itemVm.Model.Title, StringComparison.Ordinal))
            {
                updates.Add((itemVm.Model, spec.Title));
                targetVms.Add(itemVm);
            }
        }

        if (updates.Count == 0) return;
        await _engine.RenameMemesAsync(updates);
        foreach (var itemVm in targetVms)
            itemVm.Title = itemVm.Model.Title;
    }

    private void BatchExportFolder_Click(object sender, RoutedEventArgs e)
        => _ = BatchExportCoreAsync();

    private void BatchExportOmp_Click(object sender, RoutedEventArgs e)
        => _ = BatchExportOmpCoreAsync();

    private async Task BatchExportCoreAsync()
    {
        var selected = SelectedMemeViewModels();
        if (selected.Count == 0) return;

        var folder = await PickerHelper.PickFolderAsync(App.MainWindow);
        if (folder == null) return;

        var models = selected.Select(m => m.Model).ToList();
        if (models.Count == 0) return;

        // 批量导出按钮：明确为 copy 语义，委托 ImportExportService（不占用写入锁）。
        await _importExport.BatchExportCoreAsync(models, folder);
    }

    private Task BatchExportOmpCoreAsync()
    {
        var selected = SelectedMemeViewModels();
        if (selected.Count == 0) return Task.CompletedTask;
        return ExportOmpWithOverlayAsync(selected.Select(m => m.Model).ToList(), OmpProfile.Shared, $"memes_{DateTime.Now:yyyyMMdd_HHmmss}");
    }

    private Task FullBackupOmpCoreAsync()
    {
        var allModels = _engine.GetAllMemes();
        if (allModels.Count == 0) return Task.CompletedTask;
        return ExportOmpWithOverlayAsync(allModels, OmpProfile.Backup, $"MemeManager_Backup_{DateTime.Now:yyyyMMdd_HHmmss}");
    }

    private async Task RestoreOmpCoreAsync()
    {
        var files = await PickerHelper.PickMultipleFilesAsync(
            App.MainWindow,
            PickerLocationId.DocumentsLibrary,
            (Localization.Get("Omp_PackageFileType"), ".omp"));
        if (files.Count == 0) return;

        await RunOmpImportAsync(files, ImportTargetCategory);
    }

    private async Task ExportOmpWithOverlayAsync(IReadOnlyList<MemeModel> models, OmpProfile profile, string defaultBaseName)
    {
        if (models.Count == 0) return;

        var vm = new OmpExportViewModel(
            App.GetService<IOcrService>(),
            progress => string.Format(Localization.Get("BatchImport_OcrProgressPrefix"), progress),
            ConfigService.Config.OcrPostProcessRules,
            profile);

        var overlay = new OmpExportOverlay(
            vm,
            ConfigService,
            (progress, ct) => vm.LoadModelsAsync(models, progress, ct));
        if (!await App.MainWindow.ShowBatchOverlayAsync(overlay)) return;

        var exportModels = vm.BuildSelectedModels();
        if (exportModels.Count == 0) return;

        var folder = await PickerHelper.PickFolderAsync(App.MainWindow);
        if (folder == null) return;

        var ompService = App.GetService<OmpPackageService>();
        var exportOptions = new OmpExportOptions
        {
            OutputDirectory = folder,
            BaseFileName = defaultBaseName,
            MaxPackageSizeBytes = vm.GetSelectedMaxPackageSizeBytes()
        };

        OmpExportResult? exportResult = null;
        await _batchRunner.RunAsync(
            BatchOperationKind.Export,
            exportModels.Count,
            async progress =>
            {
                exportResult = await ompService.ExportToOmpAsync(
                    exportModels,
                    exportOptions,
                    vm.Profile,
                    "MemeManager",
                    vm.OmpIncludeAllCategories,
                    progress);
            },
            onUiComplete: () =>
            {
                if (exportResult != null)
                    Log($"OMP 导出完成: {exportResult.PartCount} 个包, {exportResult.TotalItems} 张图片, 共 {exportResult.TotalBytes} 字节 -> {folder}");
            });
    }

    // 删除当前选中的表情：复用删除按钮的确认弹窗 + 写锁守卫 + 后台删除流程。
    // 编辑模式下由删除快捷键调用；若进入编辑模式但未选中任何图片则不响应。
    private async Task DeleteSelectedMemesAsync()
    {
        var selected = SelectedMemeViewModels();
        if (selected.Count == 0) return;
        await _memeOps.DeleteMemesAsync(selected.Select(m => m.Model).ToList());
    }

    // 批量移动到：弹出分类下拉，点击后将选中项移动到该分类
    private void BatchMoveFlyout_Opening(object? sender, object e)
    {
        if (BatchMoveFlyout == null) return;
        BatchMoveFlyout.Items.Clear();

        var selected = SelectedMemeViewModels();
        if (selected.Count == 0) return;

        // “全部表情”视图下禁止移动归属：菜单保留可点，点击弹出模态提示说明不允许。
        if (IsAllMemesView)
        {
            var blockedItem = new MenuFlyoutItem { Text = Localization.Get("AllMemes_MoveDisabledTip") };
            blockedItem.Click += async (_, __) =>
                await DialogHelper.ShowInfoAsync(this.XamlRoot,
                    Localization.Get("AllMemes_MoveBlockedTitle"),
                    Localization.Get("AllMemes_MoveBlockedMessage"));
            BatchMoveFlyout.Items.Add(blockedItem);
            return;
        }

        bool hasTarget = false;
        // 目标分类取全量名单：搜索态下被过滤掉的分类同样可选（移动能力不受分类搜索影响）。
        foreach (var catName in ViewModel.AllCategoryNames)
        {
            // 跳过当前所在分类（移动过去无意义）
            if (ViewModel.CurrentCategory.Equals(catName, StringComparison.OrdinalIgnoreCase))
                continue;
            hasTarget = true;
            var targetName = catName;
            var item = new MenuFlyoutItem { Text = catName };
            CategoryMenuFlyout.ConfigureCategoryMenuItem(item, catName);
            item.Click += async (_, __) =>
            {
                var models = selected.Select(m => m.Model).ToList();
                // 写锁守卫 + 冲突守卫 + 后台移动均委托 MemeOperationService
                await _memeOps.MoveMemesAsync(models, targetName);
            };
            BatchMoveFlyout.Items.Add(item);
        }

        if (!hasTarget)
        {
            BatchMoveFlyout.Items.Add(new MenuFlyoutItem { Text = Localization.Get("Meme_NoOtherCategory"), IsEnabled = false });
        }
    }

    // ---------- 数据目录文件监听 ----------

    // 订阅引擎文件监听（Watcher 可能被 F5 刷新重建，需成对退订/重订）。
    private void SubscribeWatcher()
    {
        if (_engine.Watcher == null) return;
        _engine.Watcher.FilesRemoved += OnWatchedFilesRemoved;
        _engine.Watcher.FilesAdded += OnWatchedFilesAdded;
        _engine.Watcher.FilesMoved += OnWatchedFilesMoved;
    }

    private void UnsubscribeWatcher()
    {
        if (_engine.Watcher == null) return;
        _engine.Watcher.FilesRemoved -= OnWatchedFilesRemoved;
        _engine.Watcher.FilesAdded -= OnWatchedFilesAdded;
        _engine.Watcher.FilesMoved -= OnWatchedFilesMoved;
    }

    // 引擎层 FileWatcher 探测到图片文件从库中消失（外部拖出/被删）后回调。
    // 事件可能在非 UI 线程触发，统一回 UI 线程处理。
    // 仅当变化的分类 == 当前焦点分类时才改控件；其他分类的控件不在内存里，
    // 跳过即可，下次切到该分类时 RefreshMemes 自然反映。
    private void OnWatchedFilesRemoved(IReadOnlyList<FileWatcher.Change> changes)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (App.MainWindow.IsClosing) return;
            var focus = ViewModel.CurrentCategory;
            var names = changes
                .Where(c => string.Equals(c.Category, focus, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.FileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Count == 0) return; // 非焦点分类，跳过

            var toRemove = ViewModel.MemeList
                .Where(vm => !string.IsNullOrEmpty(vm.LocalPath) && names.Contains(Path.GetFileName(vm.LocalPath)))
                .ToList();
            if (toRemove.Count == 0) return;

            Log($"[文件监听] 移除 {toRemove.Count} 个已从库消失的图片控件 (分类={focus})");
            var models = toRemove.Select(vm => vm.Model).ToList();
            _engine.RemoveMemesFromCache(models);
            RemoveFromCurrentView(models);
            UpdateCategoryCounts();
            await DialogHelper.ShowImageMovedOutAsync(this.XamlRoot);
        });
    }

    // 引擎层 FileWatcher 探测到图片文件新增（手动往分类文件夹塞图等兜底）后回调。
    // 仅当新增分类 == 当前焦点分类时才就地追加控件；否则跳过（切到该分类时自会刷新）。
    private void OnWatchedFilesAdded(IReadOnlyList<FileWatcher.Change> changes)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (App.MainWindow.IsClosing) return;
            var focus = ViewModel.CurrentCategory;
            var added = changes
                .Where(c => string.Equals(c.Category, focus, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (added.Count == 0) return; // 非焦点分类，跳过

            // 收集真实存在的文件全路径（过滤已存在于列表的，避免冗余导入）
            var fullPaths = added
                .Where(c =>
                        !ViewModel.MemeList.Any(vm =>
                                !string.IsNullOrEmpty(vm.LocalPath) &&
                                string.Equals(Path.GetFileName(vm.LocalPath), c.FileName, StringComparison.OrdinalIgnoreCase)))
                .Select(c => Path.Combine(_engine.BaseDir, c.Category, c.FileName))
                .Where(File.Exists)
                .ToList();
            if (fullPaths.Count > 0)
            {
                // 文件监听触发的新增：后台执行 + 进度条，但不占用写入锁
                // （用户自行在资源管理器操作数据目录，应自己 F5 刷新，不在此兜底拦截）。
                // 走批量导入：目标分类 .metadata.json 仅读写一次，避免 N 张 = O(N^2) IO。
                await _batchRunner.RunAsync(
                    BatchOperationKind.Import,
                    fullPaths.Count,
                    progress => _engine.ImportMemesAsync(fullPaths, focus, progress),
                    targetCategory: focus,
                    occupyWriteLock: false,
                    onUiComplete: () => Log($"[文件监听] 新增 {fullPaths.Count} 个图片到分类「{focus}」"));
            }
        });
    }

    // 引擎层 FileWatcher 探测到图片在分类间移动（如手动在资源管理器里拖动文件）后回调。
    // 仅当移动涉及当前焦点分类时才就地更新：源为焦点则移除、目标为焦点则追加。
    // 不弹窗（与软件内移动/导入行为一致），切到其他分类时自会刷新。
    private void OnWatchedFilesMoved(IReadOnlyList<FileWatcher.Move> moves)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (App.MainWindow.IsClosing) return;
            var focus = ViewModel.CurrentCategory;

            // 源为焦点分类：移除对应控件
            var fromNames = moves
                .Where(m => string.Equals(m.From.Category, focus, StringComparison.OrdinalIgnoreCase))
                .Select(m => m.From.FileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (fromNames.Count > 0)
            {
                var toRemove = ViewModel.MemeList
                    .Where(vm => !string.IsNullOrEmpty(vm.LocalPath) && fromNames.Contains(Path.GetFileName(vm.LocalPath)))
                    .ToList();
                if (toRemove.Count > 0)
                {
                    RemoveFromCurrentView(toRemove.Select(vm => vm.Model));
                    UpdateCategoryCounts();
                    Log($"[文件监听] 移出 {toRemove.Count} 个图片 (分类={focus})");
                }
            }

            // 目标为焦点分类：追加对应控件（复用导入流程，ImportMemeAsync 会去重）
            var toAdded = moves
                .Where(m => string.Equals(m.To.Category, focus, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (toAdded.Count > 0)
            {
                // 收集真实存在的文件全路径（过滤不存在的）
                var fullPaths = toAdded
                    .Select(m => Path.Combine(_engine.BaseDir, m.To.Category, m.To.FileName))
                    .Where(File.Exists)
                    .ToList();
                if (fullPaths.Count > 0)
                {
                    // 文件监听触发的导入：后台执行 + 进度条，但不占用写入锁
                    // （用户自行在资源管理器操作数据目录，应自己 F5 刷新，不在此兜底拦截）。
                    // 走批量导入：目标分类 .metadata.json 仅读写一次，避免 O(N^2) IO。
                    await _batchRunner.RunAsync(
                        BatchOperationKind.Import,
                        fullPaths.Count,
                        progress => _engine.ImportMemesAsync(fullPaths, focus, progress),
                        targetCategory: focus,
                        occupyWriteLock: false,
                        onUiComplete: () => Log($"[文件监听] 移入 {fullPaths.Count} 个图片到分类「{focus}」"));
                }
            }
        });
    }
}
