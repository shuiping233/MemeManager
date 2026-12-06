using MemeManager.Infrastructure;
using MemeManager.Models;

namespace MemeManager.Services;

// 表情写操作服务（Phase 3.4）：把"删除 / 移动 / 移动冲突守卫"的业务编排从 MainPage 抽出来。
//
// 设计约束（与 ImportExportService 一致）：
// - 后台执行 + 进度条 + UI 收尾仍委托 View 层 ImageBatchOperationRunner（持有 BatchUiContext），
//   故本服务接收 runner 实例，不重写编排。
// - 删除确认弹窗、移动冲突弹窗、写锁忙提示等 UI 行为经 IMemeOperationUi 回调甩回 Page，服务保持 UI 无关。
// - 重命名（MemeRename_Click 链路）逻辑极简（仅调 _engine.RenameMemeAsync），且由 ViewModel 命令直接驱动，
//   不依赖 runner，故**保留在 ViewModel**，不在此服务内（避免 VM 反向依赖 Page 构造的 service 实例）。
public interface IMemeOperationUi
{
    Task<bool> ConfirmDeleteMemeAsync(string title);
    Task<bool> ConfirmDeleteMemesAsync(int count);
    Task ShowMoveConflictAsync(string targetCategory, IEnumerable<(string src, string dst)> pairs);
    Task<BatchMovePromptResult?> PromptBatchMoveAsync(IReadOnlyList<MemeModel> memes, string defaultCategory);
    void OnBatchMoveComplete(IReadOnlyList<MemeModel> removedFromSource, IReadOnlyList<string> createdCategories);
    void OnDeleteComplete();
    Task ShowWriteBusyAsync();
}

public class MemeOperationService
{
    private readonly MemeDataEngine _engine;
    private readonly IBatchOperationRunner _runner;
    private readonly IMemeOperationUi _ui;

    public MemeOperationService(MemeDataEngine engine, IBatchOperationRunner runner, IMemeOperationUi ui)
    {
        _engine = engine;
        _runner = runner;
        _ui = ui;
    }

    public bool TryGuardWrite()
    {
        if (_runner.IsWriteActive)
        {
            _ = _ui.ShowWriteBusyAsync();
            return false;
        }
        return true;
    }

    public async Task DeleteMemeAsync(MemeModel model)
    {
        if (!await _ui.ConfirmDeleteMemeAsync(string.IsNullOrWhiteSpace(model.Title) ? model.FileName : model.Title))
            return;
        if (!TryGuardWrite()) return;

        var models = new[] { model };
        await _runner.RunAsync(
            BatchOperationKind.Delete,
            1,
            progress => _engine.DeleteMemesAsync(models, progress),
            affectedModels: models,
            onUiComplete: () => Logger.Log($"右键删除「{model.Title}」"));
    }

    public async Task DeleteMemesAsync(IReadOnlyList<MemeModel> models)
    {
        if (models.Count == 0) return;
        if (!await _ui.ConfirmDeleteMemesAsync(models.Count))
            return;
        if (!TryGuardWrite()) return;

        int total = models.Count;
        await _runner.RunAsync(BatchOperationKind.Delete, total, progress => _engine.DeleteMemesAsync(models, progress), affectedModels: models, onUiComplete: () =>
        {
            _ui.OnDeleteComplete();
            Logger.Log($"删除完成: {total} 个图片");
        });
    }

    public async Task MoveMemesAsync(IEnumerable<MemeModel> memes, string targetName)
    {
        var list = memes.ToList();
        if (list.Count == 0) return;
        if (list.All(m => m.Category.Equals(targetName, StringComparison.OrdinalIgnoreCase)))
            return;
        if (!TryGuardWrite()) return;

        if (list.Count == 1)
        {
            if (!await GuardMoveConflictAsync(list, targetName))
                return;

            await _runner.RunAsync(
                BatchOperationKind.Move,
                1,
                progress => _engine.MoveMemesToCategoryAsync(list, targetName, progress),
                affectedModels: list,
                onUiComplete: () => Logger.Log($"移动 1 张图片到分类「{targetName}」"));
            return;
        }

        var prompt = await _ui.PromptBatchMoveAsync(list, targetName);
        if (prompt == null || prompt.Specs.Count == 0) return;

        BatchMoveResult moveResult = BatchMoveResult.Empty;
        var createdCategories = new List<string>();
        await _runner.RunAsync(
            BatchOperationKind.Move,
            prompt.Specs.Count,
            async progress =>
            {
                moveResult = await _engine.MoveBatchSpecsAsync(
                    prompt.Specs,
                    prompt.DuplicatePolicy,
                    progress,
                    created =>
                    {
                        lock (createdCategories)
                            createdCategories.Add(created);
                    });
            },
            affectedModels: null,
            onUiComplete: () =>
            {
                _ui.OnBatchMoveComplete(moveResult.RemovedSourceMemes, createdCategories);
                Logger.Log($"批量移动完成: 移入 {moveResult.Moved} 个, 覆盖标题 {moveResult.Overwritten} 个, 跳过 {moveResult.Skipped} 个, 移除源重复 {moveResult.RemovedDuplicates} 个");
            });
    }

    private async Task<bool> GuardMoveConflictAsync(IReadOnlyList<MemeModel> memes, string targetCategory)
    {
        var conflict = await _engine.FindMoveConflictAsync(memes, targetCategory);
        if (conflict == null) return true;

        var targetMemes = _engine.GetMemes(conflict).ToList();
        var conflicts = new List<(string src, string dst)>();
        foreach (var m in memes)
        {
            if (m.Category.Equals(conflict, StringComparison.OrdinalIgnoreCase)) continue;
            var dst = targetMemes.FirstOrDefault(x => x.Hash.Equals(m.Hash, StringComparison.OrdinalIgnoreCase));
            if (dst != null)
                conflicts.Add((LabelOf(m), LabelOf(dst)));
        }

        foreach (var (src, dst) in conflicts)
            Logger.Log($"[移动冲突] 阻止移动: \"{src}\" -> \"{dst}\" (目标分类=\"{conflict}\")");

        await _ui.ShowMoveConflictAsync(conflict, conflicts);
        return false;
    }

    private static string LabelOf(MemeModel m)
    {
        const int Max = 32;
        var s = string.IsNullOrWhiteSpace(m.Title) ? m.FileName : m.Title;
        return s.Length <= Max ? s : s.Substring(0, Max) + "…";
    }
}
