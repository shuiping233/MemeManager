using CommunityToolkit.Mvvm.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MemeManager.ViewModels;

public partial class MemeViewModel : ObservableObject
{
    private readonly MemeModel _model;
    public MemeModel Model => _model;

    public string Hash => _model.Hash;
    public string LocalPath => _model.LocalPath;
    public string Category => _model.Category;
    public string FileName => _model.FileName;

    [ObservableProperty]
    public partial string Title { get; set; }

    // 表情列表/缩略图 Image 的拉伸方式。每次都读取 Config 最新值（单一数据源）；
    // 设置页切换后调用 RefreshImageStretch() 触发绑定重取，无需重建列表。
    public Stretch ImageStretch => ImageStretchModeHelper.Parse(ConfigService.Config.ImageStretch) switch
    {
        ImageStretchMode.None => Stretch.None,
        ImageStretchMode.Fill => Stretch.Fill,
        ImageStretchMode.Uniform => Stretch.Uniform,
        _ => Stretch.UniformToFill,
    };

    // 通知 x:Bind(OneWay) 重新读取 ImageStretch。
    public void RefreshImageStretch() => OnPropertyChanged(nameof(ImageStretch));

    private BitmapImage? _previewSource;
    // 放大预览图：超过配置上限则等比压缩，未超过不缩放。
    public BitmapImage PreviewSource
    {
        get
        {
            if (_previewSource == null && File.Exists(LocalPath))
            {
                _previewSource = new BitmapImage()
                {
                    CreateOptions = BitmapCreateOptions.IgnoreImageCache,
                };
                TrackBitmapCreated();
                var max = GetPreviewMaxSize(ConfigService.Config.PreviewMaxWidth, ConfigService.Config.PreviewMaxHeight);
                var (w, h) = Utils.FitWithin(
                    GetNativePixelSize().width, GetNativePixelSize().height,
                    max.width, max.height);
                // 仅当超过上限时才设解码上限，避免无谓缩小
                if (w < GetNativePixelSize().width || h < GetNativePixelSize().height)
                {
                    // 以较长边作为 DecodePixel 上限，保持宽高比
                    if (w >= h)
                        _previewSource.DecodePixelWidth = (int)Math.Round(w);
                    else
                        _previewSource.DecodePixelHeight = (int)Math.Round(h);
                }
                _previewSource.UriSource = new Uri(LocalPath);
            }
            return _previewSource ?? new BitmapImage();
        }
    }

    // 预览图最大分辨率：优先取配置，配置缺失时回退到 Utils 默认常量。
    private (double width, double height) GetPreviewMaxSize(double maxWidth = 0, double maxHeight = 0)
    {
        double w = AppConstants.PreviewMaxWidth;
        double h = AppConstants.PreviewMaxHeight;

        if (maxWidth > 0 && maxHeight > 0)
        {
            w = maxWidth;
            h = maxHeight;
        }
        return (w, h);
    }

    // 读取原图像素尺寸（不解码整图，只取元数据）。失败时回退为 0。
    private (double width, double height) GetNativePixelSize()
    {
        try
        {
            using var stream = File.OpenRead(LocalPath);
            var decoder = Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream.AsRandomAccessStream()).AsTask().Result;
            return (decoder.PixelWidth, decoder.PixelHeight);
        }
        catch
        {
            return (0, 0);
        }
    }

    // 供日志使用的原图尺寸（缓存首次读取结果）
    private (double width, double height)? _nativeSizeCache;
    public (double width, double height) GetPreviewNaturalSize()
        => _nativeSizeCache ??= GetNativePixelSize();

    // 实际输出（解码）分辨率：未超过配置上限取原图，否则取压缩后尺寸。
    public (double width, double height) GetPreviewOutputSize()
    {
        var (nw, nh) = GetPreviewNaturalSize();
        var max = GetPreviewMaxSize(ConfigService.Config.PreviewMaxWidth, ConfigService.Config.PreviewMaxHeight);
        var (w, h) = Utils.FitWithin(nw, nh, max.width, max.height);
        if (w >= nw && h >= nh) return (nw, nh);
        return (Math.Round(w), Math.Round(h));
    }

    private readonly ConfigService ConfigService;

    public MemeViewModel(MemeModel model)
        : this(model, App.GetService<ConfigService>())
    {
    }

    internal MemeViewModel(MemeModel model, ConfigService configService)
    {
        _model = model;
        ConfigService = configService;
        Title = model.Title;
    }

    // 多选模式(Extended)下的选中镜像：仅作视觉指示（右上角复选框），
    // 单向由 GridView.SelectedItems 同步而来，不反向写回控件选中逻辑，
    // 避免与 WinUI 原生 shift 多选/反选冲突（见 MemeItem_Tapped 注释）。
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    // 诊断用：当前进程内（活跃缩略图容器 + VM 预览图）持有的 BitmapImage 数量。
    // 隐藏/清空后应趋近于 0，滚动期间应稳定在视口+缓冲区的常数级。
    public static int LiveBitmapImageCount { get; private set; }

    public static void TrackBitmapCreated() => LiveBitmapImageCount++;

    public static void TrackBitmapReleased()
    {
        if (LiveBitmapImageCount > 0)
            LiveBitmapImageCount--;
    }

    // 显式断开 VM 持有的预览图像解码资源引用（BitmapImage）。
    public void ClearImages()
    {
        if (_previewSource != null) { TrackBitmapReleased(); _previewSource = null; }
    }
}
