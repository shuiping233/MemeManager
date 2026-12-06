using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    // 当前已加载缩略图的 Image 控件集合（仅限视口+缓冲区的活跃容器），用于隐藏/卸载时精准断源。
    private readonly HashSet<Image> _activeThumbnailImages = new();
    private readonly ScrollIdleReclaimer _scrollIdleReclaimer = new(ScrollIdleReclaimOptions.FromAppConstants());

    private void DetachGridThumbnail(Image image)
    {
        if (ThumbnailImageHelper.DetachThumbnail(image, _activeThumbnailImages))
            _scrollIdleReclaimer.NotifyReleased();
    }

    private void DetachAllGridThumbnails()
    {
        _scrollIdleReclaimer.Reset();
        ThumbnailImageHelper.DetachAll(_activeThumbnailImages);
    }

    /// <summary>将键盘焦点设置到搜索输入框（供窗口从托盘呼出后调用）</summary>
    public void FocusSearchBox()
    {
        MemeSearchBox.Focus(FocusState.Programmatic);
    }

    // ---------- 表情渲染 ----------

    // 导入后把新图“增量插入”网格，替代整表重建（Rebuild 策略下重建会让所有图片重新解码）。
    // 仅适用于「普通分类视图 + 无搜索」：
    //  - 全部表情视图按“分类顺序 + 分类内优先级”复合排序，插入点无法用“插到开头”表达；
    //  - 搜索态下新图未必匹配当前关键词，硬插会破坏“视图 = 过滤结果”的不变式。
    // 这两种情况退回全量刷新（少见的组合，代价可接受）。
    private void InsertMemesView(IReadOnlyList<MemeModel> memes)
    {
        if (MemeGridAndSearchBoxNotReady()) return;

        if (IsAllMemesView || !string.IsNullOrWhiteSpace(MemeSearchBox.Text))
        {
            RefreshMemesView();
            return;
        }

        // memes 按导入先后返回，而引擎给的新 Priority 是逐张递增（取当前 max + 1），
        // 列表又按 Priority 降序 → 后导入的应更靠前。
        // 逐张插到同一位置（固定 index 0）即可得到“后导入在前”，与刷新后的顺序一致；
        // 若写成 index++ 会让同一批的顺序颠倒。
        foreach (var meme in memes)
            ViewModel.MemeList.Insert(0, new MemeViewModel(meme));

        ApplyMemeGridChanged();
    }

    private void RefreshMemesView()
    {
        if (MemeGridAndSearchBoxNotReady()) return;

        var keyword = MemeSearchBox.Text?.Trim();
        var memes = ViewModel.QueryMemes(
            IsAllMemesView ? null : ViewModel.CurrentCategory, keyword);

        ViewModel.MemeList.Clear();
        foreach (var m in memes)
            ViewModel.MemeList.Add(new MemeViewModel(m));

        ApplyMemeGridChanged();
    }

    private bool MemeGridAndSearchBoxNotReady()
    {
        // 隐藏期间网格已卸载（x:Name 为 null）：本方法下方读 SearchBox、结束后
        // 由选择链路触碰网格，这里短路跳过；重载后 SetMemeViewVisible(true) 会按最新 VM 集合重绑。
        if (MemeSearchBox is null || MemeGridView is null)
        {
            Log("[x:Load] 控件已卸载，跳过 RefreshMemesView");
            return true;
        }
        return false;
    }

    private void ApplyMemeGridChanged()
    {
        UpdateCategoryCounts();

        // 编辑模式下列表重建(如搜索/刷新)后，按当前配置重新显示/隐藏复选框并把原生选中态镜像回新 VM
        if (ViewModel.EditMode)
        {
            ApplySelectionBoxVisibility();
            SyncSelectionToViewModels();
        }

        UpdateEmptyHint();

        // 图片网格内容已刷新：同步"多集交换"用的排序快照（全量文件名 + 过滤视图顺序）。
        SnapshotMemeOrders();
    }

    // 空状态提示：图片列表为空时居中显示“当前分类没有图片”（搜索无结果时显示对应文案），
    // 避免用户误以为图片没加载出来。文本走 i18n。
    private void UpdateEmptyHint()
    {
        if (ViewModel.MemeList.Count > 0)
        {
            EmptyHint.Visibility = Visibility.Collapsed;
            return;
        }

        var keyword = MemeSearchBox.Text?.Trim();
        EmptyHint.Text = string.IsNullOrWhiteSpace(keyword) ? Localization.Get("Meme_EmptyHint") : string.Format(Localization.Get("Meme_SearchEmptyHint"), keyword);
        EmptyHint.Visibility = Visibility.Visible;
    }

    // 精准从当前视图移除若干项（不 Clear 重建，保持滚动条位置与选中状态）。
    // 用于“移动到其他分类”等“内容减少但顺序不变”的场景。
    private void RemoveFromCurrentView(IEnumerable<MemeModel> removed)
    {
        var names = new HashSet<string>(
            removed.Select(m => m.FileName), StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) return;

        if (names.Count > 50 || names.Count >= ViewModel.MemeList.Count)
        {
            ClearGridSelection();
            var remaining = ViewModel.MemeList.Where(vm => !names.Contains(vm.FileName)).ToList();
            ViewModel.MemeList.Clear();
            foreach (var vm in remaining)
                ViewModel.MemeList.Add(vm);
        }
        else
        {
            for (int i = ViewModel.MemeList.Count - 1; i >= 0; i--)
                if (names.Contains(ViewModel.MemeList[i].FileName))
                    ViewModel.MemeList.RemoveAt(i);
        }

        UpdateEmptyHint();
    }

    // 根据当前是否有选中项，启用/禁用批量操作按钮（无选中时灰掉且不可点）
    private void UpdateBatchButtons()
    {
        bool anySelected = MemeGridView.SelectedItems.Count > 0;
        if (BatchExportButton != null) BatchExportButton.IsEnabled = anySelected;
        if (BatchRenameButton != null) BatchRenameButton.IsEnabled = anySelected;
        if (BatchMoveButton != null) BatchMoveButton.IsEnabled = anySelected;
        if (DeleteButton != null) DeleteButton.IsEnabled = anySelected;
    }

    // ---------- 修改模式 ----------

    private void ToggleEditMode()
    {
        if (ViewModel.EditMode)
        {
            Log("退出多选模式");
            ExitEditMode();
        }
        else
        {
            EnterEditMode();
        }
    }

    // 统一进入编辑（多选）模式：所有入口（修改按钮 / Shift+点击 / 右键多选 / Ctrl+A）都走这里，
    // 不再散落设置 _editMode 与各 UI 状态，避免多处野 flag 设置错位。
    private void EnterEditMode()
    {
        if (ViewModel.EditMode) return;
        Log("进入多选模式");
        ViewModel.EditMode = true;
        EditButton.Content = Localization.Get("Meme_Done");
        // 背景/前景的蓝色由 XAML 写死常亮，这里不再处理颜色，仅切换文字与模式
        BatchBar.Visibility = Visibility.Visible;
        // 编辑模式不再单独开启重排：重排能力统一由 SyncMemeDragState 收口
        // （普通分类视图允许、全部表情视图禁止），避免进编辑模式时误开全部表情的重排。
        // 多选模式由配置决定：
        //  - false：资源管理器风格 ListViewSelectionMode.Multiple（系统自带复选框），隐藏自绘复选框
        //  - true ：ListViewSelectionMode.Extended + 自绘右上角复选框，支持 shift 连续/反选
        bool explorerStyle = ConfigService.Config.ExplorerStyleMultiSelect;
        MemeGridView.SelectionMode = explorerStyle ? ListViewSelectionMode.Extended : ListViewSelectionMode.Multiple;
        // 仅 Extended 模式显示我们自绘的复选框
        ApplySelectionBoxVisibility();
    }

    // 重新应用编辑模式下的列表选择模式与自绘复选框可见性（配置可能已变更）。
    private void ReapplyEditModeState()
    {
        bool explorerStyle = ConfigService.Config.ExplorerStyleMultiSelect;
        MemeGridView.SelectionMode = explorerStyle ? ListViewSelectionMode.Extended : ListViewSelectionMode.Multiple;
        ApplySelectionBoxVisibility();
    }

    // 进编辑模式并选中指定图片（Shift+点击 / 右键“多选”共用）
    private void EnterEditModeAndSelect(MemeViewModel vm)
    {
        EnterEditMode();
        ClearGridSelection();
        MemeGridView.SelectedItems.Add(vm);
    }

    // 进编辑模式并全选（Ctrl+A 在非编辑模式时触发）
    private void EnterEditModeAndSelectAll()
    {
        EnterEditMode();
        ToggleSelectAll();
    }

    // ---------- 点击表情（非修改模式 = 粘贴；多选模式 = 切换选中） ----------
    // 用 Tapped 而非 PointerPressed：拖拽(CanDrag)会取消 Tapped，避免“先单击粘贴一次、再拖出又粘贴一次”

    // 单击表情项：薄适配器，把 Tapped 事件转发给 VM 的 MemeTappedCommand（逻辑已迁入 VM）。
    private void MemeItem_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is MemeViewModel clicked)
            ViewModel.MemeTappedCommand.Execute(clicked);
    }

    // 容器(项)虚拟化生命周期：
    //  - InRecycleQueue / Phase 0：立即清空缩略图源（防止复用闪烁 + 滚出即释放），更新多选框并注册 Phase 1；
    //  - Phase 1：容器稳定在视口或缓冲区时再解码缩略图，快速滑过中间项不会触发解码。
    // 不设 args.Handled = true，保持 Phase 0 的 x:Bind（ImageStretch / IsSelected）正常更新。
    private void MemeGridView_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        var root = args.ItemContainer?.ContentTemplateRoot;
        var image = root != null ? ThumbnailImageHelper.FindThumbnailImage(root) : null;

        if (args.InRecycleQueue)
        {
            if (image != null)
                DetachGridThumbnail(image);
            return;
        }

        if (args.Phase == 0)
        {
            if (image != null)
                DetachGridThumbnail(image);

            if (args.ItemContainer != null)
            {
                var box = FindCheckBox(args.ItemContainer);
                if (box != null)
                    box.Visibility = (ViewModel.EditMode && ConfigService.Config.ExplorerStyleMultiSelect) ? Visibility.Visible : Visibility.Collapsed;
            }

            if (args.Item is MemeViewModel)
                args.RegisterUpdateCallback(MemeGridView_ContainerContentChangingPhase1);
        }
    }

    private void MemeGridView_ContainerContentChangingPhase1(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || App.MainWindow.IsClosing || !App.MainWindow.IsAppVisible)
            return;

        if (args.Item is not MemeViewModel vm)
            return;

        var root = args.ItemContainer?.ContentTemplateRoot;
        var image = root != null ? ThumbnailImageHelper.FindThumbnailImage(root) : null;
        if (image != null)
        {
            ThumbnailImageHelper.AttachThumbnail(image, vm.LocalPath, _activeThumbnailImages);
            _scrollIdleReclaimer.NotifyActivity();
        }
    }

    // GridView 原生选中变化 → 更新批量操作按钮可用状态，并镜像到 VM(驱动右上角复选框)
    private void MemeGridView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncSelectionToViewModels();
        UpdateBatchButtons();
        UpdateSelectAllButton();
    }

    // 把 GridView 原生选中态单向镜像到各 MemeViewModel.IsSelected，
    // 供 ItemTemplate 里的 CheckBox 显示勾选(纯指示，不反向写回)。
    // 先整体清一遍再按 SelectedItems 置位，覆盖“反选/全清”等场景。
    private void SyncSelectionToViewModels()
    {
        if (App.MainWindow.IsClosing) return;
        var selected = new HashSet<MemeViewModel>(
            MemeGridView.SelectedItems.Cast<MemeViewModel>());
        foreach (var vm in ViewModel.MemeList)
            vm.IsSelected = selected.Contains(vm);
    }

    // 搜索框输入防抖：避免每次按键都重建表情列表
    private void MemeSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ViewModel.SearchDebouncer?.Trigger();
    }

    public void HandleHostKeyDown(KeyRoutedEventArgs e) => Root_KeyDown(null, e);

    private async void Root_KeyDown(object? sender, KeyRoutedEventArgs e)
    {
        // Ctrl+V：仅在本窗口激活（焦点在主窗口）时，才把剪贴板里的图片导入到分类。
        // 这样截图等写剪贴板的行为不会误触发“粘贴到分类”；无焦点时的 Ctrl+V 仍走投回外部逻辑。
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
            VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
            VirtualKey.LeftShift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        // TODO 禁用Tab和Shift+Tab, 这不是一个好主意, 无障碍几乎挡完了
        // 但是这是简单的可以挡住大部分tab焦点影响ctrl+方向键的操作的方案
        // 而且一旦要考虑无障碍的话, 几乎得手动处理一堆tab事件, 非常不划算但是也没什么招
        // 要想ctrl+方向键操作分类和方向键操作分类而且不直接禁用tab的话
        // 需要大量的实验以及在xaml测进行控件级别的特殊定义, 太麻烦了后面再说吧
        // 目前先不好用着把
        //if (e.Key == VirtualKey.Tab)
        //{
        //    e.Handled = true;   // Tab / Shift+Tab 全吃掉
        //}

        if (ctrl && e.Key == VirtualKey.V)
        {
            if (!App.MainWindow.IsWindowActive)
            {
                // 窗口未激活：不消费 Ctrl+V，放行给外部窗口（沿用原有“投回外部”行为）
                return;
            }

            // 先查剪贴板内容类型再分流（类型判断已上移 ViewModel.GetClipboardContentKind）：
            // 1) 图片 → 无论焦点在哪都走“粘贴到分类”导入；
            // 2) 非图片/空剪贴板 + 焦点在搜索框 → 放行给 SearchBox 自身粘贴（不消费事件、不弹提示，
            //    用户在搜索框里按 Ctrl+V 是粘贴搜索词，不是图片导入）；
            // 3) 非图片 + 焦点不在搜索框 → 弹“非图片”提示；空剪贴板 + 焦点不在搜索框 → 静默返回（保持原行为）。
            var kind = ViewModel.GetClipboardContentKind();
            if (kind == ClipboardContentKind.Image)
            {
                e.Handled = true;
                await ViewModel.PasteFromClipboardAsync(null);
                return;
            }

            // 焦点在任一搜索框（分类 / 表情）时不消费：让搜索框自己粘贴文本，
            // 而不是把它当成"导入图片到分类"。
            var focusedElement = FocusManager.GetFocusedElement(this.XamlRoot);
            if (ReferenceEquals(focusedElement, MemeSearchBox) || ReferenceEquals(focusedElement, CategorySearchBox))
            {
                return;
            }

            e.Handled = true;
            if (kind == ClipboardContentKind.Empty)
                return; // 剪贴板为空：原行为即静默返回，不弹窗

            Log("[粘贴] 剪贴板非图片/图片路径类内容");
            await DialogHelper.ShowClipboardNotImageAsync(this.XamlRoot);
            return;
        }

        // Ctrl+↑ / Ctrl+↓ 快捷键切换上上一个分类/下一个分类
        if (ctrl && e.Key == VirtualKey.Up)
        {
            e.Handled = true;
            SwitchCategory(CategorySwitchAction.Previous);
            return;
        }
        else if (ctrl && e.Key == VirtualKey.Down)
        {
            e.Handled = true;
            SwitchCategory(CategorySwitchAction.Next);
            return;
        }

        // Ctrl+I 打开设置页面
        if (ctrl && e.Key == VirtualKey.I)
        {
            e.Handled = true;
            if (!SettingsFlyout.IsOpen) ShowSettingsFlyout();
            else CloseSettingsFlyout();
        }

        // Ctrl+T 启用/关闭窗口置顶
        if (ctrl && e.Key == VirtualKey.T)
        {
            e.Handled = true;
            if (App.MainWindow.IsTopMost)
            {
                App.MainWindow.SetTopMost(false);
                TopMostToggle.IsChecked = false;
            }
            else
            {
                App.MainWindow.SetTopMost(true);
                TopMostToggle.IsChecked = true;
            }
        }

        // Ctrl+Shift+F：聚焦分类搜索框
        if (ctrl && shift && e.Key == VirtualKey.F)
        {
            e.Handled = true;
            CategorySearchBox.Focus(FocusState.Keyboard);
            return;
        }

        // Ctrl+F：聚焦表情搜索框
        if (ctrl && e.Key == VirtualKey.F)
        {
            e.Handled = true;
            MemeSearchBox.Focus(FocusState.Keyboard);
            return;
        }

        // Ctrl+N：新建分类
        if (ctrl && e.Key == VirtualKey.N)
        {
            e.Handled = true;
            await ShowAddCategoryDialog();
            return;
        }

        // F5：刷新（任意模式都可用）
        if (e.Key == VirtualKey.F5)
        {
            e.Handled = true;
            _ = RefreshDataAsync();
            return;
        }

        // Ctrl+A：编辑模式下全选/取消全选；非编辑模式下自动进编辑模式并全选
        if (ctrl && e.Key == VirtualKey.A)
        {
            if (!ViewModel.EditMode) EnterEditModeAndSelectAll();
            else ToggleSelectAll();
            e.Handled = true;
            return;
        }

        // Ctrl+E：切换编辑（多选）模式，与“修改”按钮语义一致
        if (ctrl && e.Key == VirtualKey.E)
        {
            ToggleEditMode();
            e.Handled = true;
            return;
        }

        // F2：编辑模式下批量重命名已选中的表情（无选中则不响应）；
        // 非编辑模式下重命名当前选中的分类。
        if (e.Key == VirtualKey.F2)
        {
            if (ViewModel.EditMode)
            {
                if (SelectedMemeViewModels().Count > 0)
                {
                    e.Handled = true;
                    await BatchRenameCoreAsync();
                }
                return;
            }

            if (CategoryList.SelectedItem is CategoryViewModel selCat)
            {
                e.Handled = true;
                await ViewModel.RenameCategoryCommand.ExecuteAsync(selCat);
            }
            return;
        }

        // Delete：编辑模式下删除已选中的表情（复用删除按钮的确认弹窗与流程）；
        // 若编辑模式但未选中任何图片则不响应。非编辑模式下仍按原逻辑删除选中的分类。
        if (e.Key == VirtualKey.Delete)
        {
            if (ViewModel.EditMode)
            {
                if (SelectedMemeViewModels().Count > 0)
                {
                    e.Handled = true;
                    await DeleteSelectedMemesAsync();
                }
                // 编辑模式但无选中：不响应（也不删除分类）
                return;
            }

            if (CategoryList.SelectedItem is CategoryViewModel selCat)
            {
                e.Handled = true;
                await ViewModel.DeleteCategoryCommand.ExecuteAsync(selCat);
            }
            return;
        }

        // 以下部分为编辑模式中响应的快捷键功能
        if (!ViewModel.EditMode) return;

        // esc 或 enter 退出编辑模式
        if (e.Key == VirtualKey.Escape || e.Key == VirtualKey.Enter)
        {
            ExitEditMode();
            e.Handled = true;
        }
    }

    private void ToggleSelectAll()
    {
        if (!ViewModel.EditMode) return;
        bool allSelected = MemeGridView.SelectedItems.Count == ViewModel.MemeList.Count && ViewModel.MemeList.Count > 0;
        if (allSelected)
            ClearGridSelection();
        else
            // 用 GridView 内置批量选中，避免逐项 Add 触发 O(n²) 判断 + 重复 UI 刷新导致卡顿
            MemeGridView.SelectAll();
        UpdateSelectAllButton();
    }

    // 按当前实际选中态更新“全选/取消全选”按钮文案，避免在 ToggleSelectAll 里用操作前的状态导致文字反置，
    // 也覆盖 Ctrl+A 原生、鼠标框选等其它改变选中的路径。
    private void UpdateSelectAllButton()
    {
        if (SelectAllButton == null) return;
        bool allSelected = ViewModel.EditMode && MemeGridView.SelectedItems.Count == ViewModel.MemeList.Count && ViewModel.MemeList.Count > 0;
        SelectAllButton.Content = allSelected ? Localization.Get("Meme_CancelSelectAll") : Localization.Get("Meme_SelectAll");
    }

    internal void ExitEditMode()
    {
        // 幂等：非编辑模式下直接返回，供 MainWindow.SwitchMode 等新调用方安全调用。
        if (!ViewModel.EditMode) return;
        ViewModel.EditMode = false;
        EditButton.Content = Localization.Get("Meme_Edit");
        BatchBar.Visibility = Visibility.Collapsed;
        // 退出编辑模式：仅关闭原生多选；拖拽重排保持开启（普通模式也允许排序）
        ClearGridSelection();
        if (MemeGridView is not null)
            MemeGridView.SelectionMode = ListViewSelectionMode.None;
        ViewModel.LastShiftAnchor = -1;
        SelectAllButton.Content = Localization.Get("Meme_SelectAll");
        ApplySelectionBoxVisibility();
        foreach (var vm in ViewModel.MemeList) vm.IsSelected = false;
    }

    // WinUI 的 SelectedItems.Clear() 在 SelectionMode=None（x:Load 重建后尚未恢复编辑模式）
    // 或列表已空、选中项已不在数据源里时会抛 COMException(0x8000FFFF/E_UNEXPECTED)。
    // 选中态属于可重建的 UI 状态，统一在这里兜住，不能让异常冒到未处理异常处理器。
    private void ClearGridSelection()
    {
        if (MemeGridView is null || MemeGridView.SelectedItems.Count == 0) return;
        try
        {
            MemeGridView.SelectedItems.Clear();
        }
        catch (Exception ex)
        {
            Log($"[选择] 清空网格选中失败: {ex.Message}");
        }
    }

    // 编辑模式进出时，统一切换所有 item 容器内复选框的可见性。
    // 复选框本身 IsHitTestVisible=False，仅作选中指示，不拦截 Tapped/拖拽。
    // 由于 GridView 虚拟化，容器可能尚未实现，故在下一帧(Dispatcher)再遍历，
    // 并通过可视化树查找 CheckBox（DataTemplate 内 x:Name 不会提升为页面字段）。
    // 统一入口：仅当处于编辑模式且开启"资源管理器风格多选"时才显示自绘右上角复选框。
    // 所有切换入口（进/退编辑、列表刷新、设置变更）都经此，避免状态不一致导致的
    // 复选框消失/残留（#23）。
    private void ApplySelectionBoxVisibility()
    {
        bool show = ViewModel.EditMode && ConfigService.Config.ExplorerStyleMultiSelect;
        SetSelectionBoxVisible(show);
    }

    private void SetSelectionBoxVisible(bool visible)
    {
        if (App.MainWindow.IsClosing) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (App.MainWindow.IsClosing) return;
            // 回调延迟到下一帧，期间可能已隐藏窗口导致网格被 x:Load 卸载。
            if (MemeGridView is null) return;
            foreach (var item in MemeGridView.Items)
            {
                if (MemeGridView.ContainerFromItem(item) is GridViewItem container)
                {
                    var box = FindCheckBox(container);
                    if (box != null)
                        box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                }
            }
        });
    }

    // 在容器可视化树中查找复选框（模板根 Grid 内的 SelectionCheckBox）
    private static CheckBox? FindCheckBox(DependencyObject parent)
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is CheckBox cb && cb.Name == "SelectionCheckBox")
                return cb;
            var found = FindCheckBox(child);
            if (found != null) return found;
        }
        return null;
    }

    // 当前 GridView 原生选中的项
    private List<MemeViewModel> SelectedMemeViewModels()
        => MemeGridView.SelectedItems.Cast<MemeViewModel>().ToList();
}
