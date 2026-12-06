using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace MemeManager.Views;

public sealed record ImagePreviewRequest(
    FrameworkElement Anchor,
    ImageSource Source,
    string? Title = null,
    IReadOnlyList<MatchHighlightSpan>? TitleHighlights = null,
    string? LogTitle = null,
    string? SourcePath = null,
    (double Width, double Height)? NaturalSize = null,
    (double Width, double Height)? OutputSize = null);

public sealed partial class ImagePreviewPopup : UserControl
{
    private const double PreviewMoveThreshold = 3;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private ConfigService? _configService;
    private Placement _preferredPlacement = Placement.Above;
    private string _logPrefix = "[预览]";
    private bool _fadingOut;
    private string _fadeOutReason = "";
    private Point _lastPointerPos;
    private bool _suppressNextMove;
    private bool _disposed;

    private FrameworkElement? _pendingAnchor;
    private Func<ImagePreviewRequest?>? _pendingBuilder;
    private ImagePreviewRequest? _activeRequest;

    private Storyboard PreviewFadeInStoryboard => (Storyboard)Resources["PreviewFadeInStoryboard"];
    private Storyboard PreviewFadeOutStoryboard => (Storyboard)Resources["PreviewFadeOutStoryboard"];

    public bool IsOpen => PreviewPopup.IsOpen;
    public bool IsFadingOut => _fadingOut;

    public ImagePreviewPopup()
    {
        InitializeComponent();
        _timer.Tick += Timer_Tick;
    }

    public void Configure(
        ConfigService configService,
        Placement preferredPlacement = Placement.Above,
        string logPrefix = "[预览]")
    {
        _configService = configService;
        _preferredPlacement = preferredPlacement;
        _logPrefix = logPrefix;
        ApplyDelayFromConfig();
    }

    public void ApplyDelayFromConfig()
    {
        try
        {
            var cfg = _configService?.Config;
            int ms = cfg?.PreviewDelayMs > 0 ? cfg.PreviewDelayMs : 400;
            _timer.Interval = TimeSpan.FromMilliseconds(ms);
        }
        catch { }
    }

    public void RequestShow(
        FrameworkElement anchor,
        Point windowPointerPos,
        Func<ImagePreviewRequest?> buildRequest,
        bool immediateIfOpen = true)
    {
        if (_disposed) return;

        _lastPointerPos = windowPointerPos;

        if (immediateIfOpen && PreviewPopup.IsOpen && !_fadingOut)
        {
            var req = buildRequest();
            if (req != null)
                ShowRequest(req);
            return;
        }

        _pendingAnchor = anchor;
        _pendingBuilder = buildRequest;
        _timer.Stop();
        _timer.Start();
    }

    public void OnAnchorPointerExited()
    {
        _timer.Stop();
        _pendingAnchor = null;
        _pendingBuilder = null;
        Hide(reason: "PointerExited");
    }

    public void OnContainerPointerMoved(Point windowPointerPos)
    {
        if (!PreviewPopup.IsOpen) return;

        double dx = windowPointerPos.X - _lastPointerPos.X;
        double dy = windowPointerPos.Y - _lastPointerPos.Y;
        _lastPointerPos = windowPointerPos;

        if (_suppressNextMove)
        {
            _suppressNextMove = false;
            Logger.Log($"{_logPrefix} PointerMoved 忽略(打开后抖动) pos=({windowPointerPos.X:F0},{windowPointerPos.Y:F0})");
            return;
        }

        if (dx * dx + dy * dy > PreviewMoveThreshold * PreviewMoveThreshold)
        {
            Logger.Log($"{_logPrefix} PointerMoved 关闭 (dx={dx:F1}, dy={dy:F1}) pos=({windowPointerPos.X:F0},{windowPointerPos.Y:F0})");
            Hide(reason: "PointerMoved");
        }
    }

    public void Hide(bool immediate = false, string reason = "")
    {
        _timer.Stop();
        _pendingAnchor = null;
        _pendingBuilder = null;

        if (!PreviewPopup.IsOpen)
        {
            _fadingOut = false;
            _activeRequest = null;
            return;
        }

        if (immediate || App.MainWindow.IsClosing)
        {
            PreviewPopup.IsOpen = false;
            PreviewImage.Source = null;
            _activeRequest = null;
            _fadingOut = false;
            _suppressNextMove = false;
            Logger.Log($"{_logPrefix} 浮窗已关闭 (来源=immediate{reason})");
            return;
        }

        if (_fadingOut) return;
        _fadingOut = true;

        if (PreviewBorder != null)
        {
            try
            {
                PreviewFadeInStoryboard.Stop();
                PreviewFadeOutStoryboard.Stop();
                _fadeOutReason = reason;
                PreviewFadeOutStoryboard.Begin();
                return;
            }
            catch (Exception ex)
            {
                Logger.Log($"{_logPrefix} 淡出动画失败，直接关闭: {ex}");
            }
        }

        PreviewPopup.IsOpen = false;
        PreviewImage.Source = null;
        _activeRequest = null;
        _fadingOut = false;
        Logger.Log($"{_logPrefix} 浮窗已关闭 (来源=direct{reason})");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Tick -= Timer_Tick;
        Hide(immediate: true, reason: "Dispose");
    }

    private void Timer_Tick(object? sender, object e)
    {
        _timer.Stop();
        if (_disposed || _pendingAnchor is not { XamlRoot: not null } || _pendingBuilder == null)
            return;
        if (App.MainWindow.IsClosing || !App.MainWindow.IsAppVisible)
            return;

        var req = _pendingBuilder();
        _pendingAnchor = null;
        _pendingBuilder = null;
        if (req == null) return;

        Logger.Log($"{_logPrefix} TimerTick -> Show (pending={req.LogTitle ?? req.Title ?? "image"})");
        ShowRequest(req);
    }

    private void ShowRequest(ImagePreviewRequest req)
    {
        _activeRequest = req;

        var cfg = _configService?.Config;
        double maxW = cfg is { PreviewMaxWidth: > 0 } ? cfg.PreviewMaxWidth : AppConstants.PreviewMaxWidth;
        double maxH = cfg is { PreviewMaxHeight: > 0 } ? cfg.PreviewMaxHeight : AppConstants.PreviewMaxHeight;
        PreviewImage.MaxWidth = maxW;
        PreviewImage.MaxHeight = maxH;

        if (string.IsNullOrWhiteSpace(req.Title))
        {
            PreviewTitle.Visibility = Visibility.Collapsed;
            PreviewTitle.Text = string.Empty;
        }
        else
        {
            PreviewTitle.Visibility = Visibility.Visible;
            TextHighlightHelper.Apply(PreviewTitle, req.Title, req.TitleHighlights);
        }

        PreviewBorder.RequestedTheme = DialogHelper.DialogTheme;
        if (req.Anchor.XamlRoot != null && PreviewPopup.XamlRoot != req.Anchor.XamlRoot)
            PreviewPopup.XamlRoot = req.Anchor.XamlRoot;

        bool alreadyDecoded = req.Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 };
        if (!alreadyDecoded)
            PreviewBorder.Opacity = 0;

        PreviewImage.Source = req.Source;
        PreviewPopup.IsOpen = true;
        _suppressNextMove = true;

        if (alreadyDecoded)
        {
            PositionAndFadeIn(req);
        }
    }

    private void PreviewImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        if (_disposed || !PreviewPopup.IsOpen || _activeRequest == null)
            return;
        PositionAndFadeIn(_activeRequest);
    }

    private void PositionAndFadeIn(ImagePreviewRequest req)
    {
        if (req.Anchor.XamlRoot == null) return;

        var anchorRect = GetElementWindowRect(req.Anchor);
        var workArea = App.MainWindow.GetWorkAreaInWindowCoords();
        double horizontalChrome = PreviewBorder.Padding.Left + PreviewBorder.Padding.Right
            + PreviewBorder.BorderThickness.Left + PreviewBorder.BorderThickness.Right;
        double verticalChrome = PreviewBorder.Padding.Top + PreviewBorder.Padding.Bottom
            + PreviewBorder.BorderThickness.Top + PreviewBorder.BorderThickness.Bottom;
        double availableWidth = Math.Max(1, workArea.Width - horizontalChrome);
        double availableHeight = Math.Max(1, workArea.Height - verticalChrome);
        double titleHeight = 0;

        if (PreviewTitle.Visibility == Visibility.Visible)
        {
            PreviewTitle.MaxWidth = Math.Min(600, availableWidth);
            PreviewTitle.Measure(new Size(PreviewTitle.MaxWidth, double.PositiveInfinity));
            titleHeight = PreviewTitle.DesiredSize.Height + 6;
        }

        PreviewImage.MaxWidth = Math.Min(PreviewImage.MaxWidth, availableWidth);
        PreviewImage.MaxHeight = Math.Min(PreviewImage.MaxHeight, Math.Max(1, availableHeight - titleHeight));
        PreviewBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double pw = PreviewBorder.DesiredSize.Width;
        double ph = PreviewBorder.DesiredSize.Height;

        var (x, y, placement) = PopupPlacementHelper.PlacePopup(
            anchorRect, pw, ph, workArea, _preferredPlacement);

        PreviewPopup.HorizontalOffset = x;
        PreviewPopup.VerticalOffset = y;

        var title = req.LogTitle ?? req.Title ?? string.Empty;
        var (nw, nh) = req.NaturalSize
            ?? (!string.IsNullOrWhiteSpace(req.SourcePath) ? ReadNativePixelSize(req.SourcePath) : (0, 0));
        var (ow, oh) = req.OutputSize
            ?? (req.Source is BitmapSource bmp ? (bmp.PixelWidth, bmp.PixelHeight) : (0, 0));
        Logger.Log($"{_logPrefix} 显示: 标题={title} | 原图={nw:F0}x{nh:F0} | 实际输出图={ow:F0}x{oh:F0} | " +
                   $"浮窗={pw:F0}x{ph:F0} | 坐标=({x:F0},{y:F0}) | 方位={placement}");

        FadeIn();
    }

    public static (double Width, double Height) ReadNativePixelSize(string filePath)
    {
        try
        {
            using var stream = File.OpenRead(filePath);
            var decoder = Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream.AsRandomAccessStream()).AsTask().Result;
            return (decoder.PixelWidth, decoder.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    private void FadeIn()
    {
        _fadingOut = false;
        if (PreviewBorder == null) return;

        try
        {
            PreviewFadeOutStoryboard.Stop();
            PreviewFadeInStoryboard.Stop();
            PreviewFadeInStoryboard.Begin();
        }
        catch (Exception ex)
        {
            Logger.Log($"{_logPrefix} 淡入动画失败，直接显示: {ex}");
            PreviewBorder.Opacity = 1;
        }
    }

    private void PreviewFadeOutStoryboard_Completed(object? sender, object e)
    {
        if (!_fadingOut) return;
        _fadingOut = false;
        PreviewPopup.IsOpen = false;
        PreviewImage.Source = null;
        _activeRequest = null;
        Logger.Log($"{_logPrefix} 浮窗已关闭 (来源=fadeout{_fadeOutReason})");
    }

    private static Rect GetElementWindowRect(FrameworkElement element)
    {
        try
        {
            var transform = element.TransformToVisual(null);
            return transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        }
        catch
        {
            return new Rect(0, 0, element.ActualWidth, element.ActualHeight);
        }
    }
}
