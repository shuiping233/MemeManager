using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MemeManager.Infrastructure;

public static class AppConstants
{
    // 应用显示名（标题条、对话框等共用）。
    public const string AppName = "MemeManager";
    public const string UnknownString = "Unknown";

    // 配置/锁文件所在目录与文件名（%LOCALAPPDATA%\AppName 下），供各模块复用，避免散落字面量。
    public const string ConfigFileName = "config.json";
    public const string InstanceLockFileName = "instance.lock";

    // 注意, 这个是appdata目录, 默认表情包数据目录请用 DefaultMemeDataStoragePath
    public static string AppDataDirPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
    public static string ConfigPath => Path.Combine(AppDataDirPath, ConfigFileName);
    public static string InstanceLockPath => Path.Combine(AppDataDirPath, InstanceLockFileName);

    // 拖出到外部进程时交付的影子副本根目录（见 DragOutShadow）：资源管理器在 Move 语义下会
    // "复制到目标后删源"，交付副本而非源路径才能保证数据目录里的文件不被带走。
    public static string ShadowFileTempRootPath =>
        Path.Combine(Path.GetTempPath(), AppName, "DragOut");

    // AppIcon.ico 路径（发布/调试均会拷贝到 Assets 下），托盘图标与标题条 Logo 共用。
    public static string IconPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
    public static string WindowTitle => $"{AppName} {Utils.GetInformationalVersion()}";

    // 默认分类名（UI 初次启动、无任何分类时创建）。统一在此定义，避免 "Default" 字面量散落。
    public const string DefaultCategory = "Default";

    // 分类名（即磁盘文件夹名）最大 UTF-8 字节数；图片标题最大字符数（加载与保存均按此截断）。
    public const int MaxCategoryNameUtf8Bytes = 128;
    public const int MaxMemeTitleLength = 256;

    public static string TruncateMemeTitle(string? title) =>
        TruncateToMaxLength(title, MaxMemeTitleLength);

    public static string TruncateToMaxLength(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0 || text.Length <= maxChars)
            return text ?? string.Empty;

        int len = maxChars;
        if (char.IsHighSurrogate(text[len - 1]))
            len--;
        return text[..len];
    }

    public static string TruncateToMaxUtf8Bytes(string? text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text) || maxBytes <= 0)
            return text ?? string.Empty;
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
            return text;

        int bytes = 0;
        int len = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int charLen = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            int charBytes = Encoding.UTF8.GetByteCount(text.AsSpan(i, charLen));
            if (bytes + charBytes > maxBytes)
                break;
            bytes += charBytes;
            len += charLen;
            if (charLen == 2) i++;
        }
        return text[..len];
    }

    // 默认数据目录名（位于“图片”库或 LocalApplicationData 下）。统一在此定义，避免 "MeMeManagerData" 字面量散落。
    public const string DefaultMemeDataFolderName = "MeMeManagerData";

    public static string DefaultMemeDataStoragePath()
    {
        // 优先用“图片”库；若其为空/未配置（某些精简系统或域环境会返回空串），
        // 回退到 LocalApplicationData，避免拼接出相对路径或应用自身目录。
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures) || !Path.IsPathRooted(pictures))
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(pictures, DefaultMemeDataFolderName);
    }

    // 分类元数据文件名（每个分类目录下的 .metadata.json）
    public const string MetadataFileName = ".metadata.json";

    // 分类名为空/非法时的兜底分类名（走 i18n），公开供 UI 层在“全部表情”视图下
    // 将外部拖入的图片归入此分类（而非误用视图标记值）。
    public static string UncategorizedCategory => CoreLocalization.Get("Category_Uncategorized");

    // 统一图片扩展名白名单（全项目唯一来源）：按 WIC（Windows 图像组件）可解码格式维护。
    // 导入/拖放/粘贴入口、metadata 加载过滤、FileWatcher 跟踪、OpenMeme 兜底均引用此处，
    // 新增格式只需改这一处。注意保持 OrdinalIgnoreCase 不区分大小写。
    public static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
        ".tiff", ".tif", ".avif", ".heic", ".heif"
    };

    public static bool IsImage(string? ext) => !string.IsNullOrEmpty(ext) && ImageExtensions.Contains(ext);

    // 写盘 JSON：缩进可读 + 中文不转义（与引擎原配置序列化选项一致）
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        IndentCharacter = ' ',
        IndentSize = 4,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    // 切分类写盘超级防抖时长：短时间内连续切换分类只落最后一次，避免每次切换都写 config。
    // 程序退出时由 MainWindow 调用 FlushLastCategory 立即落盘，避免丢失最后的选择。
    public static readonly TimeSpan LastCategorySaveDebounce = TimeSpan.FromSeconds(3);

    // 设置页存储路径文本框校验防抖时长：停止输入这么久后才校验，避免打字过程中逐键弹窗。
    public static readonly TimeSpan StoragePathValidationDebounce = TimeSpan.FromSeconds(1);

    // 窗口大小改变的防抖时长, 避免用户修改窗口大小时频繁将窗口大小保存到配置文件中。
    public static readonly TimeSpan WindowsSizeChangedDebounce = TimeSpan.FromSeconds(0.5);

    // 分类列表宽度改变的防抖时长
    public static readonly TimeSpan CategoryListSizeChangedDebounce = WindowsSizeChangedDebounce;

    // 表情搜索框的防抖时长
    public static readonly TimeSpan SearchBoxDebounce = TimeSpan.FromMilliseconds(150);

    // 分类搜索框的防抖时长（与表情搜索框保持一致）
    public static readonly TimeSpan CategorySearchBoxDebounce = SearchBoxDebounce;

    // 文件监听器防抖静默时长：连续事件流停止后多久统一处理
    public static readonly TimeSpan FileWatchDebounce = TimeSpan.FromMilliseconds(500);

    // 预览图允许的默认最大尺寸（超过则等比压缩）
    public const double PreviewMaxWidth = 640;
    public const double PreviewMaxHeight = 480;

    // 内容区最小保留宽度：分类栏拖动上限 = 窗口内容宽 - 该值，给内容区留底（防止分类栏拖出窗口/挤没内容区）。
    public const double CategoryContentMinWidth = 10;

    public const double DefaultCategoryWidth = 160;
    public const double DefaultCategorySearchBoxWidth = DefaultCategoryWidth - 20;
    public const double CategoryMenuMaxHeight = 325;

    // Mini 模式窗口尺寸（DIP，实际 Resize 时按 DPI 缩放）
    public const int MiniModeWidth = 280;
    public const int MiniModeHeight = 100;

    // 批量操作弹窗（批量导入/重命名/导出等）尺寸约束（DIP），防止分组折叠时底部按钮大幅跳动。
    public const double BatchDialogMinWidth = 380;
    public const double BatchDialogMaxWidth = 1280;
    public const double BatchDialogMaxHeight = 1080;
    public const double BatchDialogListMinHeight = 240;
    public const double BatchDialogListMaxHeight = 820;

    public static readonly TimeSpan HttpClientTimeout = TimeSpan.FromSeconds(15);

    /// <summary>内存诊断总开关：只影响 <see cref="MemoryDiagnostics.Log"/> 是否输出（业务路径不打点，排查时手动加一行）。</summary>
    public const bool EnableMemoryDiagnostics = true;

    /// <summary>
    /// 「后台内存回收策略」在窗口隐藏后隔多久做一次工作集裁剪
    /// （<see href="https://learn.microsoft.com/zh-cn/windows/win32/api/psapi/nf-psapi-emptyworkingset">EmptyWorkingSet</see>）。
    /// 延迟是为了避开「隐藏后马上呼出」的缺页卡顿；&lt;= TimeSpan.Zero 表示禁用。
    /// </summary>
    public static readonly TimeSpan WorkingSetTrimDelay = TimeSpan.FromSeconds(5);

    /// <summary>窗口隐藏后延迟多久卸载 OCR 模型（懒汉式按需加载，&lt;= TimeSpan.Zero 表示隐藏时立即卸载）。</summary>
    public static readonly TimeSpan OcrModelUnloadDelay = TimeSpan.Zero;

    /// <summary>滚动期间累计释放缩略图达到该数量后，在滚动静默期触发一次非阻塞轻量 GC；&lt;= 0 表示禁用。</summary>
    public const int ScrollIdleGcReleaseThreshold = 32;

    /// <summary>滚动停止后等待多久再触发轻量 GC，避免滚动过程中触发影响帧率。</summary>
    public static readonly TimeSpan ScrollIdleGcDelay = TimeSpan.FromMilliseconds(1200);
}
