using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace MemeManager.Views;

public sealed partial class MainPage
{
    public void ApplyPreviewDelayFromConfig()
        => PreviewPopupControl.ApplyDelayFromConfig();

    private void HidePreviewPopup(bool immediate = false, string reason = "")
        => PreviewPopupControl.Hide(immediate, reason);

    private void MemeItem_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel.EditMode || !App.MainWindow.IsAppVisible || App.MainWindow.IsClosing || ViewModel.DraggingMemes != null) return;
        if (App.MainWindow.IsFilePickerOpen) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not MemeViewModel vm) return;

        var pos = e.GetCurrentPoint(RootGrid).Position;
        PreviewPopupControl.RequestShow(fe, pos, () =>
        {
            var src = vm.PreviewSource;
            if (src == null) return null;
            var (nw, nh) = vm.GetPreviewNaturalSize();
            var (ow, oh) = vm.GetPreviewOutputSize();
            return new ImagePreviewRequest(
                fe,
                src,
                vm.Title,
                ViewModel.GetTitleHighlights(vm.Hash),
                LogTitle: vm.Title,
                NaturalSize: (nw, nh),
                OutputSize: (ow, oh));
        });
    }

    private void MemeItem_PointerExited(object sender, PointerRoutedEventArgs e)
        => PreviewPopupControl.OnAnchorPointerExited();

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
        => PreviewPopupControl.OnContainerPointerMoved(e.GetCurrentPoint(RootGrid).Position);
}
