using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    private readonly AsyncDebouncer<string> SaveLastCategoryDebouncer;

    // 分类栏宽度拖动后的防抖保存（GridSplitter 无完成回调，由列宽变化触发）。
    private readonly AsyncDebouncer _categoryWidthSaveDebouncer;

    // 当前拖拽悬停高亮的分类项容器（无则 null）
    private Grid? _hoveredCategoryItem;

    // 驱动当前高亮层的 Storyboard（悬停动画），清除时 Stop 以复位
    private Storyboard? _categoryHighlightStoryboard;

    // 悬停/放下的动画定义在分类项模板内（见 MainPage.xaml 的 CategoryList ItemTemplate）：
    // ThemeAnimation 只认 TargetName，而 TargetName 要靠模板自身的 namescope 解析到该 item 的
    // 高亮层，Storyboard 因此不能建在模板外。
    private const string DropHighlightInStoryboardKey = "DropHighlightInStoryboard";
    private const string DropHighlightConfirmStoryboardKey = "DropHighlightConfirmStoryboard";

    // 动态限制分类栏上限：不能超过窗口内容宽 - 内容区最小保留宽（防止拖出窗口/挤没内容区）。
    private void UpdateCategoryMaxWidth()
    {
        // 构造期 ActualWidth 仍为 0（未布局），此时不设，避免误把上限压到 120。
        if (ActualWidth <= 0) return;
        var min = CategoryColumn.MinWidth;
        var max = Math.Max(min, ActualWidth - AppConstants.CategoryContentMinWidth);
        CategoryColumn.MaxWidth = max;
    }

    // 拖动结束后防抖保存分类栏宽度（GridSplitter 无完成回调，由列宽变化回调触发）。
    private async Task SaveCategoryWidthAsync()
    {
        await _engine.UpdateConfigAsync(c => c.CategoryWidth = CategoryColumn.Width.Value);
    }

    private void ResetCategoryColumnWidth()
    {
        CategoryColumn.Width = new GridLength(AppConstants.DefaultCategoryWidth);
    }

    // 分类搜索框文本变化：交给防抖后只刷新分类栏。
    private void CategorySearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.CategorySearchDebouncer?.Trigger(CategorySearchBox.Text);
    }

    // 应用分类搜索关键词：重算分类栏视图 → 刷新可见分类计数 → 更新空状态 → 恢复选中视觉 → 刷新排序快照。
    private void ApplyCategorySearch(string keyword)
    {
        ViewModel.ApplyCategoryFilter(keyword);
        // 视图成员可能随关键词增删：新出现的分类其 Count 还是缓存实例的旧值，这里按当前数据统一重算。
        UpdateCategoryCounts();
        UpdateCategoryEmptyHint();
        RestoreCategorySelectionVisual();
        SnapshotCategoryOrders();
    }

    // 分类栏空状态提示：
    //  - 有关键词且无匹配 → 「没有匹配"xxx"的分类」
    //  - 无关键词且一个分类都没有 → 「当前没有分类」
    //  - 其余 → 隐藏
    // 文案走 Localization（"没有匹配"需运行时拼词，故不用 XAML 的 Uid 静态赋值）。
    private void UpdateCategoryEmptyHint()
    {
        // 分类栏视图（CategoryList）= 全量名单 ∩ 关键词：为空时按"有关键词 / 无关键词"给不同文案。
        string? text = null;
        if (ViewModel.CategoryList.Count == 0)
        {
            text = ViewModel.CategoryFilterKeyword.Length > 0 ? string.Format(Localization.Get("Category_NoMatch"), ViewModel.CategoryFilterKeyword) : Localization.Get("Category_Empty");
        }

        if (text is null)
        {
            CategoryEmptyHint.Visibility = Visibility.Collapsed;
            return;
        }
        CategoryEmptyHint.Text = text;
        CategoryEmptyHint.Visibility = Visibility.Visible;
    }

    // 关键词变化会重算分类栏视图，选中容器随之销毁：当前分类仍在视图里时重新断言选中；
    // 不在视图里则什么都不做（按需求"正常不显示"，也不自动跳到别的分类）。
    private void RestoreCategorySelectionVisual()
    {
        if (ViewModel.CurrentCategoryKind == CategoryKind.All) return; // 全部表情视图：选中在 AllMemesList
        var sel = ViewModel.CategoryList
            .FirstOrDefault(c => c.Name.Equals(ViewModel.CurrentCategory, StringComparison.OrdinalIgnoreCase));
        if (sel is null || ReferenceEquals(CategoryList.SelectedItem, sel)) return;

        CategoryList.SelectedItem = null;
        SelectCategoryItem(sel);
    }

    // 分类栏 UI 收尾（分类数据增/删/改名后调用）：空状态提示 + 选中视觉 + 拖拽排序快照。
    private void RefreshCategoryPaneUi()
    {
        if (CategorySearchBox is null || CategoryPanel is null)
        {
            Log("[x:Load] 控件已卸载，跳过 RefreshCategory");
            return;
        }
        UpdateCategoryEmptyHint();
        RestoreCategorySelectionVisual();
        SnapshotCategoryOrders();
    }

    // 高亮层是分类项模板里唯一的 Border（x:Name="DropHighlight"）
    private static Border? DropHighlightLayerOf(Grid item) =>
        item.Children.OfType<Border>().FirstOrDefault();

    private static Storyboard? StoryboardOf(Grid item, string key) =>
        item.Resources.ContainsKey(key) ? item.Resources[key] as Storyboard : null;

    // 悬停高亮：DragOverThemeAnimation 让高亮层滑入淡入。
    // 显隐走 Visibility、不依赖动画是否生效，动画只是叠加在显隐之上的效果。
    private void StartCategoryItemHighlight(Grid item)
    {
        if (DropHighlightLayerOf(item) is not { } layer) return;

        _categoryHighlightStoryboard?.Stop();
        _categoryHighlightStoryboard = null;
        layer.Visibility = Visibility.Visible;

        if (StoryboardOf(item, DropHighlightInStoryboardKey) is not { } storyboard) return;

        storyboard.Begin();
        _categoryHighlightStoryboard = storyboard;
    }

    private void ClearCategoryItemHighlight()
    {
        _categoryHighlightStoryboard?.Stop();
        _categoryHighlightStoryboard = null;

        if (_hoveredCategoryItem is { } item && DropHighlightLayerOf(item) is { } layer)
            layer.Visibility = Visibility.Collapsed;

        _hoveredCategoryItem = null;
    }

    // 放下确认：DropTargetItemThemeAnimation 让高亮层再强调一次，播完收起高亮。
    // 这里先摘掉 _hoveredCategoryItem，否则紧随其后的 DragItemsCompleted → Clear 会把动画截断。
    private void PlayCategoryDropConfirmAnimation(Grid item)
    {
        _categoryHighlightStoryboard?.Stop();
        _categoryHighlightStoryboard = null;
        _hoveredCategoryItem = null;

        if (DropHighlightLayerOf(item) is not { } layer) return;
        layer.Visibility = Visibility.Visible;

        if (StoryboardOf(item, DropHighlightConfirmStoryboardKey) is not { } storyboard) return;

        void OnCompleted(object? sender, object e)
        {
            storyboard.Completed -= OnCompleted;
            storyboard.Stop();
            layer.Visibility = Visibility.Collapsed;
        }

        storyboard.Completed += OnCompleted;
        storyboard.Begin();
    }

    // 分类栏选中赋值的统一入口：仅当目标项在当前视图（CategoryList）里才设置，
    // 避免把不在 Items 中的对象设为 SelectedItem；搜索态下选中的分类可能被过滤掉，
    // 此时由 RestoreCategorySelectionVisual 在关键词变化后兜底恢复。
    private void SelectCategoryItem(CategoryViewModel target, ScrollIntoViewAlignment alignment = ScrollIntoViewAlignment.Leading)
    {
        if (!ViewModel.CategoryList.Contains(target)) return;
        CategoryList.SelectedItem = target;
        // 显示更新分类列表滚动条以跟随 SelectedItem 的item, 因为控件默认不随 SelectedItem 变化而更新滚动条
        CategoryList.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (CategoryList.SelectedItem is null) return;
            CategoryList.UpdateLayout();
            CategoryList.ScrollIntoView(CategoryList.SelectedItem, alignment);
        });
    }

    // restoreSelectionFromConfig=true：初次加载/启动，按 config 的 LastCategory 恢复选中（防抖可能未落盘，但启动时不依赖内存）。
    // restoreSelectionFromConfig=false：刷新/重载（如 F5、设置保存），此时内存中的当前分类才是真值，
    // 不能用尚未 flush 的旧 config 覆盖（否则会把刚切走的分类又切回去，见 https://github.com/shuiping233/MemeManager/issues/16 相关回归）。
    private void LoadCategories(bool restoreSelectionFromConfig = true)
    {
        // 隐藏期间分类面板已被 x:Load 卸载（x:Name 为 null），
        // 本方法下方会写 SelectedItem，这里短路跳过；重载后 SetMemeViewVisible(true) 会重绑并恢复选中。
        if (CategoryList is null || AllMemesList is null)
        {
            Log("[x:Load] 分类面板已卸载，跳过 LoadCategories");
            return;
        }

        // 若没有任何分类文件夹，默认创建一个 "Default"
        var allCategories = _engine.GetCategories();
        if (allCategories.Count == 0)
        {
            _engine.EnsureDefaultCategory();
            allCategories = _engine.GetCategories();
        }

        // 引擎是分类全量的权威（含没有任何图片的空分类，顺序即 _categoryOrder）：整体灌入 VM 名单，
        // 由 VM 按当前关键词重算分类栏视图（差分同步，保 VM 实例与容器）。
        ViewModel.SetAllCategoryNames(allCategories);

        if (restoreSelectionFromConfig)
        {
            // 默认选中上次或第一项。
            // 注意：分类栏视图（CategoryList）可能因关键词过滤而重建成员，选中视觉（蓝条/高亮）
            // 随之丢失，因此必须重新赋值 SelectedItem 才能恢复高亮；仅当 target 与当前选中同名时
            // 跳过，避免无谓触发 SelectionChanged。
            var (lastKind, lastName) = ConfigService.Config.LastCategory.Resolve();
            if (lastKind != CategoryKind.Normal)
            {
                // 上次停留在虚拟分类（如"全部表情"）：选中对应固定项并刷新为聚合视图
                if (lastKind == CategoryKind.All)
                {
                    AllMemesList.SelectedItem = ViewModel.AllMemesVm;
                    ViewModel.CurrentCategory = CategoryKind.All.VirtualName();
                    ViewModel.CurrentCategoryKind = CategoryKind.All;
                }
                // 将来新增虚拟分类（如 Recent）在此加分支
            }
            else
            {
                var target = ViewModel.CategoryList.FirstOrDefault(c => c.Name == lastName) ?? ViewModel.CategoryList.FirstOrDefault();
                if (target != null && !target.Name.Equals(ViewModel.CurrentCategory, StringComparison.OrdinalIgnoreCase))
                {
                    SelectCategoryItem(target);
                    ViewModel.CurrentCategory = target.Name;
                    ViewModel.CurrentCategoryKind = CategoryKind.Normal;
                }
                else if (target != null)
                {
                    // 重建模式下分类名没变但容器已重建：重新设回同一项以恢复选中视觉。
                    SelectCategoryItem(target);
                }
            }
        }
        else
        {
            // 刷新场景：以内存中的当前分类为准，重新断言选中（容器可能被重建，需重设以恢复高亮）。
            if (ViewModel.CurrentCategoryKind == CategoryKind.All)
            {
                AllMemesList.SelectedItem = ViewModel.AllMemesVm;
            }
            else
            {
                var target = ViewModel.CategoryList.FirstOrDefault(c => c.Name == ViewModel.CurrentCategory);
                if (target != null)
                    SelectCategoryItem(target);
            }
        }

        // 分类数据可能已变化（新建/删除/重命名/F5 刷新）：按当前关键词重算分类栏视图、空状态与排序快照。
        ApplyCategorySearch(ViewModel.CategoryFilterKeyword);

        RefreshMemesView();
        SyncMemeDragState();

        // 若当前处于编辑模式（如设置里切换了多选风格后重载），需重新应用 SelectionMode 与复选框，
        // 否则 SelectionMode 停留在旧值、复选框可能消失或重复（#23）。
        if (ViewModel.EditMode)
            ReapplyEditModeState();
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryList.SelectedItem is not CategoryViewModel cat)
        {
            return;
        }
        // 清除"全部表情"的选中态
        AllMemesList.SelectedItem = null;
        // 分类未变（如重复选中同一项）则跳过整段重建，避免无谓分配
        if (cat.Name.Equals(ViewModel.CurrentCategory, StringComparison.OrdinalIgnoreCase))
            return;
        ViewModel.CurrentCategory = cat.Name;
        ViewModel.CurrentCategoryKind = CategoryKind.Normal;
        SaveLastCategoryDebouncer.Trigger(cat.Name);
        RefreshMemesView();
        SyncMemeDragState();
    }

    public async Task FlushLastCategory(string? pending = null)
    {
        if (pending is null)
        {
            await ConfigService.SaveConfigAsync();
            return;
        }
        await _engine.UpdateConfigAsync(c => c.LastCategory = pending);
    }

    public async Task FlushLastCategoryWhenExit()
    {
        await FlushLastCategory(ViewModel.CurrentCategory);
    }

    private void AllMemesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AllMemesList.SelectedItem != null)
        {
            CategoryList.SelectedItem = null;
            // 切到"全部表情"：标记为 All 视图，RefreshMemes 内部会拉取全部表情。
            // 分类未变（如重复选中同一项）则跳过整段重建，避免无谓分配。
            if (!IsAllMemesView)
            {
                ViewModel.CurrentCategory = CategoryKind.All.VirtualName();
                ViewModel.CurrentCategoryKind = CategoryKind.All;
                SaveLastCategoryDebouncer.Trigger(ViewModel.CurrentCategory);
                RefreshMemesView();
                SyncMemeDragState();
            }
        }
    }

    // 新增分类对话框：成功后在列表末尾追加并选中
    private async Task ShowAddCategoryDialog()
    {
        var name = await DialogHelper.PromptNewCategoryAsync(this.XamlRoot);
        if (string.IsNullOrWhiteSpace(name)) return;
        // 已存在校验走全量分类名（含搜索态下未显示的分类），避免同名分类漏判。
        if (ViewModel.AllCategoryNames.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            await DialogHelper.ShowCategoryExistsAsync(this.XamlRoot, name);
            return;
        }
        // 非法分类名（"."/".."、路径分隔符、设备名等）弹窗提示，不静默建兜底分类
        if (!FileNameValidator.IsValidCategoryName(name))
        {
            await DialogHelper.ShowInvalidCategoryNameAsync(this.XamlRoot, name);
            return;
        }
        bool added = await _categories.AddCategoryAsync(name);
        if (added)
        {
            // 经 VM 插入：追加进全量名单并按当前关键词重算视图（分类栏即时可见）。
            var created = ViewModel.InsertCategory(name);
            RefreshCategoryPaneUi();
            // 选中新分类；搜索态下它可能不匹配当前关键词（不在视图里）→ 不选中。
            if (ViewModel.CategoryList.Contains(created))
            {
                SelectCategoryItem(created, ScrollIntoViewAlignment.Default);
            }
        }
    }

    private void UpdateCategoryCounts()
    {
        // 计数计算委托 CategoryService（基于内存缓存），此处仅把结果写回 VM 对象。
        // 注意：操作后分类可能变为 0 张，此时 counts 不再包含该分类名（ComputeCounts 只统计有图的分类），
        // 必须用 TryGetValue 取“有则值、无则 0”，否则 0 张的分类计数会残留旧值不刷新（#计数清零 bug）。
        var (counts, total) = _categories.ComputeCounts();
        foreach (var c in ViewModel.CategoryList)
            c.Count = counts.TryGetValue(c.Name, out int n) ? n : 0;
        // 更新"全部表情"总数
        ViewModel.AllMemesVm.Count = total;
    }

    // 切到上一个/下一个分类，并把焦点落到图片网格第一张。
    private void SwitchCategory(CategorySwitchAction action)
    {
        int count = CategoryList.Items.Count;
        if (count == 0) return;
        int index = CategoryList.SelectedIndex;
        int target = action == CategorySwitchAction.Next ? Math.Min(count - 1, index + 1) : Math.Max(0, index - 1);
        if (target == index) return;
        CategoryList.SelectedIndex = target;

        // 必须显式更新分类列表滚动条, 控件不会自动跟随 SelectedIndex 更新滚动条
        CategoryList.DispatcherQueue.TryEnqueue(() =>
        {
            CategoryList.ScrollIntoView(CategoryList.SelectedItem);
        });

        // FocusFirstMeme(); // TODO 后续需要支持↑↓←→切图片容器中图片时才实现
    }
}

internal enum CategorySwitchAction
{
    Previous,
    Next,
}
