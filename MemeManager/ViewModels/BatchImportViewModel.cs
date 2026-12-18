using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using MemeManager.Infrastructure;
using MemeManager.Models;
using MemeManager.Services;

using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Importer;

namespace MemeManager.ViewModels;

public enum BatchOverlayMode
{
    Import,
    Rename,
    Move,
    OmpExport,
    OmpImport
}

public sealed partial class BatchImportItemViewModel : ObservableObject
{
    private readonly Action<BatchImportItemViewModel>? _onCategoryChanged;
    private readonly Action? _onSelectionChanged;

    public BatchImportItemViewModel(
        PreparedImportItem item,
        string initialCategory,
        ObservableCollection<string> categories,
        Action<BatchImportItemViewModel>? onCategoryChanged = null,
        Action? onSelectionChanged = null,
        bool isNotBatchRenameMode = true,
        MemeModel? sourceMeme = null)
    {
        SourcePath = item.SourcePath;
        Hash = item.Hash;
        Extension = item.Extension;
        _category = initialCategory;
        _title = item.DefaultTitle;
        Categories = categories;
        _onCategoryChanged = onCategoryChanged;
        _onSelectionChanged = onSelectionChanged;
        IsNotBatchRenameMode = isNotBatchRenameMode;
        SourceMeme = sourceMeme;
    }

    public string SourcePath { get; }
    public string Hash { get; }
    public string Extension { get; }
    public string RowId { get; } = Guid.NewGuid().ToString("N");
    public string FileName => $"{Hash}{Extension}";
    public ObservableCollection<string> Categories { get; }
    public bool IsNotBatchRenameMode { get; }
    public MemeModel? SourceMeme { get; }

    [ObservableProperty]
    private bool _isChecked = true;

    [ObservableProperty]
    private string _category;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _isDuplicate;

    [ObservableProperty]
    private string? _existingTitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SkipDuplicate))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanClickOcr))]
    private bool _overwriteDuplicate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClickOcr))]
    private bool _isOcrRunning;

    [ObservableProperty]
    private OcrStatus? _lastOcrStatus;

    [ObservableProperty]
    private double? _ocrElapsedSeconds;

    public bool SkipDuplicate
    {
        get => !OverwriteDuplicate;
        set
        {
            if (OverwriteDuplicate == !value) return;
            OverwriteDuplicate = !value;
        }
    }

    public bool CanEdit => !IsDuplicate || OverwriteDuplicate;
    public bool CanClickOcr => CanEdit && !IsOcrRunning;

    partial void OnIsCheckedChanged(bool value) => _onSelectionChanged?.Invoke();

    partial void OnCategoryChanged(string value) => _onCategoryChanged?.Invoke(this);

    partial void OnTitleChanged(string value)
    {
        var sanitized = SanitizeTitle(value);
        if (!string.Equals(sanitized, value, StringComparison.Ordinal))
            _title = sanitized;
    }

    public static string SanitizeTitle(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        var noNewlines = raw.Replace("\r", string.Empty).Replace("\n", string.Empty);
        return AppConstants.TruncateToMaxLength(noNewlines, AppConstants.MaxMemeTitleLength);
    }
}

public sealed partial class BatchImportViewModel : ObservableObject
{
    private readonly Func<string, string, MemeModel?> _duplicateLookup;
    private readonly IOcrService _ocrService;
    private readonly Func<string, string> _formatOcrProgress;
    private readonly IReadOnlyDictionary<string, MemeModel>? _sourceMemesByPath;
    private bool _suppressGroupSync;

    public event Action? SelectionSynced;

    public BatchImportViewModel(
        IReadOnlyList<PreparedImportItem> items,
        IEnumerable<string> existingCategories,
        string defaultCategory,
        Func<string, string, MemeModel?> duplicateLookup,
        IOcrService ocrService,
        Func<string, string>? formatOcrProgress = null,
        bool isBatchRenameMode = false,
        bool defaultOverwriteDuplicates = false,
        IReadOnlyDictionary<string, OcrRuleConfig>? initialOcrRules = null,
        BatchOverlayMode? mode = null,
        BatchMoveDuplicateSourcePolicy defaultMovePolicy = BatchMoveDuplicateSourcePolicy.KeepSource,
        IReadOnlyDictionary<string, MemeModel>? sourceMemesByPath = null)
    {
        _duplicateLookup = duplicateLookup;
        _ocrService = ocrService;
        _formatOcrProgress = formatOcrProgress ?? (s => s);
        _sourceMemesByPath = sourceMemesByPath;
        Mode = mode ?? (isBatchRenameMode ? BatchOverlayMode.Rename : BatchOverlayMode.Import);
        _moveDuplicatePolicy = defaultMovePolicy;
        _duplicateGroupOverwrite = defaultOverwriteDuplicates;
        _ocrRemoveSpaces = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveSpacesRule);
        _ocrRemoveEnglishPunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishPunctuationRule);
        _ocrRemoveChinesePunctuation = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveChinesePunctuationRule);
        _ocrRemoveEnglishLetters = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveEnglishLettersRule);
        _ocrRemoveDigits = OcrTextPostProcessor.IsRuleEnabled(initialOcrRules, OcrTextPostProcessor.RemoveDigitsRule);

        foreach (var cat in existingCategories)
        {
            if (!string.IsNullOrWhiteSpace(cat) && !Categories.Contains(cat, StringComparer.OrdinalIgnoreCase))
                Categories.Add(cat);
        }

        var initialCat = string.IsNullOrWhiteSpace(defaultCategory)
            ? (Categories.FirstOrDefault() ?? AppConstants.DefaultCategory)
            : defaultCategory;

        if (!Categories.Contains(initialCat, StringComparer.OrdinalIgnoreCase))
            Categories.Insert(0, initialCat);

        _topBatchCategory = initialCat;
        _duplicateGroupCategory = initialCat;
        _newGroupCategory = initialCat;

        LoadPreparedItems(items);
    }

    public void LoadPreparedItems(IReadOnlyList<PreparedImportItem> items)
    {
        _suppressGroupSync = true;
        foreach (var item in items)
        {
            MemeModel? sourceMeme = null;
            _sourceMemesByPath?.TryGetValue(item.SourcePath, out sourceMeme);
            var vm = new BatchImportItemViewModel(
                item,
                TopBatchCategory,
                Categories,
                OnItemCategoryChanged,
                SyncSelectionCounts,
                IsNotBatchRenameMode,
                sourceMeme);
            ClassifyItem(vm, isNewItem: true);
        }
        _suppressGroupSync = false;

        SyncGroupStates();
        SyncSelectionCounts();
    }

    public BatchOverlayMode Mode { get; }
    public bool IsBatchRenameMode => Mode == BatchOverlayMode.Rename;
    public bool IsBatchMoveMode => Mode == BatchOverlayMode.Move;
    public bool IsOmpExportMode => Mode == BatchOverlayMode.OmpExport;
    public bool IsOmpImportMode => Mode == BatchOverlayMode.OmpImport;
    public bool IsOmpMode => Mode is BatchOverlayMode.OmpExport or BatchOverlayMode.OmpImport;
    public bool IsNotBatchRenameMode => Mode != BatchOverlayMode.Rename;
    public bool IsCategoryBatchEditable => Mode is BatchOverlayMode.Import or BatchOverlayMode.Move or BatchOverlayMode.OmpImport;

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
    private string _ompPackageInfoSummary = string.Empty;

    [ObservableProperty]
    private OmpDuplicatePolicy _ompDuplicatePolicy = OmpDuplicatePolicy.Skip;

    public bool IsOmpDupSkip { get => OmpDuplicatePolicy == OmpDuplicatePolicy.Skip; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.Skip; } }
    public bool IsOmpDupFillEmpty { get => OmpDuplicatePolicy == OmpDuplicatePolicy.FillEmptyMetadata; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.FillEmptyMetadata; } }
    public bool IsOmpDupOverwrite { get => OmpDuplicatePolicy == OmpDuplicatePolicy.OverwriteMetadata; set { if (value) OmpDuplicatePolicy = OmpDuplicatePolicy.OverwriteMetadata; } }

    partial void OnOmpDuplicatePolicyChanged(OmpDuplicatePolicy value)
    {
        OnPropertyChanged(nameof(IsOmpDupSkip));
        OnPropertyChanged(nameof(IsOmpDupFillEmpty));
        OnPropertyChanged(nameof(IsOmpDupOverwrite));
        DuplicateGroupOverwrite = value == OmpDuplicatePolicy.OverwriteMetadata;
    }

    [ObservableProperty]
    private OmpCategoryMergePolicy _ompCategoryMergePolicy = OmpCategoryMergePolicy.FillEmptyAttributes;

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

    public ObservableCollection<OmpDiagnostic> OmpDiagnostics { get; } = new();

    public bool HasOmpDiagnostics => OmpDiagnostics.Count > 0;
    public string OmpDiagnosticsBadgeText => $"! ({OmpDiagnostics.Count})";

    public long? GetSelectedMaxPackageSizeBytes() =>
        OmpSplitSizeMb > 0 ? (long)OmpSplitSizeMb * 1024L * 1024L : null;

    public void ConfigureOmpImport(OmpInspectResult inspectResult)
    {
        OmpPackageInfoSummary = $"{inspectResult.Profile} · OMP v{inspectResult.PrimaryHeader.OmpVersion}";
        if (inspectResult.Profile == OmpProfile.Backup)
        {
            OmpDuplicatePolicy = OmpDuplicatePolicy.FillEmptyMetadata;
            OmpCategoryMergePolicy = OmpCategoryMergePolicy.OverwriteExisting;
            OmpImportMetadata = true;
        }
        else
        {
            OmpDuplicatePolicy = OmpDuplicatePolicy.Skip;
            OmpCategoryMergePolicy = OmpCategoryMergePolicy.FillEmptyAttributes;
            OmpImportMetadata = false;
        }

        OmpDiagnostics.Clear();
        foreach (var diag in inspectResult.Diagnostics)
            OmpDiagnostics.Add(diag);
        OnPropertyChanged(nameof(HasOmpDiagnostics));
        OnPropertyChanged(nameof(OmpDiagnosticsBadgeText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMovePolicyKeepSource))]
    [NotifyPropertyChangedFor(nameof(IsMovePolicyRemoveSource))]
    private BatchMoveDuplicateSourcePolicy _moveDuplicatePolicy;

    public bool IsMovePolicyKeepSource
    {
        get => MoveDuplicatePolicy == BatchMoveDuplicateSourcePolicy.KeepSource;
        set
        {
            if (value) MoveDuplicatePolicy = BatchMoveDuplicateSourcePolicy.KeepSource;
        }
    }

    public bool IsMovePolicyRemoveSource
    {
        get => MoveDuplicatePolicy == BatchMoveDuplicateSourcePolicy.RemoveSource;
        set
        {
            if (value) MoveDuplicatePolicy = BatchMoveDuplicateSourcePolicy.RemoveSource;
        }
    }

    public ObservableCollection<string> Categories { get; } = new();
    public ObservableCollection<BatchImportItemViewModel> DuplicateItems { get; } = new();
    public ObservableCollection<BatchImportItemViewModel> NewItems { get; } = new();

    [ObservableProperty]
    private bool _isAllChecked = true;

    [ObservableProperty]
    private bool _isDuplicateGroupChecked = true;

    [ObservableProperty]
    private bool _isNewGroupChecked = true;

    [ObservableProperty]
    private bool _isDuplicateGroupExpanded = true;

    [ObservableProperty]
    private bool _isNewGroupExpanded = true;

    [ObservableProperty]
    private string _topBatchCategory;

    [ObservableProperty]
    private string _duplicateGroupCategory;

    [ObservableProperty]
    private string _newGroupCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DuplicateGroupSkip))]
    private bool _duplicateGroupOverwrite;

    public bool DuplicateGroupSkip
    {
        get => !DuplicateGroupOverwrite;
        set
        {
            if (DuplicateGroupOverwrite == !value) return;
            DuplicateGroupOverwrite = !value;
        }
    }

    [ObservableProperty]
    private bool _isBatchOcrRunning;

    [ObservableProperty]
    private string _ocrStatusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReady))]
    private bool _isPreparing;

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

    public bool IsReady => !IsPreparing;

    public bool HasDuplicateItems => DuplicateItems.Count > 0;
    public bool HasNewItems => NewItems.Count > 0;
    public bool HasAnyChecked => DuplicateItems.Any(i => i.IsChecked) || NewItems.Any(i => i.IsChecked);
    public bool HasDuplicateChecked => DuplicateItems.Any(i => i.IsChecked);
    public bool HasNewChecked => NewItems.Any(i => i.IsChecked);

    partial void OnIsAllCheckedChanged(bool value)
    {
        if (_suppressGroupSync) return;
        _suppressGroupSync = true;
        foreach (var item in DuplicateItems) item.IsChecked = value;
        foreach (var item in NewItems) item.IsChecked = value;
        IsDuplicateGroupChecked = value;
        IsNewGroupChecked = value;
        _suppressGroupSync = false;
        SyncSelectionCounts();
    }

    partial void OnIsDuplicateGroupCheckedChanged(bool value)
    {
        if (_suppressGroupSync) return;
        _suppressGroupSync = true;
        foreach (var item in DuplicateItems) item.IsChecked = value;
        _suppressGroupSync = false;
        SyncSelectionCounts();
    }

    partial void OnIsNewGroupCheckedChanged(bool value)
    {
        if (_suppressGroupSync) return;
        _suppressGroupSync = true;
        foreach (var item in NewItems) item.IsChecked = value;
        _suppressGroupSync = false;
        SyncSelectionCounts();
    }

    partial void OnDuplicateGroupOverwriteChanged(bool value)
    {
        foreach (var item in DuplicateItems)
            item.OverwriteDuplicate = value;
    }

    public bool TryAddCategory(string? rawName, out string trimmed)
    {
        var candidate = (rawName ?? string.Empty).Trim();
        if (!FileNameValidator.IsValidCategoryName(candidate))
        {
            trimmed = candidate;
            return false;
        }

        var existing = Categories.FirstOrDefault(c => c.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            trimmed = existing;
            return true;
        }

        Categories.Add(candidate);
        TopBatchCategory = candidate;
        trimmed = candidate;
        return true;
    }

    public void ApplyCategoryToChecked(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        var targets = DuplicateItems.Where(i => i.IsChecked && i.CanEdit)
            .Concat(NewItems.Where(i => i.IsChecked))
            .ToList();
        foreach (var item in targets)
            item.Category = category;
    }

    public void ApplyCategoryToDuplicateChecked(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        foreach (var item in DuplicateItems.Where(i => i.IsChecked && i.CanEdit).ToList())
            item.Category = category;
    }

    public void ApplyCategoryToNewChecked(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        foreach (var item in NewItems.Where(i => i.IsChecked).ToList())
            item.Category = category;
    }

    public void RemoveChecked()
    {
        foreach (var item in DuplicateItems.Where(i => i.IsChecked).ToList())
            DuplicateItems.Remove(item);
        foreach (var item in NewItems.Where(i => i.IsChecked).ToList())
            NewItems.Remove(item);
        SyncGroupStates();
        SyncSelectionCounts();
    }

    public void RemoveItem(BatchImportItemViewModel item)
    {
        DuplicateItems.Remove(item);
        NewItems.Remove(item);
        SyncGroupStates();
        SyncSelectionCounts();
    }

    public async Task RunOcrForItemAsync(BatchImportItemViewModel item, CancellationToken ct)
    {
        if (!item.CanEdit || item.IsOcrRunning) return;
        item.IsOcrRunning = true;
        try
        {
            var res = await _ocrService.RecognizeAsync(item.SourcePath, item.Title, ct);
            if (ct.IsCancellationRequested) return;

            item.LastOcrStatus = res.Status;
            item.OcrElapsedSeconds = res.Elapsed.TotalSeconds;

            if (res.Status == OcrStatus.Success && !string.IsNullOrWhiteSpace(res.Text))
            {
                var processed = OcrTextPostProcessor.Apply(
                    res.Text,
                    OcrRemoveSpaces,
                    OcrRemoveEnglishPunctuation,
                    OcrRemoveChinesePunctuation,
                    OcrRemoveEnglishLetters,
                    OcrRemoveDigits);
                item.Title = BatchImportItemViewModel.SanitizeTitle(processed);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            item.LastOcrStatus = OcrStatus.Failed;
            item.OcrElapsedSeconds = null;
        }
        finally
        {
            item.IsOcrRunning = false;
        }
    }

    public async Task RunBatchOcrAsync(IReadOnlyList<BatchImportItemViewModel> targets, CancellationToken ct)
    {
        var list = targets.Where(t => t.CanEdit).ToList();
        if (list.Count == 0 || IsBatchOcrRunning) return;

        IsBatchOcrRunning = true;
        var sw = Stopwatch.StartNew();
        int done = 0;
        int total = list.Count;
        OcrStatusText = _formatOcrProgress($"{done}/{total} · {sw.Elapsed.TotalSeconds:F2} s");

        try
        {
            foreach (var item in list)
            {
                if (ct.IsCancellationRequested) break;
                await RunOcrForItemAsync(item, ct);
                done++;
                OcrStatusText = _formatOcrProgress($"{done}/{total} · {sw.Elapsed.TotalSeconds:F2} s");
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            sw.Stop();
            OcrStatusText = _formatOcrProgress($"{done}/{total} · {sw.Elapsed.TotalSeconds:F2} s");
            IsBatchOcrRunning = false;
        }
    }

    public IReadOnlyList<BatchImportItemViewModel> GetCheckedEditableItems() =>
        DuplicateItems.Where(i => i.IsChecked && i.CanEdit)
            .Concat(NewItems.Where(i => i.IsChecked))
            .ToList();

    public IReadOnlyList<BatchImportItemViewModel> GetCheckedDuplicateEditableItems() =>
        DuplicateItems.Where(i => i.IsChecked && i.CanEdit).ToList();

    public IReadOnlyList<BatchImportItemViewModel> GetCheckedNewItems() =>
        NewItems.Where(i => i.IsChecked).ToList();

    public IReadOnlyList<BatchImportItemSpec> BuildSpecs() =>
        DuplicateItems.Concat(NewItems)
            .Select(i => new BatchImportItemSpec(
                i.SourcePath,
                i.Hash,
                i.Extension,
                i.Category,
                BatchImportItemViewModel.SanitizeTitle(i.Title),
                i.IsDuplicate && i.OverwriteDuplicate))
            .ToList();

    public IReadOnlyList<BatchMoveItemSpec> BuildMoveSpecs() =>
        DuplicateItems.Concat(NewItems)
            .Where(i => i.SourceMeme != null)
            .Select(i => new BatchMoveItemSpec(
                i.SourceMeme!,
                i.Category,
                BatchImportItemViewModel.SanitizeTitle(i.Title),
                i.IsDuplicate && i.OverwriteDuplicate))
            .ToList();

    private void OnItemCategoryChanged(BatchImportItemViewModel item)
    {
        ClassifyItem(item);
        SyncGroupStates();
        SyncSelectionCounts();
    }

    private void ClassifyItem(BatchImportItemViewModel item, bool isNewItem = false)
    {
        void PlaceIn(ObservableCollection<BatchImportItemViewModel> target, ObservableCollection<BatchImportItemViewModel> other)
        {
            if (isNewItem)
            {
                target.Add(item);
                return;
            }
            if (other.Contains(item)) other.Remove(item);
            if (!target.Contains(item)) target.Add(item);
        }

        if (IsBatchRenameMode)
        {
            item.IsDuplicate = true;
            item.ExistingTitle = item.Title;
            item.OverwriteDuplicate = DuplicateGroupOverwrite;
            PlaceIn(DuplicateItems, NewItems);
            return;
        }

        if (IsBatchMoveMode && item.SourceMeme != null &&
            string.Equals(item.Category, item.SourceMeme.Category, StringComparison.OrdinalIgnoreCase))
        {
            item.IsDuplicate = false;
            item.ExistingTitle = null;
            item.OverwriteDuplicate = false;
            PlaceIn(NewItems, DuplicateItems);
            return;
        }

        var existing = _duplicateLookup(item.Category, item.FileName);
        if (existing != null)
        {
            item.IsDuplicate = true;
            item.ExistingTitle = string.IsNullOrWhiteSpace(existing.Title) ? existing.FileName : existing.Title;
            item.OverwriteDuplicate = DuplicateGroupOverwrite;
            PlaceIn(DuplicateItems, NewItems);
        }
        else
        {
            item.IsDuplicate = false;
            item.ExistingTitle = null;
            item.OverwriteDuplicate = false;
            PlaceIn(NewItems, DuplicateItems);
        }
    }

    private void SyncGroupStates()
    {
        OnPropertyChanged(nameof(HasDuplicateItems));
        OnPropertyChanged(nameof(HasNewItems));
    }

    private void SyncSelectionCounts()
    {
        if (_suppressGroupSync) return;
        _suppressGroupSync = true;
        IsDuplicateGroupChecked = DuplicateItems.Count > 0 && DuplicateItems.All(i => i.IsChecked);
        IsNewGroupChecked = NewItems.Count > 0 && NewItems.All(i => i.IsChecked);
        IsAllChecked = (DuplicateItems.Count + NewItems.Count) > 0
            && DuplicateItems.All(i => i.IsChecked)
            && NewItems.All(i => i.IsChecked);
        _suppressGroupSync = false;

        OnPropertyChanged(nameof(HasAnyChecked));
        OnPropertyChanged(nameof(HasDuplicateChecked));
        OnPropertyChanged(nameof(HasNewChecked));
        SelectionSynced?.Invoke();
    }
}
