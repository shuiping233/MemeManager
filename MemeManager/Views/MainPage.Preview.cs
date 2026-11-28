using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    // ---------- 悬停放大预览（Popup）----------

    // 悬停放大预览：延迟定时器 + 当前待显示项
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    // 淡入/淡出动画定义在 MainPage.xaml 的 PreviewFadeInStoryboard / PreviewFadeOutStoryboard，
    // 时长也在那里调；不在代码里构造 Storyboard（原因见 XAML 注释）。

    // 浮窗是否正在淡出中（淡出动画结束前不真正关闭，便于快速划过时复用）
    private bool _previewFadingOut;
    private string _previewFadeOutReason = "";

    // 上次鼠标在窗口内的位置（DIP）。用于过滤“静止时 WinUI 仍产生的 PointerMoved 抖动”，
    // 只有鼠标真正移动超过阈值才关闭预览（避免鼠标没动却反复开关）。
    private Point _lastPointerPos;
    private const double PreviewMoveThreshold = 3;
    // 浮窗刚打开时紧跟的一次 PointerMoved（同位置抖动）忽略，避免误关
    private bool _suppressNextMove;

    private Storyboard PreviewFadeInStoryboard => (Storyboard)Resources["PreviewFadeInStoryboard"];
    private Storyboard PreviewFadeOutStoryboard => (Storyboard)Resources["PreviewFadeOutStoryboard"];

    // 从配置应用悬停预览触发延时（配置缺失时用默认 400ms）
    public void ApplyPreviewDelayFromConfig()
    {
        try
        {
            var cfg = ConfigService.Config;
            int ms = cfg?.PreviewDelayMs > 0 ? cfg.PreviewDelayMs : 400;
            _previewTimer.Interval = TimeSpan.FromMilliseconds(ms);
        }
        catch { }
    }

    private void HidePreviewPopup(bool immediate = false, string reason = "")
    {
        _previewTimer.Stop();
        ViewModel.PendingPreviewVm = null;
        ViewModel.PendingPreviewAnchor = null;

        if (!PreviewPopup.IsOpen)
        {
            _previewFadingOut = false;
            return;
        }

        // 窗口隐藏/销毁等场景直接关闭，不做淡出
        if (immediate || App.MainWindow.IsClosing)
        {
            PreviewPopup.IsOpen = false;
            // 断开预览图源：Popup 子树一直存活于可视化树，不清空会导致
            // 高分辨率预览纹理常驻（与列表重建模式无关的独立泄漏路径）。
            PreviewImage.Source = null;
            _previewFadingOut = false;
            _suppressNextMove = false;
            Log($"[预览] 浮窗已关闭 (来源=immediate{reason})");
            return;
        }

        // 已在淡出则忽略重复请求
        if (_previewFadingOut) return;
        _previewFadingOut = true;

        if (PreviewBorder != null)
        {
            try
            {
                PreviewFadeInStoryboard.Stop();
                PreviewFadeOutStoryboard.Stop();
                _previewFadeOutReason = reason;
                PreviewFadeOutStoryboard.Begin();
                return;
            }
            catch (Exception ex)
            {
                // 动画只是装饰，失败不能拖垮 UI：退化为直接关闭
                Log($"[预览] 淡出动画失败，直接关闭: {ex}");
            }
        }

        PreviewPopup.IsOpen = false;
        PreviewImage.Source = null;
        _previewFadingOut = false;
        Log($"[预览] 浮窗已关闭 (来源=direct{reason})");
    }

    private void PreviewFadeOutStoryboard_Completed(object? sender, object e)
    {
        // 淡出期间若又被重新显示（_previewFadingOut 被置 false），则不关闭
        if (!_previewFadingOut) return;
        _previewFadingOut = false;
        PreviewPopup.IsOpen = false;
        PreviewImage.Source = null;
        Log($"[预览] 浮窗已关闭 (来源=fadeout{_previewFadeOutReason})");
    }

    private void MemeItem_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        // 编辑模式 / 窗口隐藏 / 正在拖拽（内部拖出·重排）时不显示预览：
        // 避免遮挡鼠标，并杜绝拖拽会话与预览浮窗异步回调在 native 层交错访问可视化树。
        if (ViewModel.EditMode || !App.MainWindow.IsAppVisible || App.MainWindow.IsClosing || ViewModel.DraggingMemes != null) return;
        // 文件选择器打开期间不弹预览浮窗（避免对话框抢焦点后误触发）
        if (App.MainWindow.IsFilePickerOpen) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not MemeViewModel vm) return;

        _lastPointerPos = e.GetCurrentPoint(RootGrid).Position;

        // 若浮窗已开（且未在淡出），直接切换内容/位置并淡入，无需再等延时
        if (PreviewPopup.IsOpen && !_previewFadingOut)
        {
            ShowPreviewPopup(vm, fe);
        }
        else
        {
            ViewModel.PendingPreviewVm = vm;
            ViewModel.PendingPreviewAnchor = fe;
            _previewTimer.Start();
        }
    }

    private void MemeItem_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _previewTimer.Stop();
        ViewModel.PendingPreviewVm = null;
        ViewModel.PendingPreviewAnchor = null;
        // 鼠标离开表情项即关闭预览（移动即取消，不依赖命中测试）
        HidePreviewPopup(reason: "PointerExited");
    }

    // 鼠标在窗口内移动：预览只是临时提示，鼠标真正移动（超过阈值）即取消。
    // 用距离阈值过滤“静止时 WinUI 仍会派发的 PointerMoved 抖动”，避免没动却开关。
    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!PreviewPopup.IsOpen) return;

        var pt = e.GetCurrentPoint(RootGrid).Position;
        double dx = pt.X - _lastPointerPos.X;
        double dy = pt.Y - _lastPointerPos.Y;
        _lastPointerPos = pt;

        // 忽略浮窗刚打开后那次同位置抖动
        if (_suppressNextMove)
        {
            _suppressNextMove = false;
            Log($"[预览] PointerMoved 忽略(打开后抖动) pos=({pt.X:F0},{pt.Y:F0})");
            return;
        }

        if (dx * dx + dy * dy > PreviewMoveThreshold * PreviewMoveThreshold)
        {
            Log($"[预览] PointerMoved 关闭 (dx={dx:F1}, dy={dy:F1}) pos=({pt.X:F0},{pt.Y:F0})");
            HidePreviewPopup(reason: "PointerMoved");
        }
    }

    private void PreviewTimer_Tick(object? sender, object e)
    {
        Log($"[预览] TimerTick -> Show (pending={ViewModel.PendingPreviewVm?.Title})");
        _previewTimer.Stop();
        if (ViewModel.PendingPreviewVm == null || ViewModel.PendingPreviewAnchor == null) return;
        if (App.MainWindow.IsClosing || !App.MainWindow.IsAppVisible) return;

        ShowPreviewPopup(ViewModel.PendingPreviewVm, ViewModel.PendingPreviewAnchor);
    }

    private void ShowPreviewPopup(MemeViewModel vm, FrameworkElement anchor)
    {
        RenderPreviewTitle(vm.Title, ViewModel.GetTitleHighlights(vm.Hash));

        // 先把 Image 源设好，待布局完成后量取尺寸再定位
        PreviewImage.Source = vm.PreviewSource;

        // 锚点矩形（窗口坐标 DIP）
        var anchorRect = GetElementWindowRect(anchor);

        // 先打开以便 Measure 出内容真实尺寸
        PreviewPopup.IsOpen = true;

        // 标记：忽略浮窗刚打开后紧跟的一次 PointerMoved（同位置抖动），
        // 该次移动不做关闭判定，避免“鼠标没动却立即关闭”。
        _suppressNextMove = true;

        if (PreviewPopup.Child is FrameworkElement child)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double pw = child.DesiredSize.Width;
            double ph = child.DesiredSize.Height;

            var workArea = App.MainWindow.GetWorkAreaInWindowCoords();
            var (x, y, placement) = PopupPlacementHelper.PlacePopup(
                anchorRect, pw, ph, workArea, Placement.Above);

            PreviewPopup.HorizontalOffset = x;
            PreviewPopup.VerticalOffset = y;

            var (nw, nh) = vm.GetPreviewNaturalSize();
            var (ow, oh) = vm.GetPreviewOutputSize();
            Log($"[预览] 显示: 标题={vm.Title} | 原图={nw}x{nh} | 实际输出图={ow}x{oh} | " +
                $"浮窗={pw:F0}x{ph:F0} | 坐标=({x:F0},{y:F0}) | 方位={placement}");
        }

        // 取消可能正在进行的淡出并重新淡入（快速划过多个表情时复用同一浮窗）
        FadeInPreview();
    }

    // 浮窗淡入：取消淡出状态，从 0→1 渐显
    private void FadeInPreview()
    {
        _previewFadingOut = false;
        if (PreviewBorder == null) return;

        try
        {
            PreviewFadeOutStoryboard.Stop();
            PreviewFadeInStoryboard.Stop();
            PreviewFadeInStoryboard.Begin();
        }
        catch (Exception ex)
        {
            // 动画只是装饰，失败不能拖垮 UI：退化为直接显示
            Log($"[预览] 淡入动画失败，直接显示: {ex}");
            PreviewBorder.Opacity = 1;
        }
    }

    private void RenderPreviewTitle(string title, IReadOnlyList<MatchHighlightSpan> highlights)
    {
        PreviewTitle.Inlines.Clear();
        if (string.IsNullOrEmpty(title) || highlights.Count == 0)
        {
            PreviewTitle.Text = title;
            return;
        }

        var accentBrush = ResolvePreviewAccentBrush();
        int pos = 0;
        foreach (var span in highlights)
        {
            int start = Math.Clamp(span.Start, pos, title.Length);
            int end = Math.Clamp(span.Start + span.Length, start, title.Length);

            if (start > pos)
                PreviewTitle.Inlines.Add(new Run { Text = title[pos..start] });

            if (end > start)
            {
                PreviewTitle.Inlines.Add(new Run
                {
                    Text = title[start..end],
                    Foreground = accentBrush,
                    FontWeight = FontWeights.Bold
                });
            }

            pos = end;
        }

        if (pos < title.Length)
            PreviewTitle.Inlines.Add(new Run { Text = title[pos..] });
    }

    private Brush ResolvePreviewAccentBrush()
    {
        string themeKey = PreviewTitle.ActualTheme == ElementTheme.Dark ? "Dark" : "Light";
        if (Application.Current?.Resources.ThemeDictionaries.TryGetValue(themeKey, out var dictObj) == true
            && dictObj is ResourceDictionary dict
            && dict.TryGetValue("AccentTextFillColorPrimaryBrush", out var brushObj)
            && brushObj is Brush themedBrush)
        {
            return themedBrush;
        }

        string accentColorKey = PreviewTitle.ActualTheme == ElementTheme.Dark
            ? "SystemAccentColorLight2"
            : "SystemAccentColorDark1";
        if (Application.Current?.Resources.TryGetValue(accentColorKey, out var themeAccentObj) == true
            && themeAccentObj is Color themedColor)
        {
            return new SolidColorBrush(themedColor);
        }

        if (Application.Current?.Resources.TryGetValue("SystemAccentColor", out var colorObj) == true
            && colorObj is Color accentColor)
        {
            return new SolidColorBrush(accentColor);
        }

        return PreviewTitle.Foreground;
    }

    // 取得元素相对【页面根】的矩形（DIP）。Popup 的 Offset 是窗口相对坐标，
    // 页面充满整个窗口，因此以页面根为参考系与窗口坐标一致。
    private Rect GetElementWindowRect(FrameworkElement element)
    {
        var transform = element.TransformToVisual(RootGrid);
        var topLeft = transform.TransformPoint(new Point(0, 0));
        return new Rect(topLeft.X, topLeft.Y, element.ActualWidth, element.ActualHeight);
    }
}
