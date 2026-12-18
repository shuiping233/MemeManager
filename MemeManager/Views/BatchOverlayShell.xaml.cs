using MemeManager.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace MemeManager.Views;

[ContentProperty(Name = nameof(BodyContent))]
public sealed partial class BatchOverlayShell : UserControl, IBatchOverlay
{
    private readonly TaskCompletionSource<bool> _tcs = new();
    private Panel? _hostContainer;
    private Control? _previousFocus;
    private bool _closed;
    private bool _confirmed;

    public bool IsClosing => _closed;
    private double DialogMinWidth => AppConstants.BatchDialogMinWidth;
    private double DialogMaxWidth => AppConstants.BatchDialogMaxWidth;
    private double DialogMaxHeight => AppConstants.BatchDialogMaxHeight;

    public event Action<double>? HostHeightChanged;
    public event Action? ClosingRequested;

    public BatchOverlayShell()
    {
        InitializeComponent();
        RequestedTheme = DialogHelper.DialogTheme;
        BackdropGrid.SizeChanged += (_, _) => UpdateLayoutConstraints();
        Loaded += OnLoaded;
    }

    public object? BodyContent
    {
        get => BodyContentPresenter.Content;
        set => BodyContentPresenter.Content = value;
    }

    public void Configure(string title, string confirmText, string cancelText, object? bodyContent = null)
    {
        DialogTitleText.Text = title;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        if (bodyContent != null)
            BodyContentPresenter.Content = bodyContent;
    }

    public void SetConfirmEnabled(bool enabled) => ConfirmButton.IsEnabled = enabled;

    public Task<bool> ShowAsync(Panel hostContainer)
    {
        _hostContainer = hostContainer;
        _previousFocus = hostContainer.XamlRoot != null
            ? FocusManager.GetFocusedElement(hostContainer.XamlRoot) as Control
            : null;
        UpdateLayoutConstraints(hostContainer.ActualHeight);
        if (Parent == null)
            hostContainer.Children.Add(this);
        return _tcs.Task;
    }

    public void Dismiss() => CloseOverlay(confirmed: false);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        UpdateLayoutConstraints();
        ((Storyboard)Resources["OverlayShowStoryboard"]).Begin();
        if (ConfirmButton.IsEnabled)
            ConfirmButton.Focus(FocusState.Programmatic);
        else
            CancelButton.Focus(FocusState.Programmatic);
    }

    private void UpdateLayoutConstraints(double? fallbackHostHeight = null)
    {
        double hostH = BackdropGrid.ActualHeight > 0
            ? BackdropGrid.ActualHeight
            : (_hostContainer?.ActualHeight ?? fallbackHostHeight ?? 0);
        if (hostH <= 0) return;

        CardBorder.MaxHeight = Math.Min(DialogMaxHeight, Math.Max(360, hostH - 48));
        HostHeightChanged?.Invoke(hostH);
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e) => CloseOverlay(confirmed: true);
    private void CancelButton_Click(object sender, RoutedEventArgs e) => CloseOverlay(confirmed: false);

    private void BackdropGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, BackdropGrid))
            CloseOverlay(confirmed: false);
    }

    private void Overlay_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseOverlay(confirmed: false);
        }
    }

    private void CloseOverlay(bool confirmed)
    {
        if (_closed) return;
        _closed = true;
        _confirmed = confirmed;
        ClosingRequested?.Invoke();
        ((Storyboard)Resources["OverlayHideStoryboard"]).Begin();
    }

    private void OverlayHideStoryboard_Completed(object? sender, object e)
    {
        if (ReferenceEquals(Parent, _hostContainer))
            _hostContainer?.Children.Remove(this);
        _tcs.TrySetResult(_confirmed);
        if (_previousFocus is { IsLoaded: true })
            _previousFocus.Focus(FocusState.Programmatic);
    }
}
