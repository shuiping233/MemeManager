using MemeManager.Infrastructure;
using MemeManager.Models;

namespace MemeManager.Services;

// 导入/导出业务服务（Phase 3.2）：把"后台批量导入 / 批量导出"的业务编排从 MainPage 抽出来。
//
// 设计约束（与本项目 MVVM 纪律一致）：
// - 实际后台执行 + 进度条 + UI 线程收尾仍由 View 层的 ImageBatchOperationRunner 负责
//   （它持有 BatchUiContext，依赖 DispatcherQueue/XamlRoot 等 UI 能力），故本服务**接收 runner 实例**，
//   而不是自己重写一遍编排。
// - 仅"写操作"专属的弹窗（写锁忙提示、单张重复提示）属 UI，通过 IImportExportUi 回调甩回 Page，
//   服务本身不引用 XamlRoot / DialogHelper，保持 UI 无关。
// - 导入时新建分类需回填 ViewModel.CategoryList，由调用方通过 onCategoryCreated 回调注入（不耦合具体 VM）。
public interface IImportExportUi
{
    Task ShowWriteBusyAsync();
    Task ShowSingleImportDuplicateAsync(MemeModel duplicate);
    Task PromptSingleImportRenameAsync(MemeModel imported);
    Task<IReadOnlyList<BatchImportItemSpec>?> PromptBatchImportAsync(
        IReadOnlyList<string> imagePaths, string defaultCategory);
}

public class ImportExportService
{
    private readonly MemeDataEngine _engine;
    private readonly IBatchOperationRunner _runner;
    private readonly IImportExportUi _ui;
    private readonly ConfigService? _config;
    private readonly IOcrService? _ocr;

    public ImportExportService(
        MemeDataEngine engine,
        IBatchOperationRunner runner,
        IImportExportUi ui,
        ConfigService? config = null,
        IOcrService? ocr = null)
    {
        _engine = engine;
        _runner = runner;
        _ui = ui;
        _config = config;
        _ocr = ocr;
    }

    // 写操作入口守卫：若已有用户主动写任务在跑，弹提示并拒绝。返回 false 表示被拒。
    // 与 MainPage 原 TryGuardWrite 行为一致（runner.IsWriteActive 是写锁真相源）。
    public bool TryGuardWrite()
    {
        if (_runner.IsWriteActive)
        {
            _ = _ui.ShowWriteBusyAsync();
            return false;
        }
        return true;
    }

    // 后台批量导入：复用 runner 的 Import 分支（进度条 + 分类守卫刷新 + 写锁占用）。
    // onCategoryCreated：导入过程中真正新建了分类目录时回调（UI 据此把新分类加入左侧栏）。
    public async Task RunBatchImportAsync(
        IEnumerable<string> files,
        string category,
        Action<string>? onCategoryCreated = null)
    {
        if (!TryGuardWrite()) return;

        var list = files.ToList();
        int total = list.Count;
        if (total == 0) return;

        var promptMode = _config?.Config.ImportRenamePromptMode ?? ImportRenamePromptMode.SingleAndBatch;
        bool autoOcr = _config?.Config.AutoOcrOnImport ?? false;

        if (total > 1 && promptMode == ImportRenamePromptMode.SingleAndBatch)
        {
            var specs = await _ui.PromptBatchImportAsync(list, category);
            if (specs == null || specs.Count == 0) return;

            ImportResult batchResult = ImportResult.Empty;
            await _runner.RunAsync(BatchOperationKind.Import, specs.Count, work: async progress =>
            {
                return batchResult = await _engine.ImportBatchSpecsAsync(specs, progress,
                    onCategoryCreated: createdName => onCategoryCreated?.Invoke(createdName));
            }, targetCategory: category, onUiComplete: () =>
            {
                Logger.Log($"批量导入完成: 新增/覆盖 {batchResult.Imported} 个, 跳过 {batchResult.Duplicate} 个");
                LogDuplicateDetails(batchResult.DuplicateItems);
            });
            return;
        }

        string targetCategory = category;
        ImportResult result = ImportResult.Empty;

        await _runner.RunAsync(BatchOperationKind.Import, total, work: async progress =>
        {
            return result = await _engine.ImportMemesAsync(list, targetCategory, progress,
                onCategoryCreated: createdName => onCategoryCreated?.Invoke(createdName));
        }, targetCategory: targetCategory, onUiComplete: () =>
        {
            Logger.Log($"导入完成: 新增 {result.Imported} 个, 重复跳过 {result.Duplicate} 个");
            LogDuplicateDetails(result.DuplicateItems);
            if (list.Count == 1 && result.DuplicateModel != null)
            {
                _ = _ui.ShowSingleImportDuplicateAsync(result.DuplicateModel);
                return;
            }

            if (list.Count == 1 && result.Added.Count == 1 && promptMode != ImportRenamePromptMode.Never)
            {
                _ = _ui.PromptSingleImportRenameAsync(result.Added[0]);
                return;
            }

            if (autoOcr && _ocr != null && result.Added.Count > 0)
                _ = RunSilentOcrAsync(result.Added);
        });
    }

    private static void LogDuplicateDetails(IReadOnlyList<DuplicateImportInfo> duplicates)
    {
        if (duplicates.Count == 0) return;
        Logger.Log($"[导入] 重复跳过明细 ({duplicates.Count} 项): " +
                   string.Join(", ", duplicates.Select(d => $"{Path.GetFileName(d.SourcePath)}({d.Hash})")));
    }

    private async Task RunSilentOcrAsync(IReadOnlyList<MemeModel> added)
    {
        if (_ocr == null) return;
        foreach (var model in added)
        {
            try
            {
                var ocrRes = await _ocr.RecognizeAsync(model.LocalPath, model.Title);
                if (ocrRes.Status == OcrStatus.Success && !string.IsNullOrWhiteSpace(ocrRes.Text))
                {
                    var cleaned = OcrTextPostProcessor.Apply(ocrRes.Text, _config?.Config.OcrPostProcessRules);
                    if (!string.IsNullOrWhiteSpace(cleaned))
                        await _engine.RenameMemeAsync(model, cleaned);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"[OCR] 静默识别失败({model.LocalPath}): {ex.Message}");
            }
        }
    }

    // 批量导出：copy 语义，不占用写入锁（不改缓存/源文件）。
    public async Task BatchExportCoreAsync(IEnumerable<MemeModel> models, string folder)
    {
        var list = models.ToList();
        int total = list.Count;
        if (total == 0) return;

        await _runner.RunAsync(
            BatchOperationKind.Export,
            total,
            progress => _engine.ExportMemesAsync(list, folder, progress),
            onUiComplete: () => Logger.Log($"导出完成: {total} 个图片到 {folder}"));
    }
}
