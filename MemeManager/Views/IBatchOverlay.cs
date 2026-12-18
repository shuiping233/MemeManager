using Microsoft.UI.Xaml.Controls;

namespace MemeManager.Views;

public interface IBatchOverlay
{
    bool IsClosing { get; }
    Task<bool> ShowAsync(Panel hostContainer);
    void Dismiss();
}
