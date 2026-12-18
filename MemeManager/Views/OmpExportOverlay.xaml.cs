using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MemeManager.Views;

public sealed partial class OmpExportOverlay : UserControl, IBatchOverlay
{
    private readonly ConfigService _configService;
    private readonly Stretch _thumbnailStretch;
    private readonly CancellationTokenSource _ocrCts = new();

    public OmpExportViewModel ViewModel { get; }
    public bool IsClosing => Shell.IsClosing;

    public OmpExportOverlay(OmpExportViewModel viewModel, ConfigService configService)
    {
        ViewModel = viewModel;
        _configService = configService;
        _thumbnailStretch = ImageStretchModeHelper.Parse(configService.Config.ImageStretch) switch
        {
            ImageStretchMode.None => Stretch.None,
            ImageStretchMode.Fill => Stretch.Fill,
            ImageStretchMode.Uniform => Stretch.Uniform,
            _ => Stretch.UniformToFill
        };

        InitializeComponent();
        PreviewPopupControl.Configure(configService, Placement.Right, "[OMP导出预览]");

        Shell.Configure(
            viewModel.IsFullBackupMode
                ? Localization.Get("OmpFullBackup_Title")
                : Localization.Get("OmpExport_Title"),
            Localization.Get("OmpExport_Confirm"),
            Localization.Get("Dialog_Cancel"));

        Shell.HostHeightChanged += hostH =>
        {
            GroupsScrollViewer.MaxHeight = Math.Max(220, hostH - 260);
        };
        Shell.ClosingRequested += () =>
        {
            PreviewPopupControl.Hide(immediate: true, reason: "Closing");
            PreviewPopupControl.Dispose();
            _ocrCts.Cancel();
            _ocrCts.Dispose();
        };
    }

    public async Task<bool> ShowAsync(Panel hostContainer)
    {
        hostContainer.Children.Add(this);
        try
        {
            return await Shell.ShowAsync(hostContainer);
        }
        finally
        {
            hostContainer.Children.Remove(this);
        }
    }

    public void Dismiss() => Shell.Dismiss();

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
        => ViewModel.RemoveSelectedItems();

    private void OcrSelected_Click(object sender, RoutedEventArgs e)
        => _ = ViewModel.RunOcrForSelectedAsync(_ocrCts.Token);

    private void OcrGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OmpExportCategoryGroup group })
            _ = ViewModel.RunOcrForGroupAsync(group, _ocrCts.Token);
    }

    private void OcrItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OmpExportItemViewModel item })
            _ = ViewModel.RunOcrForItemAsync(item, _ocrCts.Token);
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OmpExportItemViewModel item })
            ViewModel.RemoveItem(item);
    }

    private void Thumbnail_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image img || img.Tag is not string path || string.IsNullOrEmpty(path))
            return;

        img.Stretch = _thumbnailStretch;
        if (File.Exists(path))
        {
            img.Source = new BitmapImage(new Uri(path)) { DecodePixelWidth = 96 };
        }
        else
        {
            img.Source = null;
        }
    }

    private void Thumbnail_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement anchor && anchor.Tag is string path && !string.IsNullOrEmpty(path))
        {
            var pos = e.GetCurrentPoint(null).Position;
            var cfg = _configService.Config;
            double maxW = cfg.PreviewMaxWidth > 0 ? cfg.PreviewMaxWidth : AppConstants.PreviewMaxWidth;
            double maxH = cfg.PreviewMaxHeight > 0 ? cfg.PreviewMaxHeight : AppConstants.PreviewMaxHeight;
            PreviewPopupControl.RequestShow(anchor, pos, () =>
            {
                if (!File.Exists(path)) return null;
                var (nw, nh) = ImagePreviewPopup.ReadNativePixelSize(path);
                var bmp = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache };
                if (nw > maxW || nh > maxH)
                {
                    var (w, h) = Utils.FitWithin(nw, nh, maxW, maxH);
                    if (w >= h) bmp.DecodePixelWidth = (int)Math.Round(w);
                    else bmp.DecodePixelHeight = (int)Math.Round(h);
                }
                bmp.UriSource = new Uri(path);
                return new ImagePreviewRequest(anchor, bmp, Title: null, LogTitle: Path.GetFileName(path), SourcePath: path, NaturalSize: (nw, nh));
            });
        }
    }

    private void Thumbnail_PointerExited(object sender, PointerRoutedEventArgs e)
        => PreviewPopupControl.OnAnchorPointerExited();
}
