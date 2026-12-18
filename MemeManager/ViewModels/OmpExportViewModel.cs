using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using OpenMemeProtocol.Abstractions;

namespace MemeManager.ViewModels;

public sealed partial class OmpExportItemViewModel : ObservableObject
{
    private readonly Action<OmpExportItemViewModel>? _onCheckedChanged;

    public OmpExportItemViewModel(MemeModel model, Action<OmpExportItemViewModel>? onCheckedChanged = null)
    {
        Model = model;
        _title = model.Title;
        _onCheckedChanged = onCheckedChanged;
    }

    public MemeModel Model { get; }
    public string SourcePath => Model.LocalPath;
    public string FileName => Model.FileName;

    [ObservableProperty]
    private bool _isChecked = true;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isOcrRunning;

    [ObservableProperty]
    private OcrStatus? _ocrStatus;

    [ObservableProperty]
    private double? _ocrElapsedSeconds;

    partial void OnIsCheckedChanged(bool value) => _onCheckedChanged?.Invoke(this);
}

public sealed partial class OmpExportCategoryGroup : ObservableObject
{
    private readonly Action<OmpExportCategoryGroup>? _onGroupCheckedChanged;
    private bool _suppressCheckSync;

    public OmpExportCategoryGroup(string categoryName, Action<OmpExportCategoryGroup>? onGroupCheckedChanged = null)
    {
        CategoryName = categoryName;
        _onGroupCheckedChanged = onGroupCheckedChanged;
    }

    public string CategoryName { get; }
    public ObservableCollection<OmpExportItemViewModel> Items { get; } = new();

    [ObservableProperty]
    private bool _isChecked = true;

    [ObservableProperty]
    private bool _isOcrRunning;

    public string CountText => $"({Items.Count})";

    partial void OnIsCheckedChanged(bool value)
    {
        if (_suppressCheckSync) return;
        _suppressCheckSync = true;
        foreach (var item in Items)
            item.IsChecked = value;
        _suppressCheckSync = false;
        _onGroupCheckedChanged?.Invoke(this);
    }

    public void SyncCheckedFromItems()
    {
        if (_suppressCheckSync) return;
        _suppressCheckSync = true;
        IsChecked = Items.Count > 0 && Items.All(i => i.IsChecked);
        _suppressCheckSync = false;
    }

    public void NotifyCountChanged() => OnPropertyChanged(nameof(CountText));
}

public sealed partial class OmpExportViewModel : ObservableObject
{
    private readonly IOcrService _ocrService;
    private readonly Func<string, string> _formatOcrProgress;
    private bool _suppressAllSync;

    public OmpExportViewModel(
        IReadOnlyList<MemeModel> models,
        IOcrService ocrService,
        Func<string, string>? formatOcrProgress = null,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null)
    {
        _ocrService = ocrService;
        _formatOcrProgress = formatOcrProgress ?? (s => s);

        _ocrRemoveSpaces = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveSpacesRule);
        _ocrRemoveEnglishPunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishPunctuationRule);
        _ocrRemoveChinesePunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveChinesePunctuationRule);
        _ocrRemoveEnglishLetters = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishLettersRule);
        _ocrRemoveDigits = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveDigitsRule);

        foreach (var group in models.GroupBy(
            m => string.IsNullOrWhiteSpace(m.Category) ? AppConstants.DefaultCategory : m.Category,
            StringComparer.OrdinalIgnoreCase))
        {
            var catGroup = new OmpExportCategoryGroup(group.Key, _ => SyncAllCheckedFromGroups());
            foreach (var model in group)
            {
                catGroup.Items.Add(new OmpExportItemViewModel(model, _ =>
                {
                    catGroup.SyncCheckedFromItems();
                    SyncAllCheckedFromGroups();
                }));
            }
            catGroup.NotifyCountChanged();
            CategoryGroups.Add(catGroup);
        }

        SyncAllCheckedFromGroups();
    }

    public ObservableCollection<OmpExportCategoryGroup> CategoryGroups { get; } = new();

    [ObservableProperty]
    private bool _isAllChecked = true;

    [ObservableProperty]
    private OmpProfile _ompExportProfile = OmpProfile.Backup;

    public bool IsOmpExportBackupProfile
    {
        get => OmpExportProfile == OmpProfile.Backup;
        set { if (value) OmpExportProfile = OmpProfile.Backup; }
    }

    public bool IsOmpExportSharedProfile
    {
        get => OmpExportProfile == OmpProfile.Shared;
        set { if (value) OmpExportProfile = OmpProfile.Shared; }
    }

    partial void OnOmpExportProfileChanged(OmpProfile value)
    {
        OnPropertyChanged(nameof(IsOmpExportBackupProfile));
        OnPropertyChanged(nameof(IsOmpExportSharedProfile));
    }

    [ObservableProperty]
    private int _ompSplitSizeMb;

    public bool IsOmpSplitNone { get => OmpSplitSizeMb == 0; set { if (value) OmpSplitSizeMb = 0; } }
    public bool IsOmpSplit50Mb { get => OmpSplitSizeMb == 50; set { if (value) OmpSplitSizeMb = 50; } }
    public bool IsOmpSplit100Mb { get => OmpSplitSizeMb == 100; set { if (value) OmpSplitSizeMb = 100; } }
    public bool IsOmpSplit500Mb { get => OmpSplitSizeMb == 500; set { if (value) OmpSplitSizeMb = 500; } }

    partial void OnOmpSplitSizeMbChanged(int value)
    {
        OnPropertyChanged(nameof(IsOmpSplitNone));
        OnPropertyChanged(nameof(IsOmpSplit50Mb));
        OnPropertyChanged(nameof(IsOmpSplit100Mb));
        OnPropertyChanged(nameof(IsOmpSplit500Mb));
    }

    [ObservableProperty]
    private bool _ompIncludeAllCategories;

    [ObservableProperty]
    private bool _isOcrRunning;

    [ObservableProperty]
    private string _ocrStatusText = string.Empty;

    [ObservableProperty]
    private bool _ocrRemoveSpaces;

    [ObservableProperty]
    private bool _ocrRemoveEnglishPunctuation;

    [ObservableProperty]
    private bool _ocrRemoveChinesePunctuation;

    [ObservableProperty]
    private bool _ocrRemoveEnglishLetters;

    [ObservableProperty]
    private bool _ocrRemoveDigits;

    partial void OnIsAllCheckedChanged(bool value)
    {
        if (_suppressAllSync) return;
        _suppressAllSync = true;
        foreach (var group in CategoryGroups)
            group.IsChecked = value;
        _suppressAllSync = false;
    }

    private void SyncAllCheckedFromGroups()
    {
        if (_suppressAllSync) return;
        _suppressAllSync = true;
        var allItems = CategoryGroups.SelectMany(g => g.Items).ToList();
        IsAllChecked = allItems.Count > 0 && allItems.All(i => i.IsChecked);
        _suppressAllSync = false;
    }

    public long? GetSelectedMaxPackageSizeBytes() =>
        OmpSplitSizeMb > 0 ? (long)OmpSplitSizeMb * 1024L * 1024L : null;

    public void RemoveItem(OmpExportItemViewModel item)
    {
        for (int i = CategoryGroups.Count - 1; i >= 0; i--)
        {
            var group = CategoryGroups[i];
            if (group.Items.Remove(item))
            {
                if (group.Items.Count == 0)
                    CategoryGroups.RemoveAt(i);
                else
                {
                    group.NotifyCountChanged();
                    group.SyncCheckedFromItems();
                }
                break;
            }
        }
        SyncAllCheckedFromGroups();
    }

    public void RemoveSelectedItems()
    {
        for (int i = CategoryGroups.Count - 1; i >= 0; i--)
        {
            var group = CategoryGroups[i];
            var toRemove = group.Items.Where(x => x.IsChecked).ToList();
            foreach (var item in toRemove)
                group.Items.Remove(item);

            if (group.Items.Count == 0)
                CategoryGroups.RemoveAt(i);
            else
            {
                group.NotifyCountChanged();
                group.SyncCheckedFromItems();
            }
        }
        SyncAllCheckedFromGroups();
    }

    public IReadOnlyList<MemeModel> BuildSelectedModels()
    {
        var result = new List<MemeModel>();
        foreach (var group in CategoryGroups)
        {
            foreach (var item in group.Items)
            {
                if (!item.IsChecked) continue;
                item.Model.Title = string.IsNullOrWhiteSpace(item.Title) ? item.Model.Title : item.Title.Trim();
                result.Add(item.Model);
            }
        }
        return result;
    }

    public Task RunOcrForSelectedAsync(CancellationToken ct = default)
    {
        var targets = CategoryGroups.SelectMany(g => g.Items).Where(i => i.IsChecked).ToList();
        return RunOcrBatchAsync(targets, ct);
    }

    public async Task RunOcrForGroupAsync(OmpExportCategoryGroup group, CancellationToken ct = default)
    {
        group.IsOcrRunning = true;
        try
        {
            await RunOcrBatchAsync(group.Items.ToList(), ct);
        }
        finally
        {
            group.IsOcrRunning = false;
        }
    }

    public async Task RunOcrForItemAsync(OmpExportItemViewModel item, CancellationToken ct = default)
    {
        if (item.IsOcrRunning) return;
        item.IsOcrRunning = true;
        item.OcrStatus = null;
        item.OcrElapsedSeconds = null;
        var sw = Stopwatch.StartNew();
        try
        {
            var rules = BuildOcrRules();
            var result = await _ocrService.RecognizeAsync(item.SourcePath, item.Title, ct);
            sw.Stop();
            item.OcrStatus = result.Status;
            item.OcrElapsedSeconds = sw.Elapsed.TotalSeconds;
            if (result.Status == OcrStatus.Success && !string.IsNullOrWhiteSpace(result.Text))
            {
                var cleaned = OcrTextPostProcessor.Apply(result.Text, rules);
                if (!string.IsNullOrWhiteSpace(cleaned))
                    item.Title = cleaned;
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            sw.Stop();
            item.OcrStatus = OcrStatus.Failed;
            item.OcrElapsedSeconds = sw.Elapsed.TotalSeconds;
        }
        finally
        {
            item.IsOcrRunning = false;
        }
    }

    private async Task RunOcrBatchAsync(IReadOnlyList<OmpExportItemViewModel> targets, CancellationToken ct)
    {
        if (targets.Count == 0) return;
        IsOcrRunning = true;
        int done = 0;
        int total = targets.Count;
        OcrStatusText = _formatOcrProgress($"0/{total}");

        try
        {
            foreach (var item in targets)
            {
                ct.ThrowIfCancellationRequested();
                await RunOcrForItemAsync(item, ct);
                done++;
                OcrStatusText = _formatOcrProgress($"{done}/{total}");
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsOcrRunning = false;
            OcrStatusText = string.Empty;
        }
    }

    private IReadOnlyDictionary<string, OcrRuleConfig> BuildOcrRules() => new Dictionary<string, OcrRuleConfig>
    {
        [OcrTextPostProcessor.RemoveSpacesRule] = new() { Enabled = OcrRemoveSpaces },
        [OcrTextPostProcessor.RemoveEnglishPunctuationRule] = new() { Enabled = OcrRemoveEnglishPunctuation },
        [OcrTextPostProcessor.RemoveChinesePunctuationRule] = new() { Enabled = OcrRemoveChinesePunctuation },
        [OcrTextPostProcessor.RemoveEnglishLettersRule] = new() { Enabled = OcrRemoveEnglishLetters },
        [OcrTextPostProcessor.RemoveDigitsRule] = new() { Enabled = OcrRemoveDigits }
    };
}
