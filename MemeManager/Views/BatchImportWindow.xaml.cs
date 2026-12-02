using System.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace MemeManager.Views;

public sealed partial class BatchImportWindow : Window
{
    private readonly ImagePreviewPopupHelper _previewHelper;
    private readonly Stretch _thumbnailStretch;
    private readonly CancellationTokenSource _ocrCts = new();
    private readonly bool _autoRunOcr;
    private readonly Func<IProgress<BatchProgress>, CancellationToken, Task<IReadOnlyList<PreparedImportItem>>>? _prepareWork;
    private readonly TaskCompletionSource<bool> _tcs = new();
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;

    private bool _suppressComboApply = true;
    private bool _syncingSelection;
    private bool _started;
    private bool _confirmed;

    public BatchImportViewModel ViewModel { get; }

    public BatchImportWindow(
        BatchImportViewModel viewModel,
        ConfigService configService,
        Window ownerWindow,
        bool autoRunOcr,
        Func<IProgress<BatchProgress>, CancellationToken, Task<IReadOnlyList<PreparedImportItem>>>? prepareWork = null)
    {
        ViewModel = viewModel;
        _autoRunOcr = autoRunOcr;
        _prepareWork = prepareWork;
        _previewHelper = new ImagePreviewPopupHelper(configService, GetWorkAreaInWindowCoords);
        _thumbnailStretch = ToStretch(ImageStretchModeHelper.Parse(configService.Config.ImageStretch));

        InitializeComponent();

        _hwnd = WindowNative.GetWindowHandle(this);
        var ownerHwnd = WindowNative.GetWindowHandle(ownerWindow);
        if (ownerHwnd != IntPtr.Zero)
            NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWLP_HWNDPARENT, ownerHwnd);

        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd));
        ConfigureAppWindow(ownerWindow);

        RootGrid.RequestedTheme = DialogHelper.DialogTheme;
        Title = ViewModel.IsBatchRenameMode
            ? Localization.Get("BatchRename_Title")
            : Localization.Get("BatchImport_Title");
        if (ViewModel.IsBatchRenameMode)
            DupGroupTitleText.Text = Localization.Get("BatchRename_GroupTitle");

        ConfirmButton.Content = Localization.Get("BatchImport_Confirm");
        CancelButton.Content = Localization.Get("Dialog_Cancel");
        ConfirmNewCategoryButton.Content = Localization.Get("Dialog_OK");

        var selectionMode = configService.Config.ExplorerStyleMultiSelect
            ? ListViewSelectionMode.Extended
            : ListViewSelectionMode.Multiple;
        DuplicateListView.SelectionMode = selectionMode;
        NewListView.SelectionMode = selectionMode;

        ViewModel.SelectionSynced += OnViewModelSelectionSynced;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        RootGrid.SizeChanged += OnRootGridSizeChanged;

        if (_prepareWork != null)
        {
            ViewModel.IsPreparing = true;
            ConfirmButton.IsEnabled = false;
        }

        Activated += OnWindowActivated;
        Closed += OnWindowClosed;
    }

    public Task<bool> ShowModalAsync()
    {
        Activate();
        return _tcs.Task;
    }

    private void ConfigureAppWindow(Window ownerWindow)
    {
        try
        {
            if (File.Exists(AppConstants.IconPath))
                _appWindow.SetIcon(AppConstants.IconPath);

            if (_appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsModal = true;
                presenter.IsMinimizable = false;
            }

            var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest);
            var work = display?.WorkArea ?? new RectInt32(0, 0, 1280, 800);
            int width = Math.Clamp(960, 560, Math.Max(560, work.Width - 64));
            int height = Math.Clamp(720, 440, Math.Max(440, work.Height - 64));

            var ownerId = Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(ownerWindow));
            var ownerAppWin = AppWindow.GetFromWindowId(ownerId);
            int x = ownerAppWin != null
                ? ownerAppWin.Position.X + (ownerAppWin.Size.Width - width) / 2
                : work.X + (work.Width - width) / 2;
            int y = ownerAppWin != null
                ? ownerAppWin.Position.Y + (ownerAppWin.Size.Height - height) / 2
                : work.Y + (work.Height - height) / 2;

            x = Math.Clamp(x, work.X, Math.Max(work.X, work.X + work.Width - width));
            y = Math.Clamp(y, work.Y, Math.Max(work.Y, work.Y + work.Height - height));

            _appWindow.MoveAndResize(new RectInt32(x, y, width, height));
        }
        catch (Exception ex)
        {
            Logger.Log($"[BatchWindow] 初始化窗口尺寸失败: {ex.Message}");
        }
    }

    private Rect GetWorkAreaInWindowCoords()
    {
        try
        {
            var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Nearest);
            if (display != null)
            {
                var r = display.WorkArea;
                var pos = _appWindow.Position;
                double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
                return new Rect(
                    (r.X - pos.X) / scale,
                    (r.Y - pos.Y) / scale,
                    r.Width / scale,
                    r.Height / scale);
            }
        }
        catch
        {
        }
        return new Rect(0, 0, double.PositiveInfinity, double.PositiveInfinity);
    }

    private static Stretch ToStretch(ImageStretchMode mode) => mode switch
    {
        ImageStretchMode.None => Stretch.None,
        ImageStretchMode.Fill => Stretch.Fill,
        ImageStretchMode.Uniform => Stretch.Uniform,
        _ => Stretch.UniformToFill
    };

    private async void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_started) return;
        _started = true;
        _suppressComboApply = false;
        UpdateGroupListMaxHeights();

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
                if (_ocrCts.IsCancellationRequested) return;
                ViewModel.LoadPreparedItems(prepared);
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
            }
        }

        OnViewModelSelectionSynced();
        if (_autoRunOcr)
            _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedEditableItems(), _ocrCts.Token);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Activated -= OnWindowActivated;
        Closed -= OnWindowClosed;
        RootGrid.SizeChanged -= OnRootGridSizeChanged;
        ViewModel.SelectionSynced -= OnViewModelSelectionSynced;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _ocrCts.Cancel();
        _ocrCts.Dispose();
        _previewHelper.Dispose();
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

    private void OnRootGridSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateGroupListMaxHeights();

    private void UpdateGroupListMaxHeights()
    {
        if (RootGrid.ActualHeight <= 0) return;

        bool dupVisible = ViewModel.HasDuplicateItems && ViewModel.IsDuplicateGroupExpanded;
        bool newVisible = ViewModel.HasNewItems && ViewModel.IsNewGroupExpanded;

        double available = RootGrid.ActualHeight - TopToolbarCard.ActualHeight - BottomBar.ActualHeight - 56;
        int expandedHeaders = (dupVisible ? 1 : 0) + (newVisible ? 1 : 0);
        double totalMax = Math.Max(120, available - expandedHeaders * 58);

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
        _previewHelper.Hide();
        ViewModel.RemoveChecked();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        _previewHelper.Hide();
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
        if (sender is not Border { Child: Image img } || args.NewValue is not BatchImportItemViewModel item)
            return;

        img.Stretch = _thumbnailStretch;
        if (File.Exists(item.SourcePath))
        {
            img.Source = new BitmapImage(new Uri(item.SourcePath))
            {
                DecodePixelWidth = 96,
                CreateOptions = BitmapCreateOptions.IgnoreImageCache
            };
        }
        else
        {
            img.Source = null;
        }
    }

    private void Thumb_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item } anchor)
            _previewHelper.OnAnchorPointerEntered(anchor, item.SourcePath, e);
    }

    private void Thumb_PointerMoved(object sender, PointerRoutedEventArgs e) =>
        _previewHelper.OnAnchorPointerMoved(e);

    private void Thumb_PointerExited(object sender, PointerRoutedEventArgs e) =>
        _previewHelper.OnAnchorPointerExited();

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
            Logger.Log($"[BatchWindow] 粘贴标题失败: {ex.Message}");
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = false;
        Close();
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Cancel_Click(sender, e);
        }
    }
}
