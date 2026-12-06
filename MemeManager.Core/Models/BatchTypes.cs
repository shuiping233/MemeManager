namespace MemeManager.Models;

/// <summary>
/// 批量操作类型。决定进度条阈值、是否为“写操作”（需占用写入锁）以及
/// 完成后默认的 UI 刷新策略。
/// </summary>
public enum BatchOperationKind
{
    Import,
    Export,
    Move,
    Delete
}

/// <summary>
/// 批量操作的进度状态快照。只承载“事实”，不含任何派生数据
/// （速度 / 百分比 / ETA 等均由 BatchProgressHelper 依据时间轴计算）。
/// </summary>
/// <param name="Completed">已处理到的 item 数（不会超过 Total）。</param>
/// <param name="Total">总 item 数；未知或无需百分比时可传 0。</param>
/// <param name="CurrentItemName">当前正在处理的条目名（如文件名）；无则不传。</param>
public sealed record BatchProgress(
    uint Completed,
    uint Total,
    string? CurrentItemName = null);

public sealed record PreparedImportItem(
    string SourcePath,
    string Hash,
    string Extension,
    string DefaultTitle);

public sealed record DuplicateImportInfo(
    string SourcePath,
    string Hash,
    string FileName);

public sealed record PrepareImportResult(
    IReadOnlyList<PreparedImportItem> Items,
    IReadOnlyList<DuplicateImportInfo> Duplicates)
{
    public static PrepareImportResult Empty { get; } = new(
        Array.Empty<PreparedImportItem>(),
        Array.Empty<DuplicateImportInfo>());

    public int DuplicateCount => Duplicates.Count;
}

public sealed record BatchImportItemSpec(
    string SourcePath,
    string Hash,
    string Extension,
    string TargetCategory,
    string Title,
    bool OverwriteDuplicate);

public sealed record BatchMoveItemSpec(
    MemeModel SourceMeme,
    string TargetCategory,
    string Title,
    bool OverwriteDuplicate);

public sealed record BatchMoveResult(
    int Moved,
    int Overwritten,
    int Skipped,
    int RemovedDuplicates,
    IReadOnlyList<MemeModel> RemovedSourceMemes)
{
    public static BatchMoveResult Empty { get; } = new(0, 0, 0, 0, Array.Empty<MemeModel>());
}

public sealed record BatchMovePromptResult(
    IReadOnlyList<BatchMoveItemSpec> Specs,
    BatchMoveDuplicateSourcePolicy DuplicatePolicy);

/// <summary>
/// Core 业务服务向 UI 批量编排器请求的最小抽象接口。
/// </summary>
public interface IBatchOperationRunner
{
    bool IsWriteActive { get; }

    Task RunAsync(
        BatchOperationKind kind,
        int totalCount,
        Func<IProgress<BatchProgress>, Task> work,
        IEnumerable<MemeModel>? affectedModels = null,
        string? targetCategory = null,
        Action? onUiComplete = null,
        string? titleOverride = null,
        bool occupyWriteLock = true);

    Task RunAsync<TResult>(
        BatchOperationKind kind,
        int totalCount,
        Func<IProgress<BatchProgress>, Task<TResult>> work,
        IEnumerable<MemeModel>? affectedModels = null,
        string? targetCategory = null,
        Action? onUiComplete = null,
        string? titleOverride = null,
        bool occupyWriteLock = true);
}
