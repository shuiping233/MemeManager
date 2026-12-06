using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MemeManager.Views;

/// <summary>
/// 附加属性：让横向 <see cref="ScrollViewer"/> 在内容溢出时支持普通鼠标滚轮直接左右滚动
/// （触控板原生横向滚轮与 Shift+滚轮仍保持可用）。
/// </summary>
public static class HorizontalWheelScroll
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(HorizontalWheelScroll),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        sv.PointerWheelChanged -= OnPointerWheelChanged;
        if (e.NewValue is true)
            sv.PointerWheelChanged += OnPointerWheelChanged;
    }

    private static void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not ScrollViewer sv || sv.ScrollableWidth <= 0) return;

        var props = e.GetCurrentPoint(sv).Properties;
        if (props.IsHorizontalMouseWheel) return;

        var target = Math.Clamp(sv.HorizontalOffset - props.MouseWheelDelta, 0, sv.ScrollableWidth);
        sv.ChangeView(target, null, null);
        e.Handled = true;
    }
}
