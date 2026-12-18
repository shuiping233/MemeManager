using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;

namespace MemeManager.Views;

/// <summary>
/// 封装 Windows App SDK 的桌面文件/文件夹选择器，统一通过 AppWindowId 绑定窗口。
/// </summary>
public static class PickerHelper
{
    /// <summary>
    /// 弹出文件夹选择对话框，返回用户选择的文件夹路径；用户取消则返回 null。
    /// </summary>
    public static async Task<string?> PickFolderAsync(
        Window? owner = null,
        PickerLocationId suggestedLocation = PickerLocationId.PicturesLibrary)
    {
        var picker = new FolderPicker(GetAppWindowId(owner))
        {
            SuggestedStartLocation = suggestedLocation
        };

        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <summary>
    /// 弹出单文件选择对话框，返回选中文件的路径；用户取消则返回 null。
    /// </summary>
    public static async Task<string?> PickSingleFileAsync(
        Window? owner = null,
        PickerLocationId suggestedLocation = PickerLocationId.PicturesLibrary,
        params (string Name, string Extension)[] fileTypes)
    {
        var picker = new FileOpenPicker(GetAppWindowId(owner))
        {
            SuggestedStartLocation = suggestedLocation
        };
        if (fileTypes.Length == 0)
            picker.FileTypeFilter.Add("*");
        else
            foreach (var (_, ext) in fileTypes)
                picker.FileTypeFilter.Add(ext);

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    /// <summary>
    /// 弹出多文件选择对话框，返回选中文件的路径列表；用户取消则返回空列表。
    /// </summary>
    public static async Task<IReadOnlyList<string>> PickMultipleFilesAsync(
        Window? owner = null,
        PickerLocationId suggestedLocation = PickerLocationId.PicturesLibrary,
        params (string Name, string Extension)[] fileTypes)
    {
        var picker = new FileOpenPicker(GetAppWindowId(owner))
        {
            SuggestedStartLocation = suggestedLocation
        };
        if (fileTypes.Length == 0)
            picker.FileTypeFilter.Add("*");
        else
            foreach (var (_, ext) in fileTypes)
                picker.FileTypeFilter.Add(ext);

        var files = await picker.PickMultipleFilesAsync();
        return files?.Select(f => f.Path).ToList() ?? new List<string>();
    }

    private static WindowId GetAppWindowId(Window? owner)
    {
        var window = owner ?? App.MainWindow;
        var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        return Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
    }
}
