using MemeManager.Infrastructure;
using MemeManager.Models;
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
    private readonly CancellationTokenSource _prepareCts = new();
    private Panel? _hostContainer;
    private Control? _previousFocus;
    private Func<IProgress<BatchProgress>, CancellationToken, Task>? _prepareWork;
    private bool _closed;
    private bool _confirmed;
    private bool _isPreparing;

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

    public void Configure(
        string title,
        string confirmText,
        string cancelText,
        object? bodyContent = null,
        string? titleBadge = null,
        string? titleBadgeToolTip = null)
    {
        DialogTitleText.Text = title;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
        if (bodyContent != null)
            BodyContentPresenter.Content = bodyContent;

        if (!string.IsNullOrWhiteSpace(titleBadge))
        {
            TitleBadgeText.Text = titleBadge;
            TitleBadgeBorder.Visibility = Visibility.Visible;
            ToolTipService.SetToolTip(
                TitleBadgeBorder,
                string.IsNullOrWhiteSpace(titleBadgeToolTip) ? null : titleBadgeToolTip);
        }
        else
        {
            TitleBadgeText.Text = string.Empty;
            TitleBadgeBorder.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(TitleBadgeBorder, null);
        }
    }

    public void SetConfirmEnabled(bool enabled) => ConfirmButton.IsEnabled = enabled && !_isPreparing;

    public void SetPreparing(bool isPreparing, string? statusText = null, double value = 0, double maximum = 100)
    {
        _isPreparing = isPreparing;
        PreparingOverlay.Visibility = isPreparing ? Visibility.Visible : Visibility.Collapsed;
        BodyContentPresenter.Visibility = isPreparing ? Visibility.Collapsed : Visibility.Visible;
        ConfirmButton.IsEnabled = !isPreparing;

        if (statusText != null)
            PreparingStatusText.Text = statusText;

        if (maximum > 0)
        {
            PreparingProgressBar.IsIndeterminate = false;
            PreparingProgressBar.Maximum = maximum;
            PreparingProgressBar.Value = value;
        }
        else
        {
            PreparingProgressBar.IsIndeterminate = true;
        }
    }

    public Task<bool> ShowWithPrepareAsync(
        Panel hostContainer,
        Func<IProgress<BatchProgress>, CancellationToken, Task> prepareWork,
        string? initialStatusText = null)
    {
        _prepareWork = prepareWork;
        SetPreparing(true, initialStatusText ?? string.Empty, 0, 0);
        return ShowAsync(hostContainer);
    }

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

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        UpdateLayoutConstraints();
        ((Storyboard)Resources["OverlayShowStoryboard"]).Begin();
        if (ConfirmButton.IsEnabled)
            ConfirmButton.Focus(FocusState.Programmatic);
        else
            CancelButton.Focus(FocusState.Programmatic);

        if (_prepareWork != null)
        {
            try
            {
                long lastReportTicks = 0;
                var progress = new Progress<BatchProgress>(p =>
                {
                    if (!_isPreparing || _closed || _prepareCts.IsCancellationRequested) return;
                    long now = Environment.TickCount64;
                    if (p.Completed < p.Total && now - lastReportTicks < 33) return;
                    lastReportTicks = now;

                    SetPreparing(
                        true,
                        p.CurrentItemName ?? PreparingStatusText.Text,
                        p.Completed,
                        p.Total);
                });

                await _prepareWork(progress, _prepareCts.Token);
                if (!_closed && !_prepareCts.IsCancellationRequested)
                    SetPreparing(false);
            }
            catch (OperationCanceledException)
            {
                // Overlay dismissed while preparing
            }
            catch (Exception ex)
            {
                Logger.Log($"[BatchOverlayShell] 准备阶段失败: {ex.Message}");
                if (!_closed)
                    SetPreparing(false);
            }
        }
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
        _prepareCts.Cancel();
        _prepareCts.Dispose();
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
