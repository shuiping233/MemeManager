using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MemeManager.Views;

/// <summary>
/// 虚拟化列表缩略图生命周期辅助：按需绑定与回收释放容器内的 BitmapImage，
/// 避免在 ViewModel 上长期强持有图像解码资源。
/// </summary>
internal static class ThumbnailImageHelper
{
    public const string ThumbnailImageName = "ThumbnailImage";

    public static Image? FindThumbnailImage(DependencyObject root)
    {
        if (root is FrameworkElement fe && fe.FindName(ThumbnailImageName) is Image named)
            return named;

        return FindFirstImage(root);
    }

    public static void AttachThumbnail(Image image, string localPath, ISet<Image> activeImages)
    {
        DetachThumbnail(image, activeImages);

        if (string.IsNullOrEmpty(localPath) || !File.Exists(localPath))
            return;

        var bitmap = new BitmapImage
        {
            CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            DecodePixelWidth = 120,
            UriSource = new Uri(localPath)
        };
        MemeViewModel.TrackBitmapCreated();
        image.Source = bitmap;
        activeImages.Add(image);
    }

    public static bool DetachThumbnail(Image image, ISet<Image> activeImages)
    {
        activeImages.Remove(image);
        if (image.Source is null)
            return false;

        image.Source = null;
        MemeViewModel.TrackBitmapReleased();
        return true;
    }

    public static int DetachAll(ISet<Image> activeImages)
    {
        if (activeImages.Count == 0)
            return 0;

        int released = 0;
        foreach (var image in activeImages.ToList())
        {
            if (DetachThumbnail(image, activeImages))
                released++;
        }
        return released;
    }

    private static Image? FindFirstImage(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Image image)
                return image;

            var nested = FindFirstImage(child);
            if (nested != null)
                return nested;
        }
        return null;
    }
}
