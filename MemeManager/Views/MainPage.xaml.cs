using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace MemeManager.Views;

public sealed partial class MainPage : Page, IExternalDropPage, IImageReleasablePage, IImportExportUi, IMemeOperationUi
{
    // 批量操作进度条（顶部 InfoBar）封装；构造时绑定 XAML 控件
    private readonly BatchProgressHelper _batchProgress;

    // 批量操作统一编排器（后台化 + 进度条 + UI 收尾 + 写锁）
    private readonly ImageBatchOperationRunner _batchRunner;

    // 导入/导出业务服务（Phase 3.2）：承接 RunBatchImportAsync / BatchExportCoreAsync / TryGuardWrite，
    // 编排仍委托 _batchRunner，UI 弹窗经 IImportExportUi（本页实现）回 Page。
    private readonly ImportExportService _importExport;

    // 剪贴板服务（Phase 3.3，原 PasteService）：复制图片到剪贴板 / 发到外部窗口。
    private readonly ClipboardService _clipboard = App.GetService<ClipboardService>();

    // 表情写操作服务（Phase 3.4）：承接删除 / 移动 / 移动冲突守卫；编排仍委托 _batchRunner，UI 弹窗经 IMemeOperationUi（本页实现）。
    private readonly MemeOperationService _memeOps;

    // 分类管理服务（Phase 3.5）：承接分类增删改 + 计数计算。
    private readonly CategoryService _categories = App.GetService<CategoryService>();

    private readonly ConfigService ConfigService = App.GetService<ConfigService>();

    // 便捷属性：当前是否处于“全部表情”视图（判断一律走 Kind，不受文件夹名影响）
    private bool IsAllMemesView => ViewModel.CurrentCategoryKind == CategoryKind.All;

    // 外部拖入/导入时的目标分类：
    // 全部表情视图没有具体归属分类，落入“未分类”兜底分类（不存在则创建）；
    // 普通分类视图则按当前分类导入。
    private string ImportTargetCategory =>
        IsAllMemesView ? AppConstants.UncategorizedCategory : ViewModel.CurrentCategory;

    private readonly MemeDataEngine _engine = App.GetService<MemeDataEngine>();

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    // 等待 x:Load 重建完成的门控标志：ShowWindow 置 IsUiLoaded=true 后，
    // MemeGridView / CategoryPanel 异步重建，两个都 Loaded 才能安全重绑数据与恢复交互。
    private bool _awaitingUiReload;

    // 三个列表的首次初始化是否已完成。
    private bool _gridDataInitialized;

    public MainPage()
    {
        InitializeComponent();

        DataContext = App.GetService<MainViewModel>();

        // Phase 2：把按钮/意图入口从 Click 迁到 VM Command；依赖窗口/XamlRoot/页面状态的
        // UI 副作用通过 VM 的委托属性（Action/Func）回调本页。单 Page 对接场景下用 '=' 赋值，
        // 新 Page 实例会覆盖旧的，VM（单例）上永远只有 1 份，天然不累积（根除 R3 泄漏）。
        WireViewModelEvents();

        _batchProgress = new BatchProgressHelper(BatchProgressInfoBar, BatchProgressBar, BatchProgressCount, BatchProgressText);

        _batchRunner = new ImageBatchOperationRunner(_batchProgress, DispatcherQueue, new BatchUiContext
        {
            IsClosing = () => App.MainWindow.IsClosing,
            IsVisible = () => App.MainWindow.IsAppVisible,
            CurrentCategory = () => ViewModel.CurrentCategory,
            IsAllMemesView = () => IsAllMemesView,
            UpdateCategoryCounts = UpdateCategoryCounts,
            RefreshMemesView = RefreshMemesView,
            InsertMemesView = InsertMemesView,
            RemoveFromCurrentView = RemoveFromCurrentView,
        });

        _importExport = new ImportExportService(
            _engine,
            _batchRunner,
            this,
            ConfigService,
            App.GetService<IOcrService>());
        _memeOps = new MemeOperationService(_engine, _batchRunner, this);

        ApplyMiniModeVisibilityFromConfig();

        PreviewPopupControl.Configure(ConfigService, Placement.Above, "[预览]");

        // 应用持久化的分类栏宽度（每次导航重建都会执行，读 Config 当前值）。
        CategoryColumn.Width = new GridLength(ConfigService.Config.CategoryWidth);

        // 动态限制分类栏上限：不能超过窗口内容宽 - 内容区最小保留宽（拖不出去、不挤没内容区）。
        SizeChanged += (_, _) => UpdateCategoryMaxWidth();
        UpdateCategoryMaxWidth();

        // GridSplitter 无"拖动完成"回调：监听列宽变化 + 防抖写盘，实现拖动结束后保存。
        _categoryWidthSaveDebouncer = new AsyncDebouncer(AppConstants.CategoryListSizeChangedDebounce, async (token) => { if (!token.IsCancellationRequested) { await SaveCategoryWidthAsync(); } });
        CategoryColumn.RegisterPropertyChangedCallback(
            ColumnDefinition.WidthProperty, (d, e) => _categoryWidthSaveDebouncer.Trigger());

        // 应用分类栏分隔条开关（隐藏则不可见、不可拖）
        CategorySplitter.Visibility = ConfigService.Config.CategorySplitterEnabled ? Visibility.Visible : Visibility.Collapsed;

        // 重置分类列表的宽度为默认值
        WeakReferenceMessenger.Default.Register<ResetCategorySplitterMesssage>(this, (recipient, message) =>
        {
            ResetCategoryColumnWidth();
        });

        // 设置页切换"分类栏分隔条"开关：即时显示/隐藏分隔条
        WeakReferenceMessenger.Default.Register<CategorySplitterEnabledMessage>(this, (recipient, message) =>
        {
            CategorySplitter.Visibility = message.Enabled ? Visibility.Visible : Visibility.Collapsed;
        });

        WeakReferenceMessenger.Default.Register<OmpFullBackupRequestedMessage>(this, (recipient, message) =>
        {
            _ = FullBackupOmpCoreAsync();
        });

        WeakReferenceMessenger.Default.Register<OmpFullRestoreRequestedMessage>(this, (recipient, message) =>
        {
            _ = RestoreOmpCoreAsync();
        });

        // 置顶开关：与窗口当前置顶状态同步（窗口级状态由 MainWindow 持有）
        TopMostToggle.IsChecked = App.MainWindow.IsTopMost;

        // 订阅数据目录文件监听：图片从库中消失/新增（外部拖出/被删/手动加图）时，
        // 就地更新对应分类控件并提示用户（与引擎解耦，逻辑全在页面层）。
        // 抽成 Subscribe/Unsubscribe 成对方法：F5 刷新会重建 Watcher，刷新后需重新订阅。
        SubscribeWatcher();

        // 分类栏绑定 ViewModel.CategoryList（唯一集合：无关键词=全量，有关键词=匹配子集）。
        // 全量分类名由 LoadCategories 从引擎灌入 VM，视图由 VM 内部重算；此处只清空搜索状态。
        ViewModel.ApplyCategoryFilter(null);

        SettingsFlyout.Closed += SettingsFlyout_Closed;

        // 页面销毁（Full↔Mini 切换导航离开/程序退出）时显式断开 x:Bind 绑定引用，
        // 兜底 WinUI 3 Reference Tracker 的清理（页面反复重建场景）。
        Unloaded += MainPage_Unloaded;

        // 键盘事件由 MainWindow 内容根转发（见 MainWindow.ForwardKeyDown），
        // 否则无任何控件获焦时按键不会冒泡到 Page。
        this.Loaded += (_, _) =>
        {
            // x:Load 元素在构造函数执行期尚未构造（x:Bind 于 Loading 阶段才 applied，
            // 此时才按 x:Load 的值构造/跳过元素），构造期访问其 x:Name 恒为 null。
            EnsureGridInitialized();

            RootGrid.Focus(FocusState.Programmatic);
            // Full 模式标题栏：把顶部空拖拽条（TitleStrip）注册为窗口标题栏区域。
            // 仅此条可拖拽窗口；工具栏/搜索框在下方客户端区，不受系统三键覆盖影响。
            App.MainWindow.SetTitleBarElement(TitleStrip);
            // 标题文本由 XAML 绑定到 MainWindow.WindowTitle（含 AppName + 版本），此处无需赋值。

            // 标题条 Logo：用发布必拷贝的 AppIcon.ico（与托盘图标同源，见 MainWindow.AppIconPath），
            // 以绝对路径加载，避免 XAML 松散引用 png 在非打包发布时丢失。
            try
            {
                var iconPath = AppConstants.IconPath;
                if (iconPath != null)
                    TitleStripLogo.Source = new BitmapImage(new Uri(iconPath));
            }
            catch (Exception ex)
            { Logger.Log("[TitalBar] 加载 Logo 失败: " + ex.Message); }
        };

        SaveLastCategoryDebouncer = new(AppConstants.LastCategorySaveDebounce, async (category) =>
        {
            await FlushLastCategory(category);
            return;
        });

        // 页面重建（Full↔Mini 切换会 new 新 MainPage）后与单例 VM 的编辑模式状态对齐：
        // 若 VM 仍处于编辑模式，补齐编辑模式 UI（按钮文案/批量栏），
        // 避免出现"非编辑外观 + 右上角复选框"的错位显示（复选框中残留 bug）。
        if (ViewModel.EditMode)
        {
            EditButton.Content = Localization.Get("Meme_Done");
            BatchBar.Visibility = Visibility.Visible;
        }

        ViewModel.SearchDebouncer = new Debouncer(AppConstants.SearchBoxDebounce, () =>
        {
            RefreshMemesView();
        });

        // 分类搜索框防抖：只刷新分类栏（视图重算 + 计数 + 空状态 + 选中视觉 + 排序快照）。
        ViewModel.CategorySearchDebouncer = new Debouncer<string>(AppConstants.CategorySearchBoxDebounce, ApplyCategorySearch);
    }

    private void MainPage_Unloaded(object sender, RoutedEventArgs e)
    {
        Unloaded -= MainPage_Unloaded;
        DetachAllGridThumbnails();
        // 显式停止 x:Bind 跟踪：断开绑定对象对 VM/事件的订阅，让页面销毁后可被 GC。
        // 隐藏窗口（SW_HIDE）不会触发 Unloaded，此处只在页面真正被导航替换/销毁时执行。
        Bindings?.StopTracking();

        // 退订引擎文件监听：FileWatcher 是单例 MemeDataEngine 的成员，订阅用的是本页的实例方法，
        // 不退订则引擎会一直持有本页，页面被导航替换后无法回收（每次切模式泄漏一棵 Page 对象图）。
        // 隐藏窗口不触发 Unloaded，所以隐藏期间监听照常有效（呼出时数据已是最新），互不影响。
        UnsubscribeWatcher();
    }

    // 把 VM 的"请求"委托属性接到本页的 UI 实现。全部用 '=' 赋值（非 +=）：MainViewModel 是
    // 单例且只被本页对接，'=' 覆盖式天然不累积，新页实例替换旧引用后旧页可被 GC，
    // 无需在 Unloaded 里 -= 反订阅（根除单例 VM 事件累积泄漏 R3）。
    private void WireViewModelEvents()
    {
        // Phase 2.1：刷新入口（业务逻辑 RefreshDataAsync 仍留本页）
        ViewModel.RefreshRequested = RefreshDataAsync;
        // Phase 2.2：设置浮窗（UI 行为留本页）
        ViewModel.SettingsRequested = ShowSettingsFlyout;
        // Phase 2.3：Mini 模式（切窗口模式 UI 行为留本页）
        ViewModel.MiniModeRequested = SwitchToMiniMode;
        // Phase 2.4：编辑（多选）模式切换
        ViewModel.EditModeRequested = ToggleEditMode;
        // Phase 2.5：全选/取消全选
        ViewModel.SelectAllRequested = ToggleSelectAll;
        // Phase 2.6：新建分类（与分类右键共用入口）
        ViewModel.NewCategoryRequested = async () => await ShowAddCategoryDialog();
        // 2.7：分类数据变更后刷新表情列表（VM 只发通知，刷新逻辑留本页）
        ViewModel.CategoriesChangedRequested = () =>
        {
            // 分类增删改后：分类栏视图已由 VM 内部按当前关键词重算（搜索态同样生效），这里做分类栏 UI 收尾。
            // 选中态按 CurrentCategory 在分类栏视图里重新断言（删除分类后 CurrentCategory 已切到新分类；
            // 搜索态下选中项可能已不在视图里 → 保持不选中）。
            RefreshCategoryPaneUi();

            RefreshMemesView();
        };
        // 2.7：删除分类确认弹窗（VM 无 XamlRoot，弹窗 UI 留本页）
        ViewModel.ConfirmDeleteCategoryRequested = async cat =>
        {
            var result = await DialogHelper.ConfirmDeleteCategoryAsync(XamlRoot, cat.Name);
            return result == ContentDialogResult.Primary;
        };
        ViewModel.RunDeleteCategoryAsync = async categoryName =>
        {
            if (!TryGuardWrite()) return false;
            int totalCount = Math.Max(1, _engine.GetMemes(categoryName).Count);
            bool ok = false;
            await _batchRunner.RunAsync(
                BatchOperationKind.Delete,
                totalCount,
                async progress => ok = await _engine.DeleteCategoryAsync(categoryName, progress),
                affectedModels: null,
                occupyWriteLock: true);
            return ok;
        };
        // 2.7：重命名分类输入弹窗
        ViewModel.PromptRenameCategoryRequested = cat => DialogHelper.PromptRenameCategoryAsync(XamlRoot, cat.Name);
        // 2.7：重命名分类失败提示
        ViewModel.RenameCategoryExistsRequested = name => DialogHelper.ShowCategoryExistsAsync(XamlRoot, name);
        ViewModel.RenameCategoryFailedRequested = () => DialogHelper.ShowRenameCategoryFailedAsync(XamlRoot);

        // 2.7.1：粘贴导入（右键空白菜单 / Ctrl+V 共用，逻辑在 VM）——弹窗与批量导入依赖
        // XamlRoot / UI 编排器，留本页实现，VM 经委托回调回 Page。
        ViewModel.PromptPasteCategoryRequested = defaultName => DialogHelper.PromptPasteCategoryAsync(XamlRoot, defaultName);
        ViewModel.InvalidCategoryNameRequested = async name => await DialogHelper.ShowInvalidCategoryNameAsync(XamlRoot, name);
        ViewModel.RunBatchImportRequested = async (files, category) => await RunBatchImportAsync(files, category);

        // 2.8：表情项级命令（VM 只发请求，弹窗/批量写/选中项等依赖 Page 状态的逻辑留本页）
        ViewModel.EnterEditModeAndSelectRequested = vm => EnterEditModeAndSelect(vm);
        ViewModel.PromptRenameMemeRequested = vm => DialogHelper.PromptRenameMemeAsync(
            XamlRoot,
            vm.Title,
            ct => App.GetService<IOcrService>().RecognizeAsync(vm.Model.LocalPath, vm.Title, ct),
            initialOcrRules: ConfigService.Config.OcrPostProcessRules);
        ViewModel.DeleteMemeRequested = vm => _ = DeleteMemeCoreAsync(vm);
        ViewModel.BatchImportRequested = async () => await BatchImportCoreAsync();
        ViewModel.BatchExportRequested = async () => await BatchExportCoreAsync();
        ViewModel.BatchRenameRequested = async () => await BatchRenameCoreAsync();
        ViewModel.BatchDeleteRequested = async () => await DeleteSelectedMemesAsync();
        // 2.9：单击表情项转发到 VM 命令；隐藏预览浮窗、发送到外部窗口等 UI 行为留本页
        ViewModel.HidePreviewRequested = () => HidePreviewPopup(reason: "Tapped");
        ViewModel.PasteToExternalRequested = async vm =>
        {
            var target = App.MainWindow.ResolveExternalPasteTarget();
            if (target == IntPtr.Zero)
            {
                Log("单击(发送模式): 未解析到有效外部窗口，取消本次粘贴");
                return;
            }
            Log($"单击(发送模式): 发送图片 {vm.Title} 到前台窗口 target={target}");
            await _clipboard.OutputMemeToCursorAsync(vm.LocalPath, target);
            await _engine.IncrementUsageAsync(vm.Hash);
        };
    }

    // 供设置页在“浏览”修改存放路径后即时刷新（分类/表情）
    public void ReloadData()
    {
        // 重载（设置保存/Mini→Full）场景：以内存当前分类为准，不被尚未 flush 的旧 config 覆盖。
        LoadCategories(restoreSelectionFromConfig: false);
    }

    // 窗口显示/隐藏时由 MainWindow 调用：控制列表 ItemsSource 的挂载与释放。
    // 可见时重新绑回数据源并恢复选中视觉；隐藏时断开 ItemsSource 释放 GPU 纹理。
    public void SetMemeViewVisible(bool visible)
    {
        // 控件尚未构造（x:Load 卸载态，或调用早于 x:Bind applied）时跳过：
        // 首次初始化与重绑分别由 Page.Loaded → EnsureGridInitialized、重建门控 UiElement_Loaded 兜底。
        if (MemeGridView is null || CategoryList is null || AllMemesList is null)
        {
            Log("[x:Load] 控件未就绪，跳过 SetMemeViewVisible");
            return;
        }

        if (visible)
        {
            bool rebind = MemeGridView.ItemsSource != ViewModel.MemeList;
            if (rebind)
            {
                // 分类栏与首次初始化绑同一个集合（ViewModel.CategoryList）：ItemsSource 恒定，
                // 避免"ListView 重排的集合"与"代码里读回的集合"不是同一个（分类拖拽重排失效的根因）。
                CategoryList.ItemsSource = ViewModel.CategoryList;
                MemeGridView.ItemsSource = ViewModel.MemeList;
            }
            // 隐藏时 ReleaseCategoryList 会置空 AllMemesList 的 ItemsSource：重绑时重建固定单项集合
            if (AllMemesList.ItemsSource == null)
                AllMemesList.ItemsSource = new ObservableCollection<CategoryViewModel> { ViewModel.AllMemesVm };
            // 隐藏时 CategoryList.ItemsSource 被置空导致选中容器销毁、蓝条/高亮丢失；
            // 重新绑回后必须重新断言选中，待容器生成后再设回以恢复视觉。
            // 但若 ItemsSource 未重绑且 sel 已是当前选中项，则跳过：避免无谓的
            // 取消选中→重新选中视觉切换（容器回收 + 鼠标悬停易触发 ListViewBaseItemChrome 崩溃）。
            if (ViewModel.CurrentCategoryKind == CategoryKind.All)
            {
                // 虚拟分类（如“全部表情”）：恢复对应的虚拟列表项选中，不回退到普通分类、不改写 LastCategory。
                if (rebind || AllMemesList.SelectedItem != ViewModel.AllMemesVm)
                {
                    AllMemesList.SelectedItem = ViewModel.AllMemesVm;
                }
            }
            else
            {
                // 搜索态下选中项可能不在视图里：此时不选中任何项（不回退到第一项，避免误切分类）。
                var sel = ViewModel.CategoryList.FirstOrDefault(c => c.Name == ViewModel.CurrentCategory);
                if (sel is null && ViewModel.CategoryFilterKeyword.Length == 0)
                    sel = ViewModel.CategoryList.FirstOrDefault();
                if (sel != null && (rebind || CategoryList.SelectedItem != sel))
                {
                    CategoryList.SelectedItem = null;
                    SelectCategoryItem(sel);
                }
            }

            // x:Load 重建出的新 GridView 会回到 XAML 默认的 SelectionMode=None，而 VM 的
            // EditMode 仍是 true。不补回多选模式的话，退出编辑模式时 SelectedItems.Clear()
            // 会在 None 模式下抛 COMException(0x8000FFFF/E_UNEXPECTED)。
            if (ViewModel.EditMode)
            {
                ReapplyEditModeState();
                SyncSelectionToViewModels();
                UpdateBatchButtons();
            }
        }
        else
        {
            // 隐藏时断开图像资源引用（GPU 纹理随后由框架回收）；GC 由 MainWindow 统一执行。
            // 摘容器（ItemsSource=null 卸载 Image、释放 GPU 纹理）在 ReleaseImages 内完成，
            // 由 HideWindow 以 detachItemsSource:true 驱动。
            ReleaseImages(detachItemsSource: true);
        }
    }

    // 三个列表的首次 ItemsSource 赋值 + 分类数据加载（幂等）。
    // 不能放在构造函数里：x:Load 元素在 x:Bind applied（Page.Loading 阶段）之前不存在，
    // 构造期访问其 x:Name 恒为 null。正常启动由 Page.Loaded 调用；
    // --hidden 启动时首帧即处于卸载态（StartHidden 早于 Loading 把 IsUiLoaded 置 false，
    // 元素压根未构造），改由重建门控 UiElement_Loaded 在元素就绪后补跑。
    private void EnsureGridInitialized()
    {
        if (_gridDataInitialized) return;
        if (CategoryList is null || MemeGridView is null || AllMemesList is null) return;
        _gridDataInitialized = true;

        CategoryList.ItemsSource = ViewModel.CategoryList;
        MemeGridView.ItemsSource = ViewModel.MemeList;
        // 必须先给 AllMemesList 赋 ItemsSource，再 LoadCategories（其内部会选中 AllMemesVm），
        // 否则选中因 ItemsSource 为 null 而失效（#7）。
        AllMemesList.ItemsSource = new ObservableCollection<CategoryViewModel> { ViewModel.AllMemesVm };
        LoadCategories();
        Log("[x:Load] 网格/分类面板首次初始化完成");
    }

    // 由 MainWindow 显示/隐藏流程调用，切换重型控件的加载开关。
    // 返回 true 表示刚从卸载态切回调用方需等待 UiElement_Loaded 门控完成后续恢复；
    // 返回 false 表示控件本来就在视觉树上（未卸载过，或最小化恢复），调用方可立即走原同步路径。
    public bool SetUiLoaded(bool loaded)
    {
        if (ViewModel.IsUiLoaded == loaded) return false;
        ViewModel.IsUiLoaded = loaded;
        _awaitingUiReload = loaded;
        if (loaded)
            Log("[x:Load] 已发出重建指令，等待网格/分类面板 Loaded");
        else
            Log("[x:Load] 已卸载网格/分类面板");
        return loaded;
    }

    // MemeGridView / CategoryPanel 的 Loaded：x:Load 重建完成信号。
    // 两个都就绪后，执行原 ShowWindow 同步链里的“重绑数据(SetMemeViewVisible)”与“恢复交互(ResumeInteractions)”。
    private void UiElement_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_awaitingUiReload) return;
        if (MemeGridView is null || CategoryPanel is null) return; // 尚未全部重建，等下一个 Loaded
        _awaitingUiReload = false;
        // 首次初始化可能因 x:Load 卸载态而未跑过（--hidden 启动），此处补跑（幂等）。
        EnsureGridInitialized();
        SetMemeViewVisible(true);
        ResumeInteractions();
        Log("[x:Load] 网格/分类面板重建完成，已重绑数据并恢复交互");
    }

    // 释放分类栏控件（与图片资源分开管理）：
    // 隐藏窗口时卸载分类 ListView 容器，让 ListViewItem 容器 + x:Bind 绑定对象 +
    // ContextFlyout 可被回收。恢复由 SetMemeViewVisible(true) 完成（重绑 + 选中视觉）。
    // 分类只存在于 MainPage（MiniPage 的分类是 ComboBox，每次进入都重建，无需释放）。
    public void ReleaseCategoryList()
    {
        // 控件尚未构造时（--hidden 启动，或在 x:Load 卸载态被重复调用）无可释放，直接跳过。
        if (CategoryList is null || AllMemesList is null) return;

        CategoryList.ItemsSource = null;
        AllMemesList.ItemsSource = null;
    }

    // IImageReleasablePage：仅断引用，不 GC（GC 由 MainWindow 在隐藏/切模式后统一调用）。
    // detachItemsSource=true 仅在隐藏窗口时使用（视觉树保留）：摘掉网格 ItemsSource 让
    // Image 容器卸载、GPU 纹理被框架回收；切模式（视觉树即将被导航卸载）传 false，避免
    // 在导航前扰动容器状态（曾导致切回空白，85eb33c 即因此误删此步）。
    public void ReleaseImages(bool detachItemsSource)
    {
        DetachAllGridThumbnails();

        // 释放图像资源：遍历表情 VM 断开其预览图 BitmapImage 引用。
        foreach (var vm in ViewModel.MemeList)
            vm.ClearImages();

        // 仅清 VM 字段不够——Image.Source 仍引用旧 BitmapImage，GPU 纹理不会释放；
        // 摘容器后 Image 从可视化树移除，WinUI 框架在下一帧释放纹理。
        if (detachItemsSource)
        {
            // 控件尚未构造（--hidden 启动走 HideWindow(force:true) 绕过幂等早退）时
            // 无可摘容器，仅断 VM 位图引用即可；元素重建后由 SetMemeViewVisible 重绑。
            if (MemeGridView is not null)
            {
                MemeGridView.ItemsSource = null;
                MemeGridView.UpdateLayout();
            }

            // 新增：强制走一帧布局，逼 Compositor 处理回收队列
            var tcs = new TaskCompletionSource<bool>();
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                // 空操作，但会推进一帧
                tcs.SetResult(true);
            });
            // 同步等待一帧（隐藏时用户无感知）
            tcs.Task.Wait(100);
        }

        HidePreviewPopup(true, "ReleaseImages");
    }

    internal void ShowSettingsFlyout()
    {
        // 单例浮窗页：反复打开只 new 一次、常驻复用（避免 WinUI 对反复 new 的 Page 回收不彻底）。
        var page = App.GetService<SettingsPage>();
        page.OnShow();
        // RequestClose 用 '=' 覆盖为当前 MainPage 的 SettingsFlyout 句柄（MainPage 每次导航重建，
        // 用 '=' 覆盖不会累积；若用 '=' 已在构造处理则此行为可选）。指向最新的 MainPage。
        page.RequestClose = (_, _) => SettingsFlyout.Hide();
        SettingsFlyout.Content = page;
        SettingsFlyout.ShowAt(SettingsButton);
    }

    // 收起设置浮窗（供窗口隐藏时调用）。与用户手动关闭走同一条路径：
    // Flyout.Hide() → Closed → SaveAsync + Content=null + Detach。
    // 之所以需要它：Flyout 属于 MainPage，不会随窗口 SW_HIDE 而关闭，
    // 若用户开着设置页直接点 X 关窗口，设置页会连同整棵视觉树随 MainPage 常驻，
    // 且未点"完成"的改动会被丢弃。
    public void CloseSettingsFlyout()
    {
        if (!SettingsFlyout.IsOpen) return;
        SettingsFlyout.Hide();
    }

    private async void SettingsFlyout_Closed(object? sender, object e)
    {
        if (SettingsFlyout.Content is SettingsPage page)
        {
            // 若已通过“完成”按钮保存过（_saved），不再重复保存/刷新
            if (!page.IsSaved)
            {
                await page.SaveAsync();
            }
        }
        // 释放浮窗对最后一个 SettingsPage 的强引用，让其可被 GC 回收。
        // 否则 MainPage.SettingsFlyout（成员，长期存活）会一直持有最新 Page，造成内存残留。
        SettingsFlyout.Content = null;
    }

    // 切换到 Mini 模式（仅当配置允许时，按钮本身也会隐藏）
    private void SwitchToMiniMode()
    {
        if (!ConfigService.Config.AllowMiniMode)
            return;
        App.MainWindow.SwitchMode(AppMode.Mini);
    }

    // 依据 config 的 AllowMiniMode 控制 Mini 按钮可见性（设置页改动后刷新）。
    public void ApplyMiniModeVisibilityFromConfig()
    {
        if (MiniModeButton != null)
            MiniModeButton.Visibility = ConfigService.Config.AllowMiniMode ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>重新读取数据目录并重渲染：分类、表情、缩略图全部刷新</summary>
    private async Task RefreshDataAsync()
    {
        // 拖拽重排进行中刷新会令 WinUI 崩溃（重建 ItemsSource），写任务进行中重载会与写操作抢数据，
        // 有模态窗时也不应插入刷新，重载自身也不得重入。统一用 IsBusyBlockingInput 拦截。
        if (IsBusyBlockingInput() || ViewModel.Reloading)
        {
            if (_batchRunner.IsWriteActive)
                _ = DialogHelper.ShowWriteBusyAsync(this.XamlRoot);
            else if (ViewModel.DraggingMemes != null)
                Log("刷新被忽略：网格拖拽重排进行中，避免重建 ItemsSource 导致崩溃");
            else if (ViewModel.Reloading)
                Log("刷新被忽略：已有刷新在进行中");
            else
                Log("刷新被忽略：存在未处理的模态弹窗");
            return;
        }

        ViewModel.Reloading = true;
        try
        {
            Log("刷新：重新读取数据目录");
            // InitializeAsync 会重建 Watcher：先退订旧实例（否则旧监听器持有本页引用，
            // 且其事件链仍指向本页），刷新后订阅新实例，恢复"外部改文件自动反映"。
            UnsubscribeWatcher();
            await _engine.InitializeAsync();
            SubscribeWatcher();
            LoadCategories(restoreSelectionFromConfig: false); // 刷新时以内存当前分类为准，不被旧 config 覆盖
        }
        finally
        {
            ViewModel.Reloading = false;
        }
    }

    // 置顶开关：用户手动切换窗口置顶状态（仅会话内有效，不持久化到 config）
    private void TopMostToggle_Checked(object sender, RoutedEventArgs e)
    {
        App.MainWindow.SetTopMost(true);
    }

    private void TopMostToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        App.MainWindow.SetTopMost(false);
    }

    // ---------- 窗口交互挂起/恢复（由 MainWindow 在隐藏/显示/销毁时调用） ----------

    // 窗口即将隐藏/销毁时调用：停掉 WinUI 拖拽能力，防止拖拽会话进行中或
    // 隐藏期间这些回调触发 XAML 操作导致 native AV(0xc0000005)。
    public void SuspendInteractions()
    {
        // 立即停止预览浮窗（不淡出），避免隐藏/销毁期间其异步回调访问已卸载的可视化树
        HidePreviewPopup(immediate: true, "SuspendInteractions");

        // 隐藏态下点托盘“退出”会再次走到这里（Window_Closed → SuspendWindowInteractions），
        // 此时网格/分类面板已被 x:Load 卸载（x:Name 为 null）：控件不在树上、拖拽能力天然不存在，直接跳过。
        if (MemeGridView is null || CategoryList is null) return;

        // 停止 WinUI 内置拖拽/重排，让进行中的拖拽会话安全结束
        MemeGridView.CanDragItems = false;
        MemeGridView.CanReorderItems = false;
        MemeGridView.AllowDrop = false;
        CategoryList.CanDragItems = false;
        CategoryList.CanReorderItems = false;
        CategoryList.AllowDrop = false;
    }

    // 窗口重新显示时调用：恢复拖拽能力
    public void ResumeInteractions()
    {
        if (App.MainWindow.IsClosing) return;

        // 控件尚未重建（x:Load 卸载态）时跳过：
        // 下方会写 CategoryList/MemeGridView 的拖拽开关；重建完成后由 UiElement_Loaded 门控再次调用本方法。
        if (MemeGridView is null || CategoryList is null) return;

        Log($"[防护] ResumeInteractions: ViewModel.EditMode={ViewModel.EditMode}");

        // 恢复 WinUI 拖拽能力：拖出(CanDragItems)与拖拽重排(CanReorderItems)在
        // 普通模式和编辑模式都需要（普通模式也能在窗口内拖动排序并落库）。
        CategoryList.CanReorderItems = true;
        // 注意：MemeGridView.CanReorderItems 不在此处无条件开启——下方 SyncMemeDragState()
        // 会根据 IsAllMemesView 正确设置（全部表情视图下保持 False），避免覆盖重排限制。
        MemeGridView.AllowDrop = true;
        CategoryList.CanDragItems = true;
        CategoryList.AllowDrop = true;
        // 拖拽能力跟随当前视图：全部表情视图下网格禁止拖出（见 SyncMemeDragState）
        SyncMemeDragState();

        Log("[防护] 已恢复窗口交互");
    }

    private static void Log(string msg) => Logger.Log($"[MemeManager] {msg}");
}
