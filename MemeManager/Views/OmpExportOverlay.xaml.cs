using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using MemeManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MemeManager.Views;

public sealed partial class OmpExportOverlay : UserControl, IBatchOverlay
{
    private readonly ConfigService _configService;
    private readonly ListViewSelectionMode _selectionMode;
    private readonly Func<IProgress<BatchProgress>, CancellationToken, Task>? _prepareWork;
    private readonly CancellationTokenSource _ocrCts = new();

    public OmpExportViewModel ViewModel { get; }
    public bool IsClosing => Shell.IsClosing;

    public OmpExportOverlay(
        OmpExportViewModel viewModel,
        ConfigService configService,
        Func<IProgress<BatchProgress>, CancellationToken, Task>? prepareWork = null)
    {
        ViewModel = viewModel;
        _configService = configService;
        _prepareWork = prepareWork;
        _selectionMode = configService.Config.ExplorerStyleMultiSelect
            ? ListViewSelectionMode.Extended
            : ListViewSelectionMode.Multiple;

        InitializeComponent();
        PreviewPopupControl.Configure(configService, Placement.Right, "[OMP导出预览]");

        string version = OpenMemeProtocol.Abstractions.OmpConstants.ProtocolVersion;
        string badgeTip = string.Format(
            Localization.Get(viewModel.IsFullBackupMode ? "OmpBadge_ToolTip_Backup" : "OmpBadge_ToolTip_Shared"),
            version);

        Shell.Configure(
            viewModel.IsFullBackupMode
                ? Localization.Get("OmpFullBackup_Title")
                : Localization.Get("OmpExport_Title"),
            Localization.Get("OmpExport_Confirm"),
            Localization.Get("Dialog_Cancel"),
            titleBadge: $"{viewModel.Profile} · OMP v{version}",
            titleBadgeToolTip: badgeTip);

        Shell.HostHeightChanged += hostH =>
        {
            GroupsListView.MaxHeight = Math.Max(220, hostH - 260);
        };
        Shell.ClosingRequested += () =>
        {
            PreviewPopupControl.Hide(immediate: true, reason: "Closing");
            PreviewPopupControl.Dispose();
            _ocrCts.Cancel();
            _ocrCts.Dispose();
        };
    }

    public async Task<bool> ShowAsync(Panel hostContainer)
    {
        hostContainer.Children.Add(this);
        try
        {
            if (_prepareWork != null)
                return await Shell.ShowWithPrepareAsync(hostContainer, _prepareWork);
            return await Shell.ShowAsync(hostContainer);
        }
        finally
        {
            hostContainer.Children.Remove(this);
        }
    }

    public void Dismiss() => Shell.Dismiss();

    private void GroupListView_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is BatchMemeListView listView)
            listView.Configure(_configService, PreviewPopupControl, _selectionMode);
    }

    private void List_ItemOcrRequested(BatchImportItemViewModel item)
        => _ = ViewModel.RunOcrForItemAsync(item, _ocrCts.Token);

    private void List_ItemRemoved(BatchImportItemViewModel item)
        => ViewModel.RemoveItem(item);

    private void RemoveSelected_Click(object sender, RoutedEventArgs e)
    {
        PreviewPopupControl.Hide(immediate: true, reason: "RemoveSelected");
        ViewModel.RemoveSelectedItems();
    }

    private void OcrSelected_Click(object sender, RoutedEventArgs e)
        => _ = ViewModel.RunOcrForSelectedAsync(_ocrCts.Token);

    private void OcrGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OmpExportCategoryGroup group })
            _ = ViewModel.RunOcrForGroupAsync(group, _ocrCts.Token);
    }
}
