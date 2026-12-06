using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Microsoft.UI.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MemeManager.ViewModels;

public partial class MainViewModel(MemeDataEngine engine, SearchService search, ClipboardService clipboard, CategoryService categories) : ObservableObject
{
    // 刷新请求：MainPage 订阅并执行业务逻辑（RefreshDataAsync），VM 只负责暴露 Command 入口。
    // 这样 Phase 2 只迁入口、不搬业务（业务拆 Service 留到 Phase 3）。
    // 用委托属性（非 event）：单 Page 对接场景下 '=' 赋值天然不累积，避免单例 VM 事件订阅泄漏。
    public Func<Task>? RefreshRequested { get; set; }

    [ObservableProperty]
    public partial bool IsUiLoaded { get; set; } = true;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (RefreshRequested != null)
            await RefreshRequested.Invoke();
    }

    // 设置浮窗请求：MainPage 订阅并弹出 SettingsFlyout（UI 行为留 Page 层）
    public Action? SettingsRequested { get; set; }

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested?.Invoke();
    }

    // 切换到 Mini 模式请求：MainPage 订阅并调用 MainWindow.SwitchMode（UI 行为留 Page 层）
    public Action? MiniModeRequested { get; set; }

    [RelayCommand]
    private void SwitchToMiniMode()
    {
        MiniModeRequested?.Invoke();
    }

    // 切换编辑（多选）模式请求：MainPage 订阅并执行 ToggleEditMode（UI 行为留 Page 层）
    public Action? EditModeRequested { get; set; }

    [RelayCommand]
    private void ToggleEditMode()
    {
        EditModeRequested?.Invoke();
    }

    // 全选/取消全选请求：MainPage 订阅并执行 ToggleSelectAll（UI 行为留 Page 层）
    public Action? SelectAllRequested { get; set; }

    [RelayCommand]
    private void SelectAll()
    {
        SelectAllRequested?.Invoke();
    }

    // 新建分类请求：MainPage 订阅并执行 ShowAddCategoryDialog（UI 行为留 Page 层）。
    // 与 2.7 分类右键的 CategoryNew_Click 共用此入口。
    public Action? NewCategoryRequested { get; set; }

    [RelayCommand]
    private void NewCategory()
    {
        NewCategoryRequested?.Invoke();
    }

    // 分类数据变更后通知 Page 刷新表情列表（触发 RefreshMemes）。
    public Action? CategoriesChangedRequested { get; set; }

    // 删除分类确认弹窗请求：Page 订阅，用 DialogHelper 弹确认框，返回用户是否确认。
    public Func<CategoryViewModel, Task<bool>>? ConfirmDeleteCategoryRequested { get; set; }
    public Func<string, Task<bool>>? RunDeleteCategoryAsync { get; set; }

    // 重命名分类输入弹窗请求：Page 订阅，用 DialogHelper 弹输入框，返回用户输入（取消/空白返回 null）。
    public Func<CategoryViewModel, Task<string?>>? PromptRenameCategoryRequested { get; set; }

    // 重命名分类失败提示请求：Page 订阅，用 DialogHelper 弹失败提示。
    public Action<string>? RenameCategoryExistsRequested { get; set; }
    public Action? RenameCategoryFailedRequested { get; set; }

    // 在文件资源管理器中打开分类对应文件夹（纯逻辑，无需弹窗）。
    [RelayCommand]
    private void OpenCategoryFolder(CategoryViewModel cat)
    {
        var dir = Path.Combine(engine.BaseDir, cat.Name);
        Utils.OpenInExplorer(dir, select: false, logTag: "打开分类文件夹");
    }

    // 删除分类：确认弹窗 → 调 DataEngine 删除 → 名单/视图移除 → 切换当前分类 → 通知刷新。
    [RelayCommand]
    private async Task DeleteCategoryAsync(CategoryViewModel cat)
    {
        if (ConfirmDeleteCategoryRequested == null || !await ConfirmDeleteCategoryRequested(cat))
            return;

        bool ok = RunDeleteCategoryAsync != null
            ? await RunDeleteCategoryAsync(cat.Name)
            : await categories.DeleteCategoryAsync(cat.Name);
        if (!ok) return;

        RemoveCategoryName(cat.Name);

        if (CurrentCategory.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
        {
            // 回退目标取自全量名单（不受当前搜索关键词影响）。
            CurrentCategory = _allCategoryNames.FirstOrDefault() ?? string.Empty;
        }

        CategoriesChangedRequested?.Invoke();
    }

    // 重命名分类：输入弹窗 → 合法性校验 → 同名校验 → 调 DataEngine 改名 → 同步 VM 属性与当前分类 → 通知刷新。
    [RelayCommand]
    private async Task RenameCategoryAsync(CategoryViewModel cat)
    {
        if (PromptRenameCategoryRequested == null) return;
        var newName = await PromptRenameCategoryRequested(cat);
        if (string.IsNullOrWhiteSpace(newName)) return;

        newName = newName.Trim();
        if (!FileNameValidator.IsValidCategoryName(newName))
        {
            if (InvalidCategoryNameRequested != null)
                await InvalidCategoryNameRequested(newName);
            return;
        }

        if (newName.Equals(cat.Name, StringComparison.OrdinalIgnoreCase)
            || _allCategoryNames.Any(n => n.Equals(newName, StringComparison.OrdinalIgnoreCase)))
        {
            RenameCategoryExistsRequested?.Invoke(newName);
            return;
        }

        bool ok = await categories.RenameCategoryAsync(cat.Name, newName);
        if (!ok)
        {
            RenameCategoryFailedRequested?.Invoke();
            return;
        }

        string oldName = cat.Name;
        // 名单换名 + 重算视图（VM 实例复用，实例名由 RenameCategoryName 内同步）。
        RenameCategoryName(oldName, newName);
        // 注意：必须用改名前的旧名判断“被重命名的分类是否就是当前正在查看的分类”，
        // 不能用改名后的 cat.Name（那永远不等于 CurrentCategory 的旧值），否则 CurrentCategory 不更新、
        // 分类栏按旧名重新选中会找不到项，导致重命名后高亮丢失。
        if (CurrentCategory.Equals(oldName, StringComparison.OrdinalIgnoreCase))
            CurrentCategory = newName;

        CategoriesChangedRequested?.Invoke();
    }

    // ---------- 表情操作（2.8）----------
    // 纯逻辑命令（无需 XamlRoot / Page 状态）直接放 VM；弹窗/批量写等 UI 行为通过下方事件请求 Page 层。

    // 复制图片到剪贴板（纯调用 ClipboardService）
    [RelayCommand]
    private async Task CopyMemeAsync(MemeViewModel vm)
        => await clipboard.CopyImageToClipboardAsync(vm.Model.LocalPath);

    // 用系统默认程序打开图片（纯进程启动）
    [RelayCommand]
    private void OpenMeme(MemeViewModel vm)
    {
        // 安全兜底：仅允许打开库内的图片文件（白名单见 AppConstants.ImageExtensions）。
        // UseShellExecute=true 会按文件关联交给 shell 处理，若不校验扩展名，
        // 配合被篡改的 metadata（key 可指向任意扩展名文件）将形成 shell 执行面。
        if (!AppConstants.IsImage(vm.Model.Extension)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = vm.Model.LocalPath,
                UseShellExecute = true
            });
        }
        catch { }
    }

    // 在资源管理器中定位并选中图片（纯调用 Utils）
    [RelayCommand]
    private void OpenMemeFolder(MemeViewModel vm)
        => Utils.OpenInExplorer(vm.Model.LocalPath, select: true, logTag: "打开所在文件夹");

    // 右键“多选”：进编辑模式并选中当前图片（纯 UI 行为，留 Page 层）
    public Action<MemeViewModel>? EnterEditModeAndSelectRequested { get; set; }

    [RelayCommand]
    private void MultiSelectMeme(MemeViewModel vm)
        => EnterEditModeAndSelectRequested?.Invoke(vm);

    // 重命名表情：输入弹窗（需 XamlRoot）→ 调 DataEngine 改名 → 同步 Title 属性
    public Func<MemeViewModel, Task<string?>>? PromptRenameMemeRequested { get; set; }

    [RelayCommand]
    private async Task RenameMemeAsync(MemeViewModel vm)
    {
        if (PromptRenameMemeRequested == null) return;
        var input = await PromptRenameMemeRequested(vm);
        if (string.IsNullOrWhiteSpace(input)) return;
        await engine.RenameMemeAsync(vm.Model, input);
        vm.Title = input;
    }

    // 删除单张表情（含确认弹窗 + 写锁 + 后台删除，依赖 Page 的 batchRunner，留 Page 层）
    public Action<MemeViewModel>? DeleteMemeRequested { get; set; }

    [RelayCommand]
    private void DeleteMeme(MemeViewModel vm)
        => DeleteMemeRequested?.Invoke(vm);

    // 批量操作按钮：导入/导出/重命名/删除（涉及文件选择器、选中项、batchRunner，留 Page 层）
    public Action? BatchImportRequested { get; set; }
    public Action? BatchExportRequested { get; set; }
    public Action? BatchRenameRequested { get; set; }
    public Action? BatchDeleteRequested { get; set; }

    [RelayCommand]
    private void BatchImport() => BatchImportRequested?.Invoke();

    [RelayCommand]
    private void BatchExport() => BatchExportRequested?.Invoke();

    [RelayCommand]
    private void BatchRename() => BatchRenameRequested?.Invoke();

    [RelayCommand]
    private void BatchDelete() => BatchDeleteRequested?.Invoke();

    // 单击表情项（普通模式=发送到外部窗口；Shift+单击=进编辑并选中；编辑模式=原生选中由控件托管）
    // 隐藏预览浮窗、解析外部窗口并发送等依赖 Page/Window 的 UI 行为通过请求本页。
    public Action? HidePreviewRequested { get; set; }
    public Action<MemeViewModel>? PasteToExternalRequested { get; set; }

    [RelayCommand]
    private void MemeTapped(MemeViewModel vm)
    {
        HidePreviewRequested?.Invoke();

        int index = MemeList.IndexOf(vm);

        bool shiftDown = InputKeyboardSource.GetKeyStateForCurrentThread(
            Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        // 非编辑模式下按住 Shift 点击：进编辑模式并选中当前图片
        if (!EditMode && shiftDown)
        {
            EnterEditModeAndSelectRequested?.Invoke(vm);
            return;
        }

        // 编辑模式：选中交给 GridView 原生处理，仅记录 Shift 连续选择锚点
        if (EditMode)
        {
            LastShiftAnchor = index;
            return;
        }

        // 普通模式：发送到前台外部窗口
        PasteToExternalRequested?.Invoke(vm);
    }

    // 当前视图所属的分类类型（全部表情 / 普通分类），纯 UI 视图状态
    [ObservableProperty]
    public partial CategoryKind CurrentCategoryKind { get; set; } = CategoryKind.Normal;

    // 当前选中的分类名（空串 = 全部表情视图），纯 UI 视图状态
    [ObservableProperty]
    public partial string CurrentCategory { get; set; } = string.Empty;

    // 多选（批量操作）模式开关，纯 UI 视图状态
    [ObservableProperty]
    public partial bool EditMode { get; set; }

    // 当前分类下的表情列表（绑定到 GridView），ReadOnly 集合，仅内部增删改
    public ObservableCollection<MemeViewModel> MemeList { get; } = new();

    // 设置页切换 ImageStretch 后调用：遍历当前表情列表，逐个通知 ImageStretch 变化，
    // 使 x:Bind(OneWay) 即时刷新所有缩略图的拉伸方式（无需重建列表/容器）。
    public void ApplyImageStretchToAll()
    {
        foreach (var vm in MemeList)
            vm.RefreshImageStretch();
    }

    // 左侧分类列表（绑定到分类栏），ReadOnly 集合，仅内部增删改
    public ObservableCollection<CategoryViewModel> CategoryList { get; } = new();

    // 全量分类名（顺序即分类栏顺序；由 Page 从引擎 GetCategories() 灌入）：
    // 分类的增 / 删 / 改名 / 重排 / 引擎重载都只维护这一份名单，分类栏视图由 ApplyCategoryView 重算。
    private readonly List<string> _allCategoryNames = new();

    // 名字 → VM 实例缓存：过滤 / 恢复时复用同一实例，避免分类栏容器整批重建（搜索不闪、保选中与滚动）。
    private readonly Dictionary<string, CategoryViewModel> _categoryVmByName = new(StringComparer.OrdinalIgnoreCase);

    // 名字 → 预计算搜索键：供分类搜索框复用拼音与跳字模糊匹配，分类数变更时同步清理。
    private readonly Dictionary<string, MemeSearchKey> _categorySearchKeys = new(StringComparer.OrdinalIgnoreCase);

    // 全量分类名（只读）：拖拽重排取"拖前全量基准"、右键移动菜单列目标分类都用它（不受搜索关键词影响）。
    public IReadOnlyList<string> AllCategoryNames => _allCategoryNames;

    // 当前分类搜索关键词（空 = 不过滤）。只驱动 CategoryList；
    // 表情搜索的关键词走 SearchService.Keyword，两者互不影响。
    public string CategoryFilterKeyword { get; private set; } = string.Empty;

    // 引擎侧全量分类名刷新（启动 / F5 / 设置改存放路径后由 Page 传入）：整体替换名单后重算视图。
    public void SetAllCategoryNames(IReadOnlyList<string> names)
    {
        _allCategoryNames.Clear();
        _allCategoryNames.AddRange(names);

        // 丢弃已不存在的名字对应的 VM（分类被删 / 改名后旧名不再出现），其余实例保留供复用。
        foreach (var name in _categoryVmByName.Keys.ToList())
            if (!_allCategoryNames.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
                _categoryVmByName.Remove(name);

        _categorySearchKeys.Clear();
        foreach (var name in _allCategoryNames)
            _categorySearchKeys[name] = SearchMatcher.BuildKey(name);

        ApplyCategoryView();
    }

    // 按关键词重算分类栏视图（支持原文包含、拼音与跳字模糊匹配）。
    // 关键词为空/空白 = 不过滤（视图 = 全量名单）。
    public void ApplyCategoryFilter(string? keyword)
    {
        CategoryFilterKeyword = string.IsNullOrWhiteSpace(keyword) ? string.Empty : keyword.Trim();
        ApplyCategoryView();
    }

    // 重算视图：把 CategoryList 差分同步为「全量名单 ∩ 关键词」，顺序严格跟随名单。
    // 用差分（而非 Clear+Add）是为了复用 VM 实例与 ListView 容器：搜索时只增删不匹配项，
    // 列表不整体重建，避免闪烁、滚动位置与选中容器丢失。
    private void ApplyCategoryView()
    {
        var kw = CategoryFilterKeyword;
        List<string> target;
        Dictionary<string, IReadOnlyList<MatchHighlightSpan>>? highlights = null;

        if (kw.Length == 0)
        {
            target = _allCategoryNames;
        }
        else
        {
            var normalized = SearchMatcher.NormalizeQuery(kw);
            target = new List<string>();
            highlights = new Dictionary<string, IReadOnlyList<MatchHighlightSpan>>(StringComparer.OrdinalIgnoreCase);

            foreach (var name in _allCategoryNames)
            {
                if (SearchMatcher.TryMatch(name, EnsureCategorySearchKey(name), normalized, out var spans))
                {
                    target.Add(name);
                    highlights[name] = spans;
                }
            }
        }

        // 1) 移除已不在视图里的项并清理旧高亮
        for (int i = CategoryList.Count - 1; i >= 0; i--)
        {
            string name = CategoryList[i].Name;
            if (!target.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                CategoryList[i].HighlightSpans = Array.Empty<MatchHighlightSpan>();
                CategoryList.RemoveAt(i);
            }
        }

        // 2) 按名单顺序对齐（复用已有实例 / 新建实例）并同步高亮区间
        for (int i = 0; i < target.Count; i++)
        {
            var name = target[i];
            var vm = GetOrCreateCategoryVm(name);
            vm.HighlightSpans = highlights != null && highlights.TryGetValue(name, out var spans)
                ? spans
                : Array.Empty<MatchHighlightSpan>();

            int cur = CategoryList.IndexOf(vm);
            if (cur < 0) CategoryList.Insert(i, vm);
            else if (cur != i) CategoryList.Move(cur, i);
        }
    }

    private MemeSearchKey EnsureCategorySearchKey(string name)
    {
        if (_categorySearchKeys.TryGetValue(name, out var key) && ReferenceEquals(key.SourceTitle, name))
            return key;

        key = SearchMatcher.BuildKey(name);
        _categorySearchKeys[name] = key;
        return key;
    }

    // 取名字对应的 VM（复用缓存实例）。图片计数由 Page 统一刷新（UpdateCategoryCounts），此处不读引擎。
    private CategoryViewModel GetOrCreateCategoryVm(string name)
    {
        if (!_categoryVmByName.TryGetValue(name, out var vm))
        {
            vm = new CategoryViewModel(name, 0);
            _categoryVmByName[name] = vm;
        }
        return vm;
    }

    // 新建分类（引擎已建好目录后调用）：追加到全量名单末尾并重算视图——搜索态下不匹配关键词的分类
    // 只留在名单里、不进视图（清空关键词后自然出现）。返回该分类的 VM。
    public CategoryViewModel InsertCategory(string name)
    {
        if (!_allCategoryNames.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
            _allCategoryNames.Add(name);

        _categorySearchKeys[name] = SearchMatcher.BuildKey(name);
        var vm = GetOrCreateCategoryVm(name);
        ApplyCategoryView();
        return vm;
    }

    // 分类被删除：从名单与视图一并移除。
    public void RemoveCategoryName(string name)
    {
        _allCategoryNames.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        _categoryVmByName.Remove(name);
        _categorySearchKeys.Remove(name);
        ApplyCategoryView();
    }

    // 分类改名：名单里换名（保持原位置），VM 实例沿用（实例名一并同步），再按新名字重算视图。
    public void RenameCategoryName(string oldName, string newName)
    {
        for (int i = 0; i < _allCategoryNames.Count; i++)
        {
            if (!_allCategoryNames[i].Equals(oldName, StringComparison.OrdinalIgnoreCase)) continue;
            _allCategoryNames[i] = newName;
            break;
        }

        _categorySearchKeys.Remove(oldName);
        _categorySearchKeys[newName] = SearchMatcher.BuildKey(newName);

        if (_categoryVmByName.Remove(oldName, out var vm))
        {
            // 实例名同步在这里做，避免"名单已换名、VM 还是旧名"的错位（视图按 VM.Name 判断归属）。
            vm.Name = newName;
            _categoryVmByName[newName] = vm;
        }

        ApplyCategoryView();
    }

    // 拖拽重排写回：用"合并后的全量顺序"整体替换名单顺序，视图随之对齐
    // （搜索态下未显示的分类也拿到新位置，清空关键词后顺序正确）。
    public void SetCategoryNameOrder(IReadOnlyList<string> orderedNames)
    {
        _allCategoryNames.Clear();
        _allCategoryNames.AddRange(orderedNames);
        ApplyCategoryView();
    }

    // “全部表情”虚拟项（左侧栏固定头项，Name 空串代表全部表情）
    public CategoryViewModel AllMemesVm { get; } = new("", 0);

    // 内部拖拽移动时暂存被拖的 meme 模型列表（非空即表示内部拖拽，区别于外部导入）
    public List<MemeModel>? DraggingMemes { get; set; }

    // 全量重载（F5）进行中标记：防止重载与自身/后台写任务并发重建缓存导致崩溃
    public bool Reloading { get; set; }

    public Debouncer? SearchDebouncer { get; set; }

    public Debouncer<string>? CategorySearchDebouncer { get; set; }

    // 悬停放大预览：当前待显示（已延迟、尚未弹出）的表情项
    public MemeViewModel? PendingPreviewVm { get; set; }

    // 悬停放大预览：预览浮窗锚定的 UI 元素（鼠标所在项）
    public Microsoft.UI.Xaml.FrameworkElement? PendingPreviewAnchor { get; set; }

    // 防止粘贴导入的分类对话框重入
    public bool PasteDialogOpen { get; set; }

    // 多选模式：Shift 连续选择的锚点（在 _memeList 中的索引）
    public int LastShiftAnchor { get; set; } = -1;

    // 搜索/列表查询：把"按分类 + 关键词查表情"的查询语义交给 SearchService，
    // 避免 Page 直接调 DataEngine。keyword 为空/空白时引擎不做过滤。
    public IReadOnlyList<MemeModel> QueryMemes(string? category, string? keyword)
        => search.Query(category, keyword);

    public IReadOnlyList<MatchHighlightSpan> GetTitleHighlights(string? hash)
        => search.GetTitleHighlights(hash);

    // 读取剪贴板内容类型（Ctrl+V 分流用）：纯逻辑 + 读剪贴板，不触碰 UI。
    // 由 MainPage.Root_KeyDown 在 Ctrl+V 时调用，决定"导入图片 / 放行给搜索框 / 弹提示"。
    // 日志前缀与 MainPage.Log 保持一致（[MemeManager] + [粘贴]）。
    public ClipboardContentKind GetClipboardContentKind()
    {
        var view = Clipboard.GetContent();
        if (view == null)
        {
            Logger.Log("[MemeManager] [粘贴] 触发了 Ctrl+V，但剪贴板为空(GetContent=null)");
            return ClipboardContentKind.Empty;
        }

        // 列出当前剪贴板包含的格式，便于排查与打点
        var formats = string.Join(",", view.AvailableFormats);
        Logger.Log($"[MemeManager] [粘贴] 触发了 Ctrl+V，内容类型: [{formats}]");

        bool hasBitmap = view.Contains(StandardDataFormats.Bitmap);
        bool hasStorageItems = view.Contains(StandardDataFormats.StorageItems);
        Logger.Log($"[MemeManager] [粘贴] 判定: Bitmap={hasBitmap}, StorageItems={hasStorageItems}");
        return (hasBitmap || hasStorageItems) ? ClipboardContentKind.Image : ClipboardContentKind.NotImage;
    }

    // 分类输入弹窗请求：参数为弹窗默认分类名（未分类 / 当前分类），返回用户输入（取消/空白返回 null）。
    public Func<string, Task<string?>>? PromptPasteCategoryRequested { get; set; }

    // 分类名非法提示请求：参数为非法分类名（安全校验失败时提示，见 FileNameValidator）。
    public Func<string, Task>? InvalidCategoryNameRequested { get; set; }

    // 批量导入请求：参数 (待导入路径, 目标分类)。进度条/写锁/UI 收尾等编排留 Page。
    public Func<IEnumerable<string>, string, Task>? RunBatchImportRequested { get; set; }

    [RelayCommand]
    private async Task PasteAsync()
    {
        string? category = CurrentCategoryKind == CategoryKind.All ? AppConstants.UncategorizedCategory : CurrentCategory;
        await PasteFromClipboardAsync(category);
    }

    // 剪贴板图片导入主流程（右键粘贴传具体分类名跳过弹窗；Ctrl+V 传 null 走弹窗）。
    public async Task PasteFromClipboardAsync(string? categoryName)
    {
        try
        {
            var view = Clipboard.GetContent();
            if (view == null)
            {
                // 兜底：类型判断与真正取数之间剪贴板被清空（概率极低）
                Logger.Log("[MemeManager] [粘贴] 导入前剪贴板已变为空");
                return;
            }

            // 类型过滤：右键菜单路径没有 Root_KeyDown 的预判，走到这里必须是图片/图片路径类内容
            // （Ctrl+V 路径已在 Root_KeyDown 判过，重复判断无害）。判定与 GetClipboardContentKind 一致。
            if (!view.Contains(StandardDataFormats.Bitmap) && !view.Contains(StandardDataFormats.StorageItems))
            {
                Logger.Log("[MemeManager] [粘贴] 剪贴板内容不是图片，跳过导入");
                return;
            }

            var category = await PromptCategoryForPasteAsync(categoryName);
            if (category == null) return;

            var (paths, temps) = await CollectClipboardImportPathsAsync(view);
            try
            {
                if (paths.Count == 0)
                {
                    Logger.Log("[MemeManager] [粘贴] 导入失败或内容为空");
                    return;
                }
                // 统一走 Page 的批量导入（含写入锁守卫、进度条、分类守卫刷新、单张重复弹窗）
                if (RunBatchImportRequested != null)
                    await RunBatchImportRequested(paths, category);
            }
            finally
            {
                foreach (var t in temps)
                {
                    try { File.Delete(t); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log("[MemeManager] [粘贴] PasteFromClipboardAsync 失败: " + ex);
        }
    }

    // 分类决策：categoryName 非空（右键粘贴已确定目标分类）→ 直接采用，跳过弹窗输入；
    // 为空（Ctrl+V）→ 弹窗输入分类名（默认值 = 全部视图下"未分类"，否则当前分类）。
    private async Task<string?> PromptCategoryForPasteAsync(string? categoryName)
    {
        // 防止高速事件重入：对话框已打开时直接返回
        if (PasteDialogOpen)
        {
            Logger.Log("[MemeManager] [剪贴板] 分类对话框重入，跳过");
            return null;
        }
        PasteDialogOpen = true;

        try
        {
            // 右键粘贴：目标分类已由调用方确定（当前分类 / 未分类）。
            // 该分类要么已存在（当前视图），要么由导入环节按需创建（未分类），无需在此校验/新建。
            if (!string.IsNullOrWhiteSpace(categoryName))
                return categoryName;

            // Ctrl+V：弹窗输入分类名
            var defaultName = CurrentCategoryKind == CategoryKind.All ? AppConstants.UncategorizedCategory : CurrentCategory;
            var name = await (PromptPasteCategoryRequested?.Invoke(defaultName) ?? Task.FromResult<string?>(null));
            if (string.IsNullOrWhiteSpace(name))
            {
                Logger.Log("[MemeManager] [剪贴板] 取消粘贴");
                return null;
            }

            // 分类名严格校验（拒绝 "."/".."、路径分隔符、非法字符等，见 FileNameValidator.IsValidCategoryName）。
            // 安全审计 Critical：此前零校验，输入 ".." 会经 Path.Combine(_baseDir, "..") 越界写/删父目录。
            if (!FileNameValidator.IsValidCategoryName(name))
            {
                Logger.Log($"[MemeManager] [剪贴板] 分类名非法，已取消粘贴: {name}");
                if (InvalidCategoryNameRequested != null)
                    await InvalidCategoryNameRequested(name);
                return null;
            }

            if (!_allCategoryNames.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                // 仅在引擎真正创建成功后才加入 UI 列表；失败（如目录已存在）则取消本次粘贴，
                // 避免 UI 出现指向错误目录的分类项。
                bool added = await categories.AddCategoryAsync(name);
                if (!added)
                {
                    Logger.Log($"[MemeManager] [剪贴板] 新建分类失败，已取消粘贴: {name}");
                    return null;
                }
                InsertCategory(name);
                Logger.Log($"[MemeManager] [剪贴板] 新建分类 {name}");
            }
            return name;
        }
        finally
        {
            PasteDialogOpen = false;
        }
    }

    // 从剪贴板收集待导入的源路径：StorageItems 直接用原路径，Bitmap 先落地临时文件。
    // 返回 (待导入路径, 需事后清理的临时文件路径)。实际导入交给 RunBatchImportRequested 统一处理。
    // 逐项隔离异常并保留完整诊断信息：第三方的 FileDrop（如 QQ）可能给出无法物化的 shell 项，
    // 单项失败不应阻断其余项与 Bitmap 兜底。
    private async Task<(List<string> paths, List<string> temps)> CollectClipboardImportPathsAsync(DataPackageView view)
    {
        var paths = new List<string>();
        var temps = new List<string>();

        bool hasStorageItems = view.Contains(StandardDataFormats.StorageItems);
        bool hasBitmap = view.Contains(StandardDataFormats.Bitmap);
        Logger.Log($"[MemeManager] [Paste] 收集开始: StorageItems={hasStorageItems}, Bitmap={hasBitmap}, " +
                   $"formats=[{string.Join(",", view.AvailableFormats)}]");

        if (hasStorageItems)
        {
            try
            {
                var items = await view.GetStorageItemsAsync();
                Logger.Log($"[MemeManager] [Paste] StorageItems 数量={items.Count}");
                foreach (var item in items)
                {
                    try
                    {
                        if (item is StorageFile file)
                        {
                            string fileType = file.FileType;
                            string path = file.Path;
                            bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);
                            Logger.Log($"[MemeManager] [Paste] 文件项: type={fileType} path=[{path}] exists={exists}");
                            if (AppConstants.IsImage(fileType) && exists) paths.Add(path);
                        }
                        else
                        {
                            Logger.Log($"[MemeManager] [Paste] 非文件项: {item?.GetType().FullName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Log($"[MemeManager] [Paste] 读取文件项失败: {ex}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"[MemeManager] [Paste] GetStorageItemsAsync 失败: {ex}");
            }
        }

        // StorageItems 拿不到有效图片时继续尝试 Bitmap（QQ 的 FileDrop 可能只是壳）
        if (paths.Count == 0 && hasBitmap)
        {
            try
            {
                var streamRef = await view.GetBitmapAsync();
                using var stream = await streamRef.OpenReadAsync();
                var tempPath = Path.Combine(Path.GetTempPath(), $"meme_{Guid.NewGuid():N}.png");
                using (var outStream = File.Create(tempPath))
                {
                    await stream.AsStreamForRead().CopyToAsync(outStream);
                }
                paths.Add(tempPath);
                temps.Add(tempPath);
                Logger.Log($"[MemeManager] [Paste] 已从 Bitmap 落地临时文件: {tempPath}");
            }
            catch (Exception ex)
            {
                Logger.Log($"[MemeManager] [Paste] GetBitmapAsync 失败: {ex}");
            }
        }

        // WinRT 两条路都拿不到时，直接读原始的 CF_HDROP 兜底
        if (paths.Count == 0)
        {
            try
            {
                foreach (var path in clipboard.GetClipboardFilePathsByWin32())
                {
                    bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);
                    Logger.Log($"[MemeManager] [Paste] Win32 文件项: path=[{path}] exists={exists}");
                    if (AppConstants.IsImage(Path.GetExtension(path)) && exists) paths.Add(path);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"[MemeManager] [Paste] Win32 读取剪贴板失败: {ex}");
            }
        }

        Logger.Log($"[MemeManager] [Paste] 收集结束: paths={paths.Count}, temps={temps.Count}");
        return (paths, temps);
    }
}
