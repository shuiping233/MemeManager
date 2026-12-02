using MemeManager.Infrastructure;
using MemeManager.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace MemeManager.Views;

/// <summary>
/// 可复用的图片悬停放大预览浮窗辅助类（遵循 AppConfig 的 PreviewDelayMs / PreviewMaxWidth / PreviewMaxHeight）。
/// </summary>
public sealed class ImagePreviewPopupHelper : IDisposable
{
    private const double MoveThreshold = 3;

    private readonly ConfigService _configService;
    private readonly Func<Rect>? _getWorkArea;
    private readonly DispatcherTimer _timer = new();
    private readonly Popup _popup = new() { IsHitTestVisible = false, ShouldConstrainToRootBounds = false };
    private readonly Border _border;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };

    private FrameworkElement? _pendingAnchor;
    private string? _pendingPath;
    private Point _lastPointerPos;
    private bool _suppressNextMove;
    private bool _disposed;

    public ImagePreviewPopupHelper(ConfigService configService, Func<Rect>? getWorkArea = null)
    {
        _configService = configService;
        _getWorkArea = getWorkArea;
        int delayMs = configService.Config.PreviewDelayMs > 0 ? configService.Config.PreviewDelayMs : 400;
        _timer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _timer.Tick += OnTimerTick;

        _border = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            BorderThickness = new Thickness(1),
            Child = _image,
        };
        if (Application.Current?.Resources is { } res)
        {
            if (res.TryGetValue("AcrylicInAppFillColorDefaultBrush", out var bg) && bg is Brush bgBrush)
                _border.Background = bgBrush;
            else if (res.TryGetValue("SolidBackgroundFillColorBaseBrush", out var sbg) && sbg is Brush sbgBrush)
                _border.Background = sbgBrush;
            if (res.TryGetValue("CardStrokeColorDefaultBrush", out var bd) && bd is Brush bdBrush)
                _border.BorderBrush = bdBrush;
        }
        _popup.Child = _border;
    }

    public void OnAnchorPointerEntered(FrameworkElement anchor, string? imagePath, PointerRoutedEventArgs e)
    {
        if (_disposed || string.IsNullOrWhiteSpace(imagePath)) return;
        _lastPointerPos = e.GetCurrentPoint(null).Position;
        _pendingAnchor = anchor;
        _pendingPath = imagePath;
        _timer.Stop();
        _timer.Start();
    }

    public void OnAnchorPointerMoved(PointerRoutedEventArgs e)
    {
        if (_disposed) return;
        var pos = e.GetCurrentPoint(null).Position;
        if (_suppressNextMove)
        {
            _suppressNextMove = false;
            _lastPointerPos = pos;
            return;
        }
        if (Math.Abs(pos.X - _lastPointerPos.X) > MoveThreshold ||
            Math.Abs(pos.Y - _lastPointerPos.Y) > MoveThreshold)
        {
            _lastPointerPos = pos;
            Hide();
            if (_pendingAnchor != null && !string.IsNullOrWhiteSpace(_pendingPath))
            {
                _timer.Stop();
                _timer.Start();
            }
        }
    }

    public void OnAnchorPointerExited()
    {
        _pendingAnchor = null;
        _pendingPath = null;
        Hide();
    }

    public void Hide()
    {
        _timer.Stop();
        _suppressNextMove = false;
        if (_popup.IsOpen)
            _popup.IsOpen = false;
        _image.Source = null;
    }

    private void OnTimerTick(object? sender, object e)
    {
        _timer.Stop();
        if (_disposed || _pendingAnchor is not { XamlRoot: not null } anchor || string.IsNullOrWhiteSpace(_pendingPath))
            return;
        if (!File.Exists(_pendingPath)) return;

        var cfg = _configService.Config;
        double maxW = cfg.PreviewMaxWidth > 0 ? cfg.PreviewMaxWidth : AppConstants.PreviewMaxWidth;
        double maxH = cfg.PreviewMaxHeight > 0 ? cfg.PreviewMaxHeight : AppConstants.PreviewMaxHeight;

        _image.MaxWidth = maxW;
        _image.MaxHeight = maxH;
        _image.Source = new BitmapImage(new Uri(_pendingPath))
        {
            DecodePixelWidth = (int)maxW,
            CreateOptions = BitmapCreateOptions.IgnoreImageCache
        };

        _popup.XamlRoot = anchor.XamlRoot;
        _border.RequestedTheme = DialogHelper.DialogTheme;
        _border.Measure(new Size(maxW + 16, maxH + 16));
        var desired = _border.DesiredSize;
        double popW = Math.Max(120, Math.Min(desired.Width > 0 ? desired.Width : maxW, maxW + 16));
        double popH = Math.Max(120, Math.Min(desired.Height > 0 ? desired.Height : maxH, maxH + 16));

        var anchorBounds = anchor.TransformToVisual(null).TransformBounds(new Rect(0, 0, anchor.ActualWidth, anchor.ActualHeight));
        var workArea = _getWorkArea?.Invoke() ?? App.MainWindow.GetWorkAreaInWindowCoords();
        var (x, y, _) = PopupPlacementHelper.PlacePopup(anchorBounds, popW, popH, workArea, Placement.Right);

        _popup.HorizontalOffset = x;
        _popup.VerticalOffset = y;
        _suppressNextMove = true;
        _popup.IsOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Tick -= OnTimerTick;
        Hide();
        _pendingAnchor = null;
        _pendingPath = null;
    }
}
