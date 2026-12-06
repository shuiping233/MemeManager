using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    // ---------- 拖拽重排：过滤视图的"多集交换"接入 ----------

    // 拖拽前的配对快照（多集交换的基准，与"优先级越大越靠前"的展示顺序一致，取的就是当前显示顺序）：
    //  - 分类：全量名单顺序 + 当前视图顺序 + 视图 VM 列表（回滚容器顺序用）
    //  - 图片：当前分类全量文件名(引擎 Priority 降序) + 过滤视图顺序(含 VM 引用，供回滚容器顺序)
    // 刷新时机：搜索结果变化 / 切分类（仅普通分类）/ 拖拽开始。
    // 分类侧存"名字"而非 VM 列表：全量里被搜索过滤掉的分类不在 CategoryList 中，拿不到对应 VM。
    private List<string>? _categoryFullOrderSnapshot;
    private List<string>? _categoryFilterOrderSnapshot;
    private List<CategoryViewModel> _categoryFilterVmSnapshot = new();
    private List<string>? _memeFullOrderSnapshot;
    private List<string>? _memeFilterOrderSnapshot;
    private List<MemeViewModel> _memeFilterVmSnapshot = new();

    // 依据当前视图同步网格拖拽能力：
    // “全部表情”视图下项来自不同分类，禁止拖起（视觉上即不可拖，也从根上阻断跨分类重排/移动）；
    // 普通分类视图下允许拖出/拖入。编辑模式与此无关（普通模式本就允许拖出）。
    private void SyncMemeDragState()
    {
        // “全部表情”视图下项来自不同分类：
        //  - 允许拖出到外部进程（QQ/资源管理器），故 CanDragItems 开启、语义为 Copy；
        //  - 禁止任何内部拖拽（重排/移动到分类栏/拖回网格），故 CanReorderItems 关闭，
        //    且内部落点的 DragOver 已对全部表情返回 None 显示禁止光标。
        // 普通分类视图下两者皆开（可拖出、可内部重排）。
        MemeGridView.CanDragItems = true; // 始终允许拖出到外部
        MemeGridView.CanReorderItems = !IsAllMemesView; // 仅全部表情下禁止内部重排
    }

    // 拖拽图片到分类列表：仅接受内部移动，并高亮可放置
    private void CategoryList_DragOver(object sender, DragEventArgs e)
    {
        if (ViewModel.DraggingMemes != null && ViewModel.DraggingMemes.Count > 0)
        {
            // “全部表情”视图下项来自不同分类，禁止拖到分类栏移动归属：显示禁止光标。
            if (IsAllMemesView)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                e.DragUIOverride.Caption = Localization.Get("AllMemes_DropNotAllowed");
                e.DragUIOverride.IsCaptionVisible = true;
                e.DragUIOverride.IsGlyphVisible = true;
                return;
            }

            // 拖入表情图片：CanReorderItems 已在 MemeGridView_DragItemsStarting 提前关闭
            // （会话早期关闭才能避免插入占位撑开），此处无需再关；
            // 不关闭 CanDragItems，以保证分类项仍能作为 drop 目标接收图片（移动到该分类）。
            // 与 DragItemsStarting 的 RequestedOperation=Move 保持一致，否则 WinUI 认为不兼容显示禁止符号
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = Localization.Get("Meme_MoveToThisCategory");
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;
        }
        else
        {
            // 分类自身重排序：开启 CanReorderItems，允许占位撑开动画
            CategoryList.CanReorderItems = true;
            e.AcceptedOperation = DataPackageOperation.Move;
        }
    }

    private void SnapshotCategoryOrders()
    {
        _categoryFullOrderSnapshot = ViewModel.AllCategoryNames.ToList();
        _categoryFilterOrderSnapshot = ViewModel.CategoryList.Select(c => c.Name).ToList();
        _categoryFilterVmSnapshot = ViewModel.CategoryList.ToList();
    }

    // 图片侧全量顺序取自引擎（当前分类、无关键词 → 与网格展示同源）。
    // "全部表情"视图不允许重排（跨分类无单一顺序），无需快照。
    private void SnapshotMemeOrders()
    {
        if (IsAllMemesView)
        {
            _memeFullOrderSnapshot = null;
            _memeFilterOrderSnapshot = null;
            _memeFilterVmSnapshot = new List<MemeViewModel>();
            return;
        }

        _memeFullOrderSnapshot = _engine.GetMemes(ViewModel.CurrentCategory, null)
            .Select(m => m.FileName).ToList();
        _memeFilterOrderSnapshot = ViewModel.MemeList.Select(m => m.FileName).ToList();
        _memeFilterVmSnapshot = ViewModel.MemeList.ToList();
    }

    // 分类栏拖拽开始：配对快照（全量名单顺序 + 当前视图顺序 + 视图 VM）。
    private void CategoryList_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        SnapshotCategoryOrders();
    }

    // 分类列表内部拖拽重排完成：WinUI 已把"可见项（过滤视图）"排好，
    // 这里用"多集交换"把可见项的新顺序合并回完整分类顺序，再写回 .metadata.json —— 未显示的分类保持原位。
    private async void CategoryList_DragItemsCompleted(object sender, DragItemsCompletedEventArgs e)
    {
        // 重排结束，恢复 CanReorderItems（image 拖入时曾被临时关闭）
        CategoryList.CanReorderItems = true;
        if (e.DropResult != DataPackageOperation.Move &&
            e.DropResult != DataPackageOperation.Copy)
            return;

        if (_categoryFullOrderSnapshot is null || _categoryFilterOrderSnapshot is null)
        {
            Log("分类重排放弃：缺少拖拽前快照");
            return;
        }

        // ListView 重排的就是 CategoryList（分类栏唯一的 ItemsSource），拖后顺序直接读它。
        var reordered = ViewModel.CategoryList.Select(c => c.Name).ToList();

        List<string> newFullOrder;
        try
        {
            // 三份都是"名字"：拖前全量名单 + 拖前视图顺序 + 拖后视图顺序（大小写不敏感，与分类名比较语义一致）。
            newFullOrder = Utils.MergeSubsetOrder(
                _categoryFullOrderSnapshot, _categoryFilterOrderSnapshot, reordered,
                StringComparer.OrdinalIgnoreCase);
        }
        catch (Utils.SubsetMismatchException ex)
        {
            // 合并基准失效（拖拽期间分类数据或搜索词变化）：回滚容器顺序、不写盘、提示用户重试。
            Log($"[拖拽] 分类重排放弃（{ex.Message}），已回滚分类栏顺序");
            Utils.RestoreOrder(ViewModel.CategoryList, _categoryFilterVmSnapshot);
            await DialogHelper.ShowSortFailedAsync(XamlRoot, ex.Message);
            return;
        }

        // 重排会写回分类 metadata：已有写任务在跑时放弃，并回滚容器顺序（否则 UI 与数据不一致）。
        if (!TryGuardWrite())
        {
            Log("[拖拽] 写任务进行中，放弃本次分类重排并回滚分类栏顺序");
            Utils.RestoreOrder(ViewModel.CategoryList, _categoryFilterVmSnapshot);
            return;
        }

        // 内存中的全量名单同步为合并结果（后续过滤/合并以此为基准），视图随之对齐；再写盘。
        ViewModel.SetCategoryNameOrder(newFullOrder);
        await _engine.ReorderCategoriesAsync(newFullOrder);
        Log($"分类重排写回 {newFullOrder.Count} 个分类顺序");
    }

    private async void CategoryListItem_Drop(object sender, DragEventArgs e)
    {
        if (IsAllMemesView)
        {
            e.AcceptedOperation = DataPackageOperation.None;
            ClearCategoryItemHighlight();
            return;
        }

        // 优先用 DragItemsStarting 记录的 _draggingMemes；
        // 若它已被 DragItemsCompleted 提前清空（跨控件拖拽事件顺序不确定），
        // 则从 e.DataView 的 StorageItems 还原被拖项，避免依赖共享字段。
        List<MemeModel> memes;
        if (ViewModel.DraggingMemes != null && ViewModel.DraggingMemes.Count > 0)
        {
            memes = ViewModel.DraggingMemes;
            ViewModel.DraggingMemes = null;
        }
        else
        {
            memes = await MemesFromDataViewAsync(e.DataView);
            if (memes.Count == 0)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                return;
            }
        }

        // 目标分类 = 被拖放到的那个分类项（sender 即该项模板根 Grid，DataContext 为分类）
        var targetCat = (sender as FrameworkElement)?.DataContext as CategoryViewModel;
        Log($"[分类Drop] 触发, 目标分类={targetCat?.Name ?? "(无)"}, 项数={memes.Count}");
        if (targetCat == null) return;

        int moved = memes.Count(m => !m.Category.Equals(targetCat.Name, StringComparison.OrdinalIgnoreCase));
        if (moved > 0)
        {
            // 写锁守卫 + 冲突守卫 + 后台移动均委托 MemeOperationService
            await _memeOps.MoveMemesAsync(memes, targetCat.Name);
        }
        e.AcceptedOperation = DataPackageOperation.Move;

        // 由放下确认动画负责收起高亮（内部先摘 _hoveredCategoryItem，避免被 DragItemsCompleted 截断）
        if (sender is Grid droppedItem) PlayCategoryDropConfirmAnimation(droppedItem);
        else ClearCategoryItemHighlight();
    }

    // 从 DataView 的 StorageItems（拖拽时写入的文件路径）还原被拖的 MemeModel 列表
    private async Task<List<MemeModel>> MemesFromDataViewAsync(DataPackageView view)
    {
        var result = new List<MemeModel>();
        if (view == null || !view.Contains(StandardDataFormats.StorageItems)) return result;
        try
        {
            var items = await view.GetStorageItemsAsync();
            var all = _engine.GetAllMemes();
            foreach (var item in items)
            {
                var name = Path.GetFileName(item.Path);
                var m = all.FirstOrDefault(x => x.FileName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (m != null) result.Add(m);
            }
        }
        catch (Exception ex)
        {
            Log("MemesFromDataViewAsync 失败: " + ex.Message);
        }
        return result;
    }

    private void CategoryListItem_DragOver(object sender, DragEventArgs e)
    {
        if (ViewModel.DraggingMemes != null && ViewModel.DraggingMemes.Count > 0)
        {
            // 与 DragItemsStarting 的 RequestedOperation=Move 保持一致
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = Localization.Get("Meme_MoveToThisCategory");
            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsGlyphVisible = true;

            // 高亮悬停的分类 item
            if (sender is Grid grid && !ReferenceEquals(_hoveredCategoryItem, grid))
            {
                ClearCategoryItemHighlight();
                _hoveredCategoryItem = grid;
                StartCategoryItemHighlight(grid);
            }
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private void CategoryList_DragLeave(object sender, DragEventArgs e)
    {
        // 指针离开 ListView 整个边界时清除（在 item 之间移动不会触发）
        ClearCategoryItemHighlight();
    }

    // ---------- 拖拽：拖入导入 / 拖出到外部输入框 ----------

    private void MemeGridView_DragOver(object sender, DragEventArgs e)
    {
        // 内部 item 拖回网格自身（全部表情下禁止任何内部拖拽移动/重排）：显示禁止光标。
        if (ViewModel.DraggingMemes != null && ViewModel.DraggingMemes.Count > 0)
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        // 拒绝"无数据格式"的拖拽（如左侧分类栏项拖入图片区）：DraggingMemes 为空
        // 且不含 StorageItems/Bitmap 即非外部文件/图片拖入。此前无条件接受 Copy，
        // 而 CanReorderItems 为 true 时 WinUI 会显示插入占位把网格撑开一个位置
        // （分类拖入实际无效果，纯视觉 bug）。
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)
            && !e.DataView.Contains(StandardDataFormats.Bitmap))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        // 接受外部拖入（如从文件管理器拖图片进来做导入），确保 Drop 能触发。
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.IsCaptionVisible = false;
    }

    // ---------- 拖拽项事件（WinUI 内置重排 / 拖出） ----------

    // 项开始被拖出（编辑模式或非编辑模式都会触发，因为 CanDragItems=True）。
    // 记录被拖项 + 设 StorageItems（供拖到文件管理器/输入框时复制）。
    private void MemeGridView_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        // 防御性消除可能因为拖拽操作遗留的分类item高亮
        ClearCategoryItemHighlight();

        // 全量刷新（F5）重建 ItemsSource 期间禁止发起拖拽：此时 GridView 正在重置集合，
        // 若进入拖拽会让 WinUI 在重建中又操作同一容器而崩溃。直接取消本次拖拽。
        if (ViewModel.Reloading)
        {
            e.Cancel = true;
            Log("拖拽被取消：全量刷新进行中，避免重建 ItemsSource 与拖拽冲突导致崩溃");
            return;
        }

        // 图片拖拽会话期间关闭分类列表重排（问题2 方案A）：防止拖拽图片经过分类栏时
        // 触发插入占位把分类列表撑开。不能在 DragOver 里才关——WinUI 在会话早期
        // 已按当时的 CanReorderItems=true 计算过占位，首次拖拽必然被撑开。
        CategoryList.CanReorderItems = false;

        // 拖拽会话开始即彻底关闭预览浮窗：避免浮窗淡出 Storyboard 异步回调
        // 与 GridView 拖拽重排会话在 native 层交错访问同一容器树导致 failfast；
        // 同时拖拽时不再弹浮窗，避免遮挡鼠标视野。
        HidePreviewPopup(immediate: true, "拖拽开始");
        // 停止预览定时器：dump 显示崩溃发生在 DispatcherTimer Tick 的
        // UIAffinityReleaseQueue::DoCleanup 里销毁 DragItemsStartingEventArgs 时，
        // 与渲染 Tick 重入撞车触发 framework 层 reentrancy failfast。
        // 拖拽期间停掉定时器，消除这个竞态窗口。
        _previewTimer.Stop();

        var draggedVms = e.Items.Cast<MemeViewModel>().ToList();
        if (draggedVms.Count == 0) return;

        // 编辑模式多选：WinUI 内置重排整组依据的是 GridView.SelectedItems，
        // 所以被拖组 = 当前原生选中项（若拖动的项是选中组一员）；否则只拖当前项。
        List<MemeViewModel> group;
        var selected = MemeGridView.SelectedItems.Cast<MemeViewModel>().ToList();
        if (ViewModel.EditMode && selected.Count > 0 && draggedVms.Any(v => selected.Contains(v)))
            group = selected;
        else
            group = draggedVms;

        ViewModel.DraggingMemes = group.Select(m => m.Model).ToList();
        Log($"DragItemsStarting: 拖出 {ViewModel.DraggingMemes.Count} 张图片 (首项 {group[0].Title})");

        // 拖拽会话正式开始：配对快照（当前分类全量文件名 + 过滤视图顺序），作为重排合并的基准。
        SnapshotMemeOrders();

        // 拖出格式按配置分支：
        //  - StorageFileDrag 开启：
        //    已经验证, 确认 SetDataProvider 路径稳定, 不再存在
        //    DragItemsStarting 同步构造跨公寓 COM 对象，从而避开 DataPackage 析构时的释放竞态
        //    (0x40080201 / 0xc000027b)的崩溃问题。
        //  - StorageFileDrag 关闭：仅用 SetBitmap + in-mem 流
        //    （进程内、同公寓，释放无跨公寓 COM 开销，安全）。单张任意类型（含 GIF）都设 Bitmap 流，
        //     老 QQ 认 Bitmap 格式（静态图可拖入；GIF 会变为静态图，已知代价）。
        // 内部重排(CanReorderItems)不读 DataPackage 内容，与拖出格式互不影响。
        try
        {
            var valid = group
                .Where(v => !string.IsNullOrEmpty(v.LocalPath) && File.Exists(v.LocalPath))
                .ToList();
            if (valid.Count == 0)
            {
                Log("DragItemsStarting: 无可拖出文件（本地路径不存在），跳过设置拖出格式");
            }
            else if (ConfigService.Config.StorageFileDrag)
            {
                // 复用 ImageDragHelper：注册 StorageItems（延迟提供）+ 单张非 GIF 的 Bitmap 兜底。
                // GIF 仅作文件拖出（Bitmap 只静态图，塞 GIF 会变第一帧），保持动图。
                // shadowCopy：普通分类视图声明了 Move（内置重排需要），资源管理器会据此"复制到目标后删源"，
                // 故交给外部的是影子副本；全部表情视图只声明 Copy，直接给源路径即可。
                ImageDragHelper.ConfigureDragOut(e.Data, valid.Select(v => v.Model).ToList(), true, shadowCopy: !IsAllMemesView);
            }
            else
            {
                // 稳定路径：仅单张任意类型设 in-mem Bitmap 流（无 StorageFile）。
                if (valid.Count == 1)
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(valid[0].LocalPath!);
                        var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                        using (var dw = ms.GetOutputStreamAt(0))
                        using (var dwStream = dw.AsStreamForWrite())
                        {
                            dwStream.Write(bytes, 0, bytes.Length);
                            dwStream.Flush();
                        }
                        ms.Seek(0);
                        e.Data.SetBitmap(
                            Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(ms));
                    }
                    catch (Exception ex)
                    {
                        Log("DragItemsStarting: 构造位图流失败（已放弃图片格式）: " + ex.Message);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log("DragItemsStarting: 设拖出格式失败（已放弃，不影响重排）: " + ex.Message);
        }

        // 普通分类：Move 供内置重排(CanReorderItems)使用——实测该重排要求源允许 Move；Copy 供拖到
        // 外部(QQ/输入框)接收。允许 Move 意味着资源管理器拖出时会"复制后删源"，故普通分类交给外部
        // 的是影子副本（ConfigureDragOut 的 shadowCopy），数据目录里的源文件不受影响。
        // 全部表情：仅声明 Copy（禁止内部移动/重排，不允许 Move 语义），也就不需要影子副本。
        var op = IsAllMemesView
            ? DataPackageOperation.Copy
            : DataPackageOperation.Move | DataPackageOperation.Copy;
        e.Data.RequestedOperation = op;
    }

    // 拖拽完成。编辑模式下 WinUI 内置重排已把 _memeList 真正重排好，这里读顺序写回 Priority。
    private async void MemeGridView_DragItemsCompleted(object sender, DragItemsCompletedEventArgs e)
    {
        Log($"DragItemsCompleted: ViewModel.DraggingMemes={(ViewModel.DraggingMemes?.Count ?? 0)}, ViewModel.EditMode={ViewModel.EditMode}, DropResult={e.DropResult}");
        // 拖拽会话结束（无论拖到哪/是否取消）：恢复分类列表重排能力
        // （DragItemsStarting 里为防插入占位撑开被临时关闭）。必须在所有提前 return 之前恢复。
        // 且清除拖拽分类item的高亮
        CategoryList.CanReorderItems = true;
        ClearCategoryItemHighlight();
        if (ViewModel.DraggingMemes == null) return;

        // “全部表情”视图下项来自不同分类，不存在单一分类顺序，禁止重排写回，
        // 避免跨分类顺序被错误地写到某个分类的 metadata；且内部拖拽本就被禁止，
        // 此处直接提前返回。拖到左侧分类栏移动归属走 CategoryList 的 Drop（MoveMemesToCategoryAsync），与此无关。
        if (IsAllMemesView)
        {
            Log("DragItemsCompleted: 当前为“全部表情”视图，跳过重排写回（跨分类不允许重排序）");
            // 清空拖拽态，否则 _draggingMemes 残留会导致 IsBusyBlockingInput 一直为真（F5 被挡等）
            ViewModel.DraggingMemes = null;
            return;
        }

        // 重排为写操作（会写回当前分类 metadata）：若已有用户主动发起的写任务在跑，
        // 直接放弃本次重排；WinUI 已改动网格内顺序，故一并回滚容器顺序，避免 UI 与数据不一致。
        if (!TryGuardWrite())
        {
            Log("[拖拽] 写任务进行中，放弃本次重排并回滚网格顺序");
            if (_memeFilterVmSnapshot != null)
                Utils.RestoreOrder(ViewModel.MemeList, _memeFilterVmSnapshot);
            ResumePreviewTimerAfterDrag();
            return;
        }

        // 拖拽结束：恢复预览定时器（仅当窗口可见）。与 DragItemsStarting 里的
        // _previewTimer.Stop() 成对，避免拖拽期间停定时器导致预览功能永久失效。
        ResumePreviewTimerAfterDrag();

        // 记录整组被拖项（编辑模式多选拖拽时是整组），重排后据此恢复多选状态
        var draggedGroup = ViewModel.DraggingMemes?.ToList() ?? new List<MemeModel>();

        // 沿用 WinUI 内置拖拽重排后的列表当前顺序。
        var filteredOrder = ViewModel.MemeList.Select(m => m.FileName).ToList();

        Log($"DragItemsCompleted: 重排完成, 项数={filteredOrder.Count}");

        // 多集交换：把可见项的新顺序合并回"当前分类全量顺序"，未显示的图片保持原位
        // （搜索态下 WinUI 只重排了过滤视图，直接按它整体重编号会把未显示项挤错位）。
        // 快照缺失时退化为"全量=过滤顺序"，等价于旧行为。
        List<string>? fullOrder = null;
        try
        {
            fullOrder = Utils.MergeSubsetOrder(
                _memeFullOrderSnapshot ?? filteredOrder,
                _memeFilterOrderSnapshot ?? filteredOrder,
                filteredOrder);
        }
        catch (Utils.SubsetMismatchException ex)
        {
            // 基准失效（拖拽期间搜索词或数据变化）：回滚网格顺序、不写盘、提示用户重试。
            var snapshotModels = (_memeFilterVmSnapshot ?? (IReadOnlyList<MemeViewModel>)ViewModel.MemeList)
                .Select(vm => vm.Model)
                .ToList();
            var dupSummary = Utils.DescribeSortDuplicates(snapshotModels);
            if (_memeFilterVmSnapshot != null)
                Utils.RestoreOrder(ViewModel.MemeList, _memeFilterVmSnapshot);
            if (dupSummary != null)
            {
                Log($"[拖拽] 图片重排放弃（{ex.Message}: {dupSummary.LogDetails}），已回滚网格顺序");
                await DialogHelper.ShowSortFailedAsync(XamlRoot, dupSummary.DialogReason);
            }
            else
            {
                Log($"[拖拽] 图片重排放弃（{ex.Message}），已回滚网格顺序");
                await DialogHelper.ShowSortFailedAsync(XamlRoot, ex.Message);
            }
        }

        if (fullOrder is not null)
        {
            try
            {
                await _engine.ReorderMemesAsync(ViewModel.CurrentCategory, fullOrder);
                Log($"DragItemsCompleted: 重排写回 {fullOrder.Count} 张图片到分类「{ViewModel.CurrentCategory}」");
            }
            catch (Exception ex)
            {
                Log($"[拖拽] ReorderMemesAsync 写回失败: {ex}");
            }
        }
        // 场景A：仅顺序变、内容不变。已就地调整 _memeList，不重建集合以保持滚动条位置。

        // 编辑模式下：重排时 WinUI 会把选中重置为仅被拖动的那一张，导致多选变单选；
        // 这里按拖拽开始时记录的整组(_draggingMemes/draggedGroup)恢复多选高亮。
        if (ViewModel.EditMode && draggedGroup.Count > 0 && !App.MainWindow.IsClosing)
        {
            try
            {
                var vms = draggedGroup
                    .Select(m => ViewModel.MemeList.FirstOrDefault(v => v.FileName.Equals(m.FileName, StringComparison.OrdinalIgnoreCase)))
                    .Where(v => v != null)
                    .ToList()!;
                ClearGridSelection();
                foreach (var vm in vms)
                    MemeGridView.SelectedItems.Add(vm);
                UpdateBatchButtons();
            }
            catch (Exception ex)
            {
                Log($"[拖拽] 恢复多选选中失败: {ex}");
            }
        }

        // 图片被拖出数据目录(外部)导致文件消失，由 FileWatcher 监听并统一处理
        // （差集识别库内移动 vs 库外移出，就地移除失效控件+弹窗），此处无需额外逻辑。

        ViewModel.DraggingMemes = null;
    }

    // 拖拽会话收尾：恢复预览定时器（与 DragItemsStarting 里的 Stop 成对，仅窗口可见时）。
    private void ResumePreviewTimerAfterDrag()
    {
        if (App.MainWindow.IsAppVisible && !App.MainWindow.IsClosing)
            _previewTimer.Start();
    }

    private async void MemeGridView_Drop(object sender, DragEventArgs e)
    {
        Log("Drop 事件触发");
        var view = e.DataView;

        // 内部拖拽
        if (ViewModel.DraggingMemes != null && ViewModel.DraggingMemes.Count > 0)
        {
            var memes = ViewModel.DraggingMemes;
            ViewModel.DraggingMemes = null;

            // 编辑模式下，网格内重排交给 WinUI 内置重排（CanReorderItems），
            // 落点在 DragItemsCompleted 里读新顺序写回 Priority，这里不处理。
            if (ViewModel.EditMode)
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                return;
            }

            // “全部表情”视图（CurrentCategory 为空）下：拖到网格自身无意义
            // （无单一当前分类可作移动目标），且禁止跨分类重排序。直接忽略，
            // 真正的“移动归属”请拖到左侧分类栏（CategoryListItem_Drop）。
            if (IsAllMemesView)
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                return;
            }

            // 非编辑模式：拖到网格（当前分类）视为移动到当前分类（原地，通常无意义但保持行为一致）
            int moved = memes.Count(m => !m.Category.Equals(ViewModel.CurrentCategory, StringComparison.OrdinalIgnoreCase));
            if (moved > 0)
            {
                // 写锁守卫 + 冲突守卫 + 后台移动均委托 MemeOperationService
                await _memeOps.MoveMemesAsync(memes, ViewModel.CurrentCategory);
                e.AcceptedOperation = DataPackageOperation.Copy;
                return;
            }
        }

        // 列出所有可用的数据格式，便于排查 QQ 等特殊来源
        var formats = view.AvailableFormats;
        Log($"Drop: 可用格式数量={formats.Count}");
        foreach (var f in formats)
            Log($"Drop: 格式 = {f}");

        // 收集所有待导入的源路径（复用 ImageDragHelper：StorageItems 直接用原路径；Bitmap 先落临时文件）
        var importPaths = await ImageDragHelper.CollectDropPathsAsync(view);
        // 标记临时文件（Bitmap 落地），导入后用于清理
        var tempPrefix = Path.GetTempPath().TrimEnd('\\').ToLowerInvariant();
        var tempPaths = importPaths
            .Where(p => p.ToLowerInvariant().StartsWith(tempPrefix))
            .ToList();

        try
        {
            // 统一走后台批量导入（含写入锁守卫、进度条、分类守卫刷新）
            if (importPaths.Count > 0)
                await RunBatchImportAsync(importPaths, ImportTargetCategory);
        }
        finally
        {
            // 清理 Bitmap 落地的临时文件（导入已在后台读取完毕，此时删除安全）
            foreach (var t in tempPaths)
            {
                try { File.Delete(t); } catch { }
            }
        }

        if (importPaths.Count == 0)
            Log("拖入: 未导入任何图片（已忽略不符合要求的拖拽对象）");
    }

    // ---------- Win32 层拖入文件（WM_DROPFILES，由 MainWindow 转发路径）----------

    public void HandleExternalDropPaths(List<string> paths)
    {
        // 拦截拖入：写任务进行中弹“操作进行中”提示（与其它写入口一致）；
        // 其余忙态（模态弹窗未处理 / 拖拽重排中 / 刷新中）仅静默拦截，避免叠加弹窗。
        if (IsBusyBlockingInput())
        {
            if (_batchRunner.IsWriteActive)
                _ = DialogHelper.ShowWriteBusyAsync(this.XamlRoot);
            else
                Log("WM_DROPFILES 被拦截：存在未处理的模态弹窗 / 拖拽重排 / 刷新进行中，忽略本次拖入");
            return;
        }

        if (paths.Count > 0)
            Log($"拖入 {paths.Count} 个文件, 目标分类={ViewModel.CurrentCategory}");

        // 异步导入，不阻塞窗口过程
        _ = ImportDroppedFilesAsync(paths);
    }

    private async Task ImportDroppedFilesAsync(List<string> paths)
    {
        if (paths.Count == 0) return;

        // 复用后台批量导入（含进度条与分类守卫），拖入与按钮导入行为保持一致
        await RunBatchImportAsync(paths, ImportTargetCategory);
    }

    // 图片扩展名判断：供拖拽/外部窗口等 View 层场景复用（引擎/VM 层直接用 AppConstants.IsImage）。
    internal static bool IsImage(string ext) => AppConstants.IsImage(ext);
}
