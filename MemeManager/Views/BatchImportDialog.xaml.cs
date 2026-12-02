using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MemeManager.Views;

public sealed partial class BatchImportDialog : AppContentDialog
{
    private readonly ImagePreviewPopupHelper _previewHelper;
    private readonly Stretch _thumbnailStretch;
    private readonly CancellationTokenSource _ocrCts = new();
    private readonly bool _autoRunOcr;
    private readonly Func<IProgress<BatchProgress>, CancellationToken, Task<IReadOnlyList<PreparedImportItem>>>? _prepareWork;
    private bool _suppressComboApply = true;
    private bool _syncingSelection;

    public BatchImportViewModel ViewModel { get; }

    public BatchImportDialog(
        BatchImportViewModel viewModel,
        ConfigService configService,
        XamlRoot xamlRoot,
        bool autoRunOcr,
        Func<IProgress<BatchProgress>, CancellationToken, Task<IReadOnlyList<PreparedImportItem>>>? prepareWork = null)
    {
        ViewModel = viewModel;
        _autoRunOcr = autoRunOcr;
        _prepareWork = prepareWork;
        _previewHelper = new ImagePreviewPopupHelper(configService);
        _thumbnailStretch = ToStretch(ImageStretchModeHelper.Parse(configService.Config.ImageStretch));

        InitializeComponent();

        Resources["ContentDialogMaxWidth"] = AppConstants.BatchDialogMaxWidth;
        Resources["ContentDialogMaxHeight"] = Math.Min(AppConstants.BatchDialogMaxHeight, Math.Max(360, xamlRoot.Size.Height - 24));
        RootGrid.MinWidth = AppConstants.BatchDialogMinWidth;
        ListContainerGrid.MinHeight = Math.Min(AppConstants.BatchDialogListMinHeight, Math.Max(140, xamlRoot.Size.Height - 280));
        UpdateGroupListMaxHeights();
        SizeChanged += OnDialogSizeChanged;

        var selectionMode = configService.Config.ExplorerStyleMultiSelect
            ? ListViewSelectionMode.Extended
            : ListViewSelectionMode.Multiple;
        DuplicateListView.SelectionMode = selectionMode;
        NewListView.SelectionMode = selectionMode;
        ViewModel.SelectionSynced += OnViewModelSelectionSynced;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        Title = ViewModel.IsBatchRenameMode
            ? Localization.Get("BatchRename_Title")
            : Localization.Get("BatchImport_Title");
        if (ViewModel.IsBatchRenameMode)
            DupGroupTitleText.Text = Localization.Get("BatchRename_GroupTitle");
        PrimaryButtonText = Localization.Get("BatchImport_Confirm");
        CloseButtonText = Localization.Get("Dialog_Cancel");
        ConfirmNewCategoryButton.Content = Localization.Get("Dialog_OK");
        XamlRoot = xamlRoot;
        RequestedTheme = DialogHelper.DialogTheme;

        if (_prepareWork != null)
        {
            ViewModel.IsPreparing = true;
            IsPrimaryButtonEnabled = false;
        }

        Opened += OnDialogOpened;
        Closing += (_, _) => _previewHelper.Hide();
        Closed += (_, _) =>
        {
            SizeChanged -= OnDialogSizeChanged;
            ViewModel.SelectionSynced -= OnViewModelSelectionSynced;
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _ocrCts.Cancel();
            _ocrCts.Dispose();
            _previewHelper.Dispose();
        };
    }

    private static Stretch ToStretch(ImageStretchMode mode) => mode switch
    {
        ImageStretchMode.None => Stretch.None,
        ImageStretchMode.Fill => Stretch.Fill,
        ImageStretchMode.Uniform => Stretch.Uniform,
        _ => Stretch.UniformToFill
    };

    private async void OnDialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        _suppressComboApply = false;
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
                IsPrimaryButtonEnabled = (ViewModel.DuplicateItems.Count + ViewModel.NewItems.Count) > 0;
            }
        }

        OnViewModelSelectionSynced();
        if (_autoRunOcr)
            _ = ViewModel.RunBatchOcrAsync(ViewModel.GetCheckedEditableItems(), _ocrCts.Token);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BatchImportViewModel.HasDuplicateItems)
            or nameof(BatchImportViewModel.HasNewItems)
            or nameof(BatchImportViewModel.IsDuplicateGroupExpanded)
            or nameof(BatchImportViewModel.IsNewGroupExpanded))
        {
            UpdateGroupListMaxHeights();
        }
    }

    private void OnDialogSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateGroupListMaxHeights();

    private void UpdateGroupListMaxHeights()
    {
        bool dupVisible = ViewModel.HasDuplicateItems && ViewModel.IsDuplicateGroupExpanded;
        bool newVisible = ViewModel.HasNewItems && ViewModel.IsNewGroupExpanded;
        double headerOverhead = (dupVisible && newVisible) ? 390 : 320;
        double windowBudget = XamlRoot != null
            ? Math.Max(140, XamlRoot.Size.Height - headerOverhead)
            : AppConstants.BatchDialogListMaxHeight - 80;
        double totalMax = Math.Min(AppConstants.BatchDialogListMaxHeight - 80, windowBudget);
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
            Logger.Log($"[BatchImport] 粘贴标题失败: {ex.Message}");
        }
    }
}
