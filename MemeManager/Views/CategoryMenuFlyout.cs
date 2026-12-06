using MemeManager.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MemeManager.Views;

/// <summary>
/// 分类列表专用 MenuFlyout（继承自 MenuFlyout / FlyoutBase），统一将弹窗限制在
/// <see cref="AppConstants.DefaultCategoryWidth"/> x <see cref="AppConstants.CategoryMenuMaxHeight"/> 内，
/// 超出时自动裁剪文本并在内部滚动。
/// </summary>
public sealed partial class CategoryMenuFlyout : MenuFlyout
{
    public CategoryMenuFlyout()
    {
        MenuFlyoutPresenterStyle = CreatePresenterStyle(
            maxWidth: AppConstants.DefaultCategoryWidth,
            maxHeight: AppConstants.CategoryMenuMaxHeight);
    }

    public static Style CreatePresenterStyle(double? maxWidth, double? maxHeight)
    {
        var style = new Style(typeof(MenuFlyoutPresenter));
        if (maxWidth.HasValue)
            style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, maxWidth.Value));
        if (maxHeight.HasValue)
            style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, maxHeight.Value));
        return style;
    }

    public static void ConfigureCategoryMenuItem(
        MenuFlyoutItem item,
        string categoryName,
        bool constrainSubMenuPresenter = false)
    {
        item.MaxWidth = AppConstants.DefaultCategoryWidth;
        ToolTipService.SetToolTip(item, categoryName);

        item.Loaded += OnItemLoaded;

        void OnItemLoaded(object sender, RoutedEventArgs e)
        {
            item.Loaded -= OnItemLoaded;

            if (FindDescendant<TextBlock>(item) is { } tb)
                tb.TextTrimming = TextTrimming.CharacterEllipsis;

            if (constrainSubMenuPresenter && FindAncestor<MenuFlyoutPresenter>(item) is { } presenter)
            {
                presenter.MaxWidth = AppConstants.DefaultCategoryWidth;
                presenter.MaxHeight = AppConstants.CategoryMenuMaxHeight;
            }
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;
            if (FindDescendant<T>(child) is { } nested)
                return nested;
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject node) where T : DependencyObject
    {
        var current = VisualTreeHelper.GetParent(node);
        while (current != null)
        {
            if (current is T match)
                return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
