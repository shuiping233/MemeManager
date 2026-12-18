using System.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MemeManager.Views;

public sealed partial class BatchImportDialog : UserControl
{
    private readonly ConfigService _configService;
    private readonly Stretch _thumbnailStretch;
    private readonly CancellationTokenSource _ocrCts = new();
    private readonly bool _autoRunOcr;
    private readonly Func<IProgress<BatchProgress>, CancellationToken, Task<PrepareImportResult>>? _prepareWork;
    private readonly TaskCompletionSource<bool> _tcs = new();

    private Panel? _hostContainer;
    private Control? _previousFocus;
    private bool _suppressComboApply = true;
    private bool _syncingSelection;
    private bool _closed;
    private bool _confirmed;

    public BatchImportViewModel ViewModel { get; }
    public bool IsClosing => _closed;
    private double DialogMinWidth => AppConstants.BatchDialogMinWidth;
    private double DialogMaxWidth => AppConstants.BatchDialogMaxWidth;
    private double DialogMaxHeight => AppConstants.BatchDialogMaxHeight;
    private double DialogListMinHeight => AppConstants.BatchDialogListMinHeight;
    private double DialogListMaxHeight => AppConstants.BatchDialogListMaxHeight;

    public BatchImportDialog(
        BatchImportViewModel viewModel,
        ConfigService configService,
        bool autoRunOcr,
        Func<IProgress<BatchProgress>, CancellationToken, Task<PrepareImportResult>>? prepareWork = null)
    {
        ViewModel = viewModel;
        _configService = configService;
        _autoRunOcr = autoRunOcr;
        _prepareWork = prepareWork;
        _thumbnailStretch = ToStretch(ImageStretchModeHelper.Parse(configService.Config.ImageStretch));

        Resources["CategoryDropDownMaxHeight"] = AppConstants.CategoryMenuMaxHeight;
        Resources["CategoryComboTextMaxWidth"] = Math.Max(40, AppConstants.DefaultCategoryWidth - 28);
        InitializeComponent();

        PreviewPopupControl.Configure(configService, Placement.Right, "[批量窗口预览]");

        RequestedTheme = DialogHelper.DialogTheme;

        DialogTitleText.Text = ViewModel.Mode switch
        {
            BatchOverlayMode.Rename => Localization.Get("BatchRename_Title"),
            BatchOverlayMode.Move => Localization.Get("BatchMove_Title"),
            BatchOverlayMode.OmpExport => Localization.Get("OmpExport_Title"),
            BatchOverlayMode.OmpImport => Localization.Get("OmpImport_Title"),
            _ => Localization.Get("BatchImport_Title")
        };
        if (ViewModel.IsBatchRenameMode)
            DupGroupTitleText.Text = Localization.Get("BatchRename_GroupTitle");

        ConfirmButton.Content = ViewModel.Mode switch
        {
            BatchOverlayMode.OmpExport => Localization.Get("OmpExport_Confirm"),
            _ => Localization.Get("BatchImport_Confirm")
        };
        CancelButton.Content = Localization.Get("Dialog_Cancel");
        ConfirmNewCategoryButton.Content = Localization.Get("Dialog_OK");

        var selectionMode = configService.Config.ExplorerStyleMultiSelect
            ? ListViewSelectionMode.Extended
            : ListViewSelectionMode.Multiple;
        DuplicateListView.SelectionMode = selectionMode;
        NewListView.SelectionMode = selectionMode;

        ViewModel.SelectionSynced += OnViewModelSelectionSynced;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        BackdropGrid.SizeChanged += OnOverlaySizeChanged;

        if (_prepareWork != null)
        {
            ViewModel.IsPreparing = true;
            ConfirmButton.IsEnabled = false;
        }

        Loaded += OnOverlayLoaded;
    }

    public Task<bool> ShowAsync(Panel hostContainer)
    {
        _hostContainer = hostContainer;
        _previousFocus = hostContainer.XamlRoot != null
            ? FocusManager.GetFocusedElement(hostContainer.XamlRoot) as Control
            : null;
        UpdateGroupListMaxHeights(hostContainer.ActualHeight);
        hostContainer.Children.Add(this);
        return _tcs.Task;
    }

    public void Dismiss() => CloseOverlay(confirmed: false);

    public static string FormatOcrStatus(OcrStatus? status, bool isRunning)
    {
        if (isRunning) return Localization.Get("Dialog_OcrFill_Running");
        return status switch
        {
            OcrStatus.Success => Localization.Get("Dialog_OcrStatus_Success"),
            OcrStatus.Empty => Localization.Get("Dialog_OcrStatus_Empty"),
            OcrStatus.Failed => Localization.Get("Dialog_OcrStatus_Failed"),
            _ => string.Empty
        };
    }

    public static Brush? FormatOcrStatusBrush(OcrStatus? status, bool isRunning)
    {
        var resources = Application.Current?.Resources;
        if (resources == null) return null;

        if (!isRunning && status == OcrStatus.Success &&
            resources.TryGetValue("SystemFillColorSuccessBrush", out var okObj) && okObj is Brush okBrush)
            return okBrush;

        if (!isRunning && status == OcrStatus.Failed &&
            ((resources.TryGetValue("SystemFillColorCriticalBrush", out var errObj) && errObj is Brush errBrush) ||
             (resources.TryGetValue("SystemErrorTextColor", out var fallbackObj) && fallbackObj is Brush errFallback)))
        {
            return (resources.TryGetValue("SystemFillColorCriticalBrush", out var b1) ? b1 : resources["SystemErrorTextColor"]) as Brush;
        }

        return resources.TryGetValue("TextFillColorSecondaryBrush", out var defObj) ? defObj as Brush : null;
    }

    public static string FormatOcrElapsed(double? seconds, bool isRunning) =>
        isRunning || seconds is not { } s
            ? string.Empty
            : string.Format(Localization.Get("Dialog_OcrElapsed_Format"), s);

    private static Stretch ToStretch(ImageStretchMode mode) => mode switch
    {
        ImageStretchMode.None => Stretch.None,
        ImageStretchMode.Fill => Stretch.Fill,
        ImageStretchMode.Uniform => Stretch.Uniform,
        _ => Stretch.UniformToFill
    };

    private async void OnOverlayLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnOverlayLoaded;
        _suppressComboApply = false;
        UpdateGroupListMaxHeights();
        ((Storyboard)Resources["OverlayShowStoryboard"]).Begin();
        FocusDefaultActionButton();

        if (_prepareWork != null)
        {
            try
            {
                PreparingStatusText.Text = string.Format(Localization.Get("BatchImport_Preparing"), 0, 0);
                long lastReportTicks = 0;
                var progress = new Progress<BatchProgress>(p =>
                {
                    long now = Environment.TickCount64;
                    if (p.Completed < p.Total && now - lastReportTicks < 33) return;
                    lastReportTicks = now;

                    if (p.Total > 0)
                    {
                        PreparingProgressBar.Maximum = p.Total;
                        PreparingProgressBar.Value = p.Completed;
                    }
                    PreparingStatusText.Text = string.Format(Localization.Get("BatchImport_Preparing"), p.Completed, p.Total);
                });
                var prepared = await _prepareWork(progress, _ocrCts.Token);
                if (_ocrCts.IsCancellationRequested || _closed) return;
                if (prepared.DuplicateCount > 0)
                {
                    Logger.Log($"[批量导入] 准备阶段跳过 {prepared.DuplicateCount} 个批内重复文件: " +
                               string.Join(", ", prepared.Duplicates.Select(d => $"{Path.GetFileName(d.SourcePath)}({d.Hash})")));
                }
                ViewModel.LoadPreparedItems(prepared.Items);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                ViewModel.IsPreparing = false;
                ConfirmButton.IsEnabled = (ViewModel.DuplicateItems.Count + ViewModel.NewItems.Count) > 0;
                UpdateGroupListMaxHeights();
                if (!_closed)
                    FocusDefaultActionButton();
            }
        }

        OnViewModelSelectionSynced();
        if (_autoRunOcr && !_closed)
            _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedEditableItems(), _ocrCts.Token);
    }

    private void CloseOverlay(bool confirmed)
    {
        if (_closed) return;
        _closed = true;
        _confirmed = confirmed;

        BackdropGrid.IsHitTestVisible = false;
        BackdropGrid.SizeChanged -= OnOverlaySizeChanged;
        ViewModel.SelectionSynced -= OnViewModelSelectionSynced;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _ocrCts.Cancel();
        _ocrCts.Dispose();
        PreviewPopupControl.Dispose();

        ((Storyboard)Resources["OverlayShowStoryboard"]).Stop();
        if (IsLoaded && _hostContainer != null)
        {
            ((Storyboard)Resources["OverlayHideStoryboard"]).Begin();
            return;
        }

        FinishCloseOverlay();
    }

    private void OverlayHideStoryboard_Completed(object? sender, object e) => FinishCloseOverlay();

    private void FocusDefaultActionButton()
    {
        if (ConfirmButton.IsEnabled)
            ConfirmButton.Focus(FocusState.Programmatic);
        else
            CancelButton.Focus(FocusState.Programmatic);
    }

    private void FinishCloseOverlay()
    {
        _hostContainer?.Children.Remove(this);
        _hostContainer = null;
        if (_previousFocus is { IsLoaded: true })
            _previousFocus.Focus(FocusState.Programmatic);
        _previousFocus = null;
        _tcs.TrySetResult(_confirmed);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BatchImportViewModel.HasDuplicateItems)
            or nameof(BatchImportViewModel.HasNewItems)
            or nameof(BatchImportViewModel.IsDuplicateGroupExpanded)
            or nameof(BatchImportViewModel.IsNewGroupExpanded))
        {
            UpdateGroupListMaxHeights();
        }
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateGroupListMaxHeights();

    private void UpdateGroupListMaxHeights(double? knownHostHeight = null)
    {
        double hostHeight = BackdropGrid.ActualHeight > 0
            ? BackdropGrid.ActualHeight
            : (knownHostHeight is > 0 ? knownHostHeight.Value : (XamlRoot?.Size.Height ?? 750));

        double maxCardHeight = Math.Min(AppConstants.BatchDialogMaxHeight, Math.Max(320, hostHeight));
        CardBorder.MaxHeight = maxCardHeight;

        double titleH = DialogTitleText.ActualHeight > 0 ? DialogTitleText.ActualHeight : 28;
        double topH = TopToolbarCard.ActualHeight > 0 ? TopToolbarCard.ActualHeight : 52;
        double bottomH = BottomBar.ActualHeight > 0 ? BottomBar.ActualHeight : 36;
        // Card padding (48) + 3 RowSpacings (36) = 84
        double availableForLists = maxCardHeight - titleH - topH - bottomH - 84;

        bool dupVisible = ViewModel.HasDuplicateItems && ViewModel.IsDuplicateGroupExpanded;
        bool newVisible = ViewModel.HasNewItems && ViewModel.IsNewGroupExpanded;
        int expandedHeaders = (dupVisible ? 1 : 0) + (newVisible ? 1 : 0);
        double totalMax = Math.Min(
            AppConstants.BatchDialogListMaxHeight,
            Math.Max(120, availableForLists - expandedHeaders * 58 - (dupVisible && newVisible ? 10 : 0)));

        ListContainerGrid.MinHeight = Math.Min(AppConstants.BatchDialogListMinHeight, totalMax);

        if (dupVisible && newVisible)
        {
            DuplicateListView.MaxHeight = totalMax * 0.48;
            NewListView.MaxHeight = totalMax * 0.52;
        }
        else
        {
            DuplicateListView.MaxHeight = totalMax;
            NewListView.MaxHeight = totalMax;
        }
    }

    private void OnViewModelSelectionSynced()
    {
        if (_syncingSelection) return;
        _syncingSelection = true;
        try
        {
            SyncListViewSelection(DuplicateListView, ViewModel.DuplicateItems);
            SyncListViewSelection(NewListView, ViewModel.NewItems);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private static void SyncListViewSelection(ListView listView, IReadOnlyList<BatchImportItemViewModel> items)
    {
        if (items.Count > 0 && items.All(i => i.IsChecked))
        {
            if (listView.SelectedItems.Count != items.Count)
                listView.SelectAll();
            return;
        }
        if (items.All(i => !i.IsChecked))
        {
            if (listView.SelectedItems.Count > 0)
                listView.SelectedItems.Clear();
            return;
        }

        foreach (var item in items)
        {
            bool selected = listView.SelectedItems.Contains(item);
            if (item.IsChecked && !selected)
                listView.SelectedItems.Add(item);
            else if (!item.IsChecked && selected)
                listView.SelectedItems.Remove(item);
        }
    }

    private void GroupListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        _syncingSelection = true;
        try
        {
            foreach (var obj in e.AddedItems)
            {
                if (obj is BatchImportItemViewModel item && item.CanEdit)
                    item.IsChecked = true;
            }
            foreach (var obj in e.RemovedItems)
            {
                if (obj is BatchImportItemViewModel item && item.CanEdit)
                    item.IsChecked = false;
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void TopCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressComboApply || sender is not ComboBox { SelectedItem: string cat }) return;
        ViewModel.ApplyCategoryToChecked(cat);
    }

    private void DupCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressComboApply || sender is not ComboBox { SelectedItem: string cat }) return;
        ViewModel.ApplyCategoryToDuplicateChecked(cat);
    }

    private void NewCategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressComboApply || sender is not ComboBox { SelectedItem: string cat }) return;
        ViewModel.ApplyCategoryToNewChecked(cat);
    }

    private void NewCategoryFlyout_Opened(object? sender, object e)
    {
        NewCategoryBox.Text = string.Empty;
        NewCategoryErrorText.Visibility = Visibility.Collapsed;
        NewCategoryBox.Focus(FocusState.Programmatic);
    }

    private void NewCategoryBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            TryCommitNewCategory();
        }
    }

    private void ConfirmNewCategory_Click(object sender, RoutedEventArgs e) => TryCommitNewCategory();

    private void TryCommitNewCategory()
    {
        if (ViewModel.TryAddCategory(NewCategoryBox.Text, out var added))
        {
            NewCategoryErrorText.Visibility = Visibility.Collapsed;
            NewCategoryFlyout.Hide();
            ViewModel.ApplyCategoryToChecked(added);
        }
        else
        {
            NewCategoryErrorText.Text = Localization.Get("BatchImport_InvalidCategory");
            NewCategoryErrorText.Visibility = Visibility.Visible;
        }
    }

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        PreviewPopupControl.Hide(immediate: true, reason: "RemoveSelected");
        ViewModel.RemoveChecked();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        PreviewPopupControl.Hide(immediate: true, reason: "RemoveItem");
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item })
            ViewModel.RemoveItem(item);
    }

    private void OcrSelected_Click(object sender, RoutedEventArgs e) =>
        _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedEditableItems(), _ocrCts.Token);

    private void DupGroupOcr_Click(object sender, RoutedEventArgs e) =>
        _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedDuplicateEditableItems(), _ocrCts.Token);

    private void NewGroupOcr_Click(object sender, RoutedEventArgs e) =>
        _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedNewItems(), _ocrCts.Token);

    private void ItemOcr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item })
            _ = ViewModel.RunOcrForItemAsync(item, _ocrCts.Token);
    }

    private void Thumb_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is not Border { Child: Image img })
            return;

        if (args.NewValue is not BatchImportItemViewModel item)
        {
            img.Source = null;
            return;
        }

        img.Stretch = _thumbnailStretch;
        if (File.Exists(item.SourcePath))
        {
            img.Source = new BitmapImage(new Uri(item.SourcePath))
            {
                DecodePixelWidth = 96
            };
        }
        else
        {
            img.Source = null;
        }
    }

    private void Thumb_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item } anchor &&
            !string.IsNullOrWhiteSpace(item.SourcePath))
        {
            var pos = e.GetCurrentPoint(null).Position;
            var cfg = _configService.Config;
            double maxW = cfg.PreviewMaxWidth > 0 ? cfg.PreviewMaxWidth : AppConstants.PreviewMaxWidth;
            double maxH = cfg.PreviewMaxHeight > 0 ? cfg.PreviewMaxHeight : AppConstants.PreviewMaxHeight;
            PreviewPopupControl.RequestShow(anchor, pos, () =>
            {
                if (!File.Exists(item.SourcePath)) return null;
                var (nw, nh) = ImagePreviewPopup.ReadNativePixelSize(item.SourcePath);
                var bmp = new BitmapImage
                {
                    CreateOptions = BitmapCreateOptions.IgnoreImageCache
                };
                if (nw > maxW || nh > maxH)
                {
                    var (w, h) = Utils.FitWithin(nw, nh, maxW, maxH);
                    if (w >= h)
                        bmp.DecodePixelWidth = (int)Math.Round(w);
                    else
                        bmp.DecodePixelHeight = (int)Math.Round(h);
                }
                bmp.UriSource = new Uri(item.SourcePath);
                return new ImagePreviewRequest(
                    anchor,
                    bmp,
                    Title: null,
                    LogTitle: item.Title,
                    SourcePath: item.SourcePath,
                    NaturalSize: (nw, nh));
            });
        }
    }

    private void Thumb_PointerMoved(object sender, PointerRoutedEventArgs e) =>
        PreviewPopupControl.OnContainerPointerMoved(e.GetCurrentPoint(null).Position);

    private void Thumb_PointerExited(object sender, PointerRoutedEventArgs e) =>
        PreviewPopupControl.OnAnchorPointerExited();

    private void BackdropGrid_PointerMoved(object sender, PointerRoutedEventArgs e) =>
        PreviewPopupControl.OnContainerPointerMoved(e.GetCurrentPoint(null).Position);

    private void TitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Up or VirtualKey.Down)
            e.Handled = true;
    }

    private async void TitleBox_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = true;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Text)) return;
            var raw = await data.GetTextAsync();
            var pasted = BatchImportItemViewModel.SanitizeTitle(raw);
            var current = box.Text ?? string.Empty;
            int selStart = Math.Clamp(box.SelectionStart, 0, current.Length);
            int selLen = Math.Clamp(box.SelectionLength, 0, current.Length - selStart);
            var merged = BatchImportItemViewModel.SanitizeTitle(
                current[..selStart] + pasted + current[(selStart + selLen)..]);
            box.Text = merged;
            box.SelectionStart = Math.Min(merged.Length, selStart + pasted.Length);
        }
        catch (Exception ex)
        {
            Logger.Log($"[BatchImport] 粘贴标题失败: {ex.Message}");
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => CloseOverlay(confirmed: true);

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseOverlay(confirmed: false);

    private void BackdropGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Handled) return;
        if (!IsInteractiveControlSource(e.OriginalSource as DependencyObject))
        {
            e.Handled = true;
            Focus(FocusState.Programmatic);
        }
    }

    private void ItemRow_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (IsInteractiveControlSource(args.OriginalSource as DependencyObject))
            args.Handled = true;
    }

    private bool IsInteractiveControlSource(DependencyObject? node)
    {
        while (node != null && !ReferenceEquals(node, BackdropGrid) && !ReferenceEquals(node, this))
        {
            if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
                or TextBox
                or ComboBox
                or ListViewItem
                or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar)
                return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private void Overlay_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled) return;

        var focused = XamlRoot != null ? FocusManager.GetFocusedElement(XamlRoot) : null;
        if (focused is ComboBox { IsDropDownOpen: true } or ComboBoxItem)
            return;

        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseOverlay(confirmed: false);
            return;
        }

        if (e.Key == VirtualKey.Enter && ConfirmButton.IsEnabled)
        {
            if (focused is Button)
                return;

            e.Handled = true;
            CloseOverlay(confirmed: true);
        }
    }
}
