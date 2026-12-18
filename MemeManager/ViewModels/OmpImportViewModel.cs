using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Importer;

namespace MemeManager.ViewModels;

public sealed partial class OmpImportCategoryGroup : ObservableObject
{
    private readonly Action<OmpImportCategoryGroup>? _onGroupChanged;
    private bool _suppressSync;

    public OmpImportCategoryGroup(
        string sourceCategoryName,
        ObservableCollection<string> availableCategories,
        bool isExpanded,
        Action<OmpImportCategoryGroup>? onGroupChanged = null)
    {
        CategoryName = sourceCategoryName;
        _targetCategory = sourceCategoryName;
        AvailableCategories = availableCategories;
        _isExpanded = isExpanded;
        _onGroupChanged = onGroupChanged;
    }

    public string CategoryName { get; }
    public ObservableCollection<string> AvailableCategories { get; }
    public ObservableCollection<BatchImportItemViewModel> Items { get; } = new();

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isChecked = true;

    [ObservableProperty]
    private string _targetCategory;

    [ObservableProperty]
    private bool _groupOverwrite;

    public bool GroupSkip
    {
        get => !GroupOverwrite;
        set { if (value) GroupOverwrite = false; }
    }

    public bool HasDuplicates => Items.Any(i => i.IsDuplicate);
    public string CountText => $"({Items.Count})";

    partial void OnIsCheckedChanged(bool value)
    {
        if (_suppressSync) return;
        _suppressSync = true;
        foreach (var item in Items)
            item.IsChecked = value;
        _suppressSync = false;
        _onGroupChanged?.Invoke(this);
    }

    partial void OnTargetCategoryChanged(string value)
    {
        if (_suppressSync || string.IsNullOrWhiteSpace(value)) return;
        _suppressSync = true;
        foreach (var item in Items)
            item.Category = value;
        _suppressSync = false;
        _onGroupChanged?.Invoke(this);
    }

    partial void OnGroupOverwriteChanged(bool value)
    {
        OnPropertyChanged(nameof(GroupSkip));
        if (_suppressSync) return;
        _suppressSync = true;
        foreach (var item in Items)
        {
            if (item.IsDuplicate)
                item.OverwriteDuplicate = value;
        }
        _suppressSync = false;
    }

    public void SyncFromItems()
    {
        if (_suppressSync) return;
        _suppressSync = true;
        IsChecked = Items.Count > 0 && Items.All(i => i.IsChecked);
        var dups = Items.Where(i => i.IsDuplicate).ToList();
        if (dups.Count > 0)
            GroupOverwrite = dups.All(i => i.OverwriteDuplicate);
        _suppressSync = false;
        OnPropertyChanged(nameof(HasDuplicates));
        OnPropertyChanged(nameof(CountText));
    }
}

public sealed partial class OmpImportViewModel : ObservableObject
{
    private readonly IOcrService _ocrService;
    private readonly Func<string, string, MemeModel?> _duplicateLookup;
    private readonly Func<string, string> _formatOcrProgress;
    private readonly Dictionary<string, OmpItem> _ompByHash = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressAllSync;

    public OmpImportViewModel(
        OmpInspectResult inspectResult,
        IReadOnlyList<string> existingCategories,
        string defaultCategory,
        Func<string, string, MemeModel?> duplicateLookup,
        IOcrService ocrService,
        Func<string, string>? formatOcrProgress = null,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null)
    {
        InspectResult = inspectResult;
        _duplicateLookup = duplicateLookup;
        _ocrService = ocrService;
        _formatOcrProgress = formatOcrProgress ?? (s => s);

        foreach (var cat in existingCategories)
        {
            if (!string.IsNullOrWhiteSpace(cat) && !AvailableCategories.Contains(cat, StringComparer.OrdinalIgnoreCase))
                AvailableCategories.Add(cat);
        }

        foreach (var cat in inspectResult.Categories)
        {
            if (!string.IsNullOrWhiteSpace(cat.Name) && !AvailableCategories.Contains(cat.Name, StringComparer.OrdinalIgnoreCase))
                AvailableCategories.Add(cat.Name);
        }

        if (!AvailableCategories.Contains(defaultCategory, StringComparer.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(defaultCategory))
            AvailableCategories.Add(defaultCategory);

        if (inspectResult.Profile == OmpProfile.Backup)
        {
            _ompDuplicatePolicy = OmpDuplicatePolicy.FillEmptyMetadata;
            _ompCategoryMergePolicy = OmpCategoryMergePolicy.OverwriteExisting;
            _ompImportMetadata = true;
        }
        else
        {
            _ompDuplicatePolicy = OmpDuplicatePolicy.Skip;
            _ompCategoryMergePolicy = OmpCategoryMergePolicy.FillEmptyAttributes;
            _ompImportMetadata = false;
        }

        foreach (var diag in inspectResult.Diagnostics)
            OmpDiagnostics.Add(diag);

        _ocrRemoveSpaces = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveSpacesRule);
        _ocrRemoveEnglishPunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishPunctuationRule);
        _ocrRemoveChinesePunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveChinesePunctuationRule);
        _ocrRemoveEnglishLetters = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishLettersRule);
        _ocrRemoveDigits = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveDigitsRule);
    }

    public OmpInspectResult InspectResult { get; }
    public ObservableCollection<string> AvailableCategories { get; } = new();
    public ObservableCollection<OmpImportCategoryGroup> CategoryGroups { get; } = new();
    public ObservableCollection<OmpDiagnostic> OmpDiagnostics { get; } = new();

    public string TitleBadgeText => $"{InspectResult.Profile} · OMP v{InspectResult.PrimaryHeader.OmpVersion}";
    public bool HasOmpDiagnostics => OmpDiagnostics.Count > 0;
    public string OmpDiagnosticsBadgeText => $"! ({OmpDiagnostics.Count})";

    [ObservableProperty]
    private bool _isAllChecked = true;

    [ObservableProperty]
    private OmpDuplicatePolicy _ompDuplicatePolicy;

    public bool IsOmpDupSkip { get => OmpDuplicatePolicy == OmpDuplicatePolicy.Skip; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.Skip; } }
    public bool IsOmpDupFillEmpty { get => OmpDuplicatePolicy == OmpDuplicatePolicy.FillEmptyMetadata; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.FillEmptyMetadata; } }
    public bool IsOmpDupOverwrite { get => OmpDuplicatePolicy == OmpDuplicatePolicy.OverwriteMetadata; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.OverwriteMetadata; } }

    partial void OnOmpDuplicatePolicyChanged(OmpDuplicatePolicy value)
    {
        OnPropertyChanged(nameof(IsOmpDupSkip));
        OnPropertyChanged(nameof(IsOmpDupFillEmpty));
        OnPropertyChanged(nameof(IsOmpDupOverwrite));

        bool overwrite = value == OmpDuplicatePolicy.OverwriteMetadata;
        foreach (var group in CategoryGroups)
        {
            foreach (var item in group.Items)
            {
                if (item.IsDuplicate)
                    item.OverwriteDuplicate = overwrite;
            }
            group.SyncFromItems();
        }
    }

    [ObservableProperty]
    private OmpCategoryMergePolicy _ompCategoryMergePolicy;

    public bool IsOmpCatCreateMissing { get => OmpCategoryMergePolicy == OmpCategoryMergePolicy.CreateMissingOnly; set { if (value) OmpCategoryMergePolicy = OmpCategoryMergePolicy.CreateMissingOnly; } }
    public bool IsOmpCatFillEmpty { get => OmpCategoryMergePolicy == OmpCategoryMergePolicy.FillEmptyAttributes; set { if (value) OmpCategoryMergePolicy = OmpCategoryMergePolicy.FillEmptyAttributes; } }
    public bool IsOmpCatOverwrite { get => OmpCategoryMergePolicy == OmpCategoryMergePolicy.OverwriteExisting; set { if (value) OmpCategoryMergePolicy = OmpCategoryMergePolicy.OverwriteExisting; } }

    partial void OnOmpCategoryMergePolicyChanged(OmpCategoryMergePolicy value)
    {
        OnPropertyChanged(nameof(IsOmpCatCreateMissing));
        OnPropertyChanged(nameof(IsOmpCatFillEmpty));
        OnPropertyChanged(nameof(IsOmpCatOverwrite));
    }

    [ObservableProperty]
    private bool _ompImportMetadata;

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

    public async Task StageAndLoadAsync(
        string previewStageDir,
        string fallbackCategory,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        var importer = new OmpImporter();
        var stagedEntries = new List<(OmpItem Item, PreparedImportItem Prepared, string SourceCat)>();
        int total = InspectResult.Items.Count;
        int done = 0;

        await foreach (var verified in importer.ReadVerifiedMediaAsync(InspectResult, ct: ct))
        {
            await using (verified)
            {
                string ext = Path.GetExtension(verified.Item.FilePath);
                if (string.IsNullOrEmpty(ext)) ext = ".png";
                string stagedPath = Path.Combine(previewStageDir, $"{verified.Item.Sha256}{ext}");
                await using (var fs = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                    await verified.ContentStream.CopyToAsync(fs, ct);

                string srcCat = verified.Item.Categories.FirstOrDefault()?.Name ?? fallbackCategory;
                if (string.IsNullOrWhiteSpace(srcCat)) srcCat = AppConstants.DefaultCategory;
                var prep = new PreparedImportItem(stagedPath, verified.Item.Sha256, ext, verified.Item.Name);
                stagedEntries.Add((verified.Item, prep, srcCat));
                _ompByHash[verified.Item.Sha256] = verified.Item;

                done++;
                progress?.Report(new BatchProgress((uint)done, (uint)Math.Max(1, total)));
            }
        }

        var grouped = stagedEntries
            .GroupBy(e => e.SourceCat, StringComparer.OrdinalIgnoreCase)
            .ToList();

        CategoryGroups.Clear();
        bool defaultOverwrite = OmpDuplicatePolicy == OmpDuplicatePolicy.OverwriteMetadata;

        for (int idx = 0; idx < grouped.Count; idx++)
        {
            var g = grouped[idx];
            if (!AvailableCategories.Contains(g.Key, StringComparer.OrdinalIgnoreCase))
                AvailableCategories.Add(g.Key);

            bool expand = grouped.Count <= 1 || idx == 0;
            var groupVm = new OmpImportCategoryGroup(g.Key, AvailableCategories, expand, _ => SyncAllCheckedFromGroups());

            foreach (var (_, prep, srcCat) in g)
            {
                var itemVm = new BatchImportItemViewModel(
                    prep,
                    srcCat,
                    AvailableCategories,
                    onCategoryChanged: changed => RefreshItemDuplicateState(changed, groupVm),
                    onSelectionChanged: () =>
                    {
                        groupVm.SyncFromItems();
                        SyncAllCheckedFromGroups();
                    },
                    isNotBatchRenameMode: true);

                var existing = _duplicateLookup(srcCat, itemVm.FileName);
                if (existing != null)
                {
                    itemVm.IsDuplicate = true;
                    itemVm.ExistingTitle = string.IsNullOrWhiteSpace(existing.Title) ? existing.FileName : existing.Title;
                    itemVm.OverwriteDuplicate = defaultOverwrite;
                }

                groupVm.Items.Add(itemVm);
            }

            groupVm.SyncFromItems();
            CategoryGroups.Add(groupVm);
        }

        SyncAllCheckedFromGroups();
    }

    private void RefreshItemDuplicateState(BatchImportItemViewModel item, OmpImportCategoryGroup group)
    {
        var existing = _duplicateLookup(item.Category, item.FileName);
        if (existing != null)
        {
            item.IsDuplicate = true;
            item.ExistingTitle = string.IsNullOrWhiteSpace(existing.Title) ? existing.FileName : existing.Title;
            item.OverwriteDuplicate = OmpDuplicatePolicy == OmpDuplicatePolicy.OverwriteMetadata;
        }
        else
        {
            item.IsDuplicate = false;
            item.ExistingTitle = null;
            item.OverwriteDuplicate = false;
        }
        group.SyncFromItems();
    }

    private void SyncAllCheckedFromGroups()
    {
        if (_suppressAllSync) return;
        _suppressAllSync = true;
        var all = CategoryGroups.SelectMany(g => g.Items).ToList();
        IsAllChecked = all.Count > 0 && all.All(i => i.IsChecked);
        _suppressAllSync = false;
    }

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
                    group.SyncFromItems();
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
            foreach (var item in group.Items.Where(x => x.IsChecked).ToList())
                group.Items.Remove(item);

            if (group.Items.Count == 0)
                CategoryGroups.RemoveAt(i);
            else
                group.SyncFromItems();
        }
        SyncAllCheckedFromGroups();
    }

    public IReadOnlyList<OmpImportSelection> BuildSelections()
    {
        var result = new List<OmpImportSelection>();
        foreach (var group in CategoryGroups)
        {
            foreach (var item in group.Items)
            {
                if (!item.IsChecked || !_ompByHash.TryGetValue(item.Hash, out var ompItem))
                    continue;

                var policy = item.IsDuplicate
                    ? (item.OverwriteDuplicate
                        ? OmpDuplicatePolicy.OverwriteMetadata
                        : (OmpDuplicatePolicy == OmpDuplicatePolicy.FillEmptyMetadata
                            ? OmpDuplicatePolicy.FillEmptyMetadata
                            : OmpDuplicatePolicy.Skip))
                    : OmpDuplicatePolicy.Skip;

                result.Add(new OmpImportSelection(
                    ompItem,
                    item.Category,
                    item.Title,
                    policy,
                    OmpImportMetadata));
            }
        }
        return result;
    }

    public Task RunOcrForSelectedAsync(CancellationToken ct = default)
    {
        var targets = CategoryGroups.SelectMany(g => g.Items).Where(i => i.IsChecked && i.CanEdit).ToList();
        return RunOcrBatchAsync(targets, ct);
    }

    public Task RunOcrForGroupAsync(OmpImportCategoryGroup group, CancellationToken ct = default)
    {
        var targets = group.Items.Where(i => i.IsChecked && i.CanEdit).ToList();
        return RunOcrBatchAsync(targets, ct);
    }

    public async Task RunOcrForItemAsync(BatchImportItemViewModel item, CancellationToken ct = default)
    {
        if (item.IsOcrRunning || !item.CanEdit) return;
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
