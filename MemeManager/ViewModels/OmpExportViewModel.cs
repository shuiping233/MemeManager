using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using OpenMemeProtocol.Abstractions;

namespace MemeManager.ViewModels;

public sealed partial class OmpExportCategoryGroup : ObservableObject
{
    private readonly Action<OmpExportCategoryGroup>? _onGroupCheckedChanged;
    private bool _suppressCheckSync;

    public OmpExportCategoryGroup(
        string categoryName,
        bool isExpanded,
        Action<OmpExportCategoryGroup>? onGroupCheckedChanged = null)
    {
        CategoryName = categoryName;
        _isExpanded = isExpanded;
        _onGroupCheckedChanged = onGroupCheckedChanged;
    }

    public string CategoryName { get; }
    public ObservableCollection<BatchImportItemViewModel> Items { get; } = new();

    [ObservableProperty]
    private bool _isExpanded;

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
    private readonly ObservableCollection<string> _emptyCategories = new();
    private bool _suppressAllSync;

    public OmpExportViewModel(
        IOcrService ocrService,
        Func<string, string>? formatOcrProgress = null,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null,
        OmpProfile profile = OmpProfile.Shared)
    {
        _ocrService = ocrService;
        _formatOcrProgress = formatOcrProgress ?? (s => s);
        Profile = profile;
        _ompIncludeAllCategories = profile == OmpProfile.Backup;

        _ocrRemoveSpaces = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveSpacesRule);
        _ocrRemoveEnglishPunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishPunctuationRule);
        _ocrRemoveChinesePunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveChinesePunctuationRule);
        _ocrRemoveEnglishLetters = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishLettersRule);
        _ocrRemoveDigits = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveDigitsRule);
    }

    public ObservableCollection<OmpExportCategoryGroup> CategoryGroups { get; } = new();
    public OmpProfile Profile { get; }
    public bool IsFullBackupMode => Profile == OmpProfile.Backup;

    [ObservableProperty]
    private bool _isAllChecked = true;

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

    public async Task LoadModelsAsync(
        IReadOnlyList<MemeModel> models,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        var grouped = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return models
                .GroupBy(m => string.IsNullOrWhiteSpace(m.Category) ? AppConstants.DefaultCategory : m.Category, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Category: g.Key, Models: g.ToList()))
                .ToList();
        }, ct);

        CategoryGroups.Clear();
        int total = grouped.Count;
        for (int idx = 0; idx < total; idx++)
        {
            ct.ThrowIfCancellationRequested();
            var (catName, catModels) = grouped[idx];
            bool expand = total <= 1 || idx == 0;
            var catGroup = new OmpExportCategoryGroup(catName, expand, _ => SyncAllCheckedFromGroups());

            foreach (var model in catModels)
            {
                var prepared = new PreparedImportItem(model.LocalPath, model.Hash, model.Extension, model.Title);
                var itemVm = new BatchImportItemViewModel(
                    prepared,
                    catName,
                    _emptyCategories,
                    onSelectionChanged: () =>
                    {
                        catGroup.SyncCheckedFromItems();
                        SyncAllCheckedFromGroups();
                    },
                    isNotBatchRenameMode: false,
                    sourceMeme: model)
                {
                    ShowCategoryColumn = false,
                    ShowOriginalTitle = false,
                    ShowDuplicateRadios = false
                };
                catGroup.Items.Add(itemVm);
            }

            catGroup.NotifyCountChanged();
            CategoryGroups.Add(catGroup);
            progress?.Report(new BatchProgress((uint)(idx + 1), (uint)total));
        }

        SyncAllCheckedFromGroups();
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

    public void RemoveItem(BatchImportItemViewModel item)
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
                if (!item.IsChecked || item.SourceMeme == null) continue;
                item.SourceMeme.Title = string.IsNullOrWhiteSpace(item.Title) ? item.SourceMeme.Title : item.Title.Trim();
                result.Add(item.SourceMeme);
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

    public async Task RunOcrForItemAsync(BatchImportItemViewModel item, CancellationToken ct = default)
    {
        if (item.IsOcrRunning) return;
        item.IsOcrRunning = true;
        item.LastOcrStatus = null;
        item.OcrElapsedSeconds = null;
        var sw = Stopwatch.StartNew();
        try
        {
            var rules = BuildOcrRules();
            var result = await _ocrService.RecognizeAsync(item.SourcePath, item.Title, ct);
            sw.Stop();
            item.LastOcrStatus = result.Status;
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
            item.LastOcrStatus = OcrStatus.Failed;
            item.OcrElapsedSeconds = sw.Elapsed.TotalSeconds;
        }
        finally
        {
            item.IsOcrRunning = false;
        }
    }

    private async Task RunOcrBatchAsync(IReadOnlyList<BatchImportItemViewModel> targets, CancellationToken ct)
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
