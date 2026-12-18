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

public sealed partial class BatchMemeListView : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(object),
        typeof(BatchMemeListView),
        new PropertyMetadata(null, (d, e) => ((BatchMemeListView)d).ItemListView.ItemsSource = e.NewValue));

    public static readonly DependencyProperty ListMaxHeightProperty = DependencyProperty.Register(
        nameof(ListMaxHeight),
        typeof(double),
        typeof(BatchMemeListView),
        new PropertyMetadata(360d, (d, e) => ((BatchMemeListView)d).ItemListView.MaxHeight = (double)e.NewValue));

    private ConfigService? _configService;
    private ImagePreviewPopup? _previewPopup;
    private Stretch _thumbnailStretch = Stretch.UniformToFill;

    public object? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public double ListMaxHeight
    {
        get => (double)GetValue(ListMaxHeightProperty);
        set => SetValue(ListMaxHeightProperty, value);
    }

    public ListView InnerListView => ItemListView;

    public event Action<BatchImportItemViewModel>? ItemOcrRequested;
    public event Action<BatchImportItemViewModel>? ItemRemoved;
    public event SelectionChangedEventHandler? ListSelectionChanged;

    public BatchMemeListView()
    {
        Resources["CategoryDropDownMaxHeight"] = AppConstants.CategoryMenuMaxHeight;
        Resources["CategoryComboTextMaxWidth"] = Math.Max(40, AppConstants.DefaultCategoryWidth - 28);
        InitializeComponent();
        ItemListView.MaxHeight = ListMaxHeight;
    }

    public void Configure(
        ConfigService configService,
        ImagePreviewPopup? previewPopup,
        ListViewSelectionMode selectionMode)
    {
        _configService = configService;
        _previewPopup = previewPopup;
        _thumbnailStretch = ImageStretchModeHelper.Parse(configService.Config.ImageStretch) switch
        {
            ImageStretchMode.None => Stretch.None,
            ImageStretchMode.Fill => Stretch.Fill,
            ImageStretchMode.Uniform => Stretch.Uniform,
            _ => Stretch.UniformToFill
        };
        ItemListView.SelectionMode = selectionMode;
    }

    private void ItemListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => ListSelectionChanged?.Invoke(sender, e);

    private void ItemOcr_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item })
            ItemOcrRequested?.Invoke(item);
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        _previewPopup?.Hide(immediate: true, reason: "RemoveItem");
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item })
            ItemRemoved?.Invoke(item);
    }

    private void Thumb_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender is not Border { Child: Image img }) return;

        if (args.NewValue is not BatchImportItemViewModel item || string.IsNullOrWhiteSpace(item.SourcePath))
        {
            img.Source = null;
            return;
        }

        img.Stretch = _thumbnailStretch;
        img.Source = File.Exists(item.SourcePath)
            ? new BitmapImage(new Uri(item.SourcePath)) { DecodePixelWidth = 96 }
            : null;
    }

    private void Thumb_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_previewPopup == null || _configService == null) return;
        if (sender is FrameworkElement { DataContext: BatchImportItemViewModel item } anchor &&
            !string.IsNullOrWhiteSpace(item.SourcePath))
        {
            var pos = e.GetCurrentPoint(null).Position;
            var cfg = _configService.Config;
            double maxW = cfg.PreviewMaxWidth > 0 ? cfg.PreviewMaxWidth : AppConstants.PreviewMaxWidth;
            double maxH = cfg.PreviewMaxHeight > 0 ? cfg.PreviewMaxHeight : AppConstants.PreviewMaxHeight;
            _previewPopup.RequestShow(anchor, pos, () =>
            {
                if (!File.Exists(item.SourcePath)) return null;
                var (nw, nh) = ImagePreviewPopup.ReadNativePixelSize(item.SourcePath);
                var bmp = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache };
                if (nw > maxW || nh > maxH)
                {
                    var (w, h) = Utils.FitWithin(nw, nh, maxW, maxH);
                    if (w >= h) bmp.DecodePixelWidth = (int)Math.Round(w);
                    else bmp.DecodePixelHeight = (int)Math.Round(h);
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

    private void Thumb_PointerMoved(object sender, PointerRoutedEventArgs e)
        => _previewPopup?.OnContainerPointerMoved(e.GetCurrentPoint(null).Position);

    private void Thumb_PointerExited(object sender, PointerRoutedEventArgs e)
        => _previewPopup?.OnAnchorPointerExited();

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
            Logger.Log($"[BatchMemeListView] 粘贴标题失败: {ex.Message}");
        }
    }

    private void ItemRow_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        DependencyObject? node = args.OriginalSource as DependencyObject;
        while (node != null && !ReferenceEquals(node, sender))
        {
            if (node is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase
                or TextBox
                or ComboBox
                or ListViewItem
                or Microsoft.UI.Xaml.Controls.Primitives.ScrollBar)
            {
                args.Handled = true;
                return;
            }
            node = VisualTreeHelper.GetParent(node);
        }
    }
}
