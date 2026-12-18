using System.Globalization;
using System.Text.Json;
using MemeManager.Infrastructure;
using MemeManager.Models;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Exporter;
using OpenMemeProtocol.Importer;

namespace MemeManager.Services;

public enum OmpDuplicatePolicy
{
    Skip = 0,
    FillEmptyMetadata = 1,
    OverwriteMetadata = 2
}

public enum OmpCategoryMergePolicy
{
    CreateMissingOnly = 0,
    FillEmptyAttributes = 1,
    OverwriteExisting = 2
}

public enum OmpImportItemStatus
{
    New = 0,
    ExistingDuplicate = 1
}

public sealed record OmpImportSelection(
    OmpItem Item,
    string TargetCategory,
    string Title,
    OmpDuplicatePolicy DuplicatePolicy,
    bool ImportMetadata);

public sealed record OmpCommitResult(
    ImportResult ImportResult,
    int AppliedCategoryCount,
    IReadOnlyList<string> CreatedCategories);

public sealed class OmpPackageService
{
    private readonly MemeDataEngine _engine;
    private readonly OmpExporter _exporter = new();
    private readonly OmpImporter _importer = new();

    public OmpPackageService(MemeDataEngine engine)
    {
        _engine = engine;
    }

    public async Task<OmpExportResult> ExportToOmpAsync(
        IReadOnlyList<MemeModel> memes,
        OmpExportOptions options,
        OmpProfile profile,
        string generator,
        bool includeAllCategories = false,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memes);
        ArgumentNullException.ThrowIfNull(options);

        var existingCategories = _engine.GetCategories();
        var categoryOrderMap = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < existingCategories.Count; i++)
            categoryOrderMap[existingCategories[i]] = i;

        var usedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var meme in memes)
        {
            if (!string.IsNullOrWhiteSpace(meme.Category))
                usedCategories.Add(meme.Category);
        }

        if (includeAllCategories)
        {
            foreach (var cat in existingCategories)
                usedCategories.Add(cat);
        }

        var ompCategories = usedCategories
            .Select(name => new OmpCategory
            {
                Name = name,
                Index = categoryOrderMap.TryGetValue(name, out long idx) ? idx : null
            })
            .OrderBy(c => c.Index ?? long.MaxValue)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();

        var localPathByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ompItems = new List<OmpExportItem>(memes.Count);
        foreach (var meme in memes)
        {
            if (string.IsNullOrWhiteSpace(meme.Hash) || string.IsNullOrWhiteSpace(meme.LocalPath) || !File.Exists(meme.LocalPath))
                continue;

            localPathByHash.TryAdd(meme.Hash, meme.LocalPath);

            var catRefs = new List<OmpItemCategoryRef>();
            if (!string.IsNullOrWhiteSpace(meme.Category))
            {
                catRefs.Add(new OmpItemCategoryRef
                {
                    Name = meme.Category,
                    Index = meme.Priority
                });
            }

            ompItems.Add(new OmpExportItem
            {
                Name = meme.Title ?? string.Empty,
                Sha256 = meme.Hash.ToLowerInvariant(),
                Extension = meme.Extension,
                Index = meme.Priority,
                Categories = catRefs,
                Tags = meme.Tags?.ToList() ?? new List<string>(),
                Metadata = new OmpMetadataComponent
                {
                    ImportedAt = meme.DateAdded.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    UseCount = Math.Max(0, meme.UsageCount)
                },
                Media = OmpMediaSource.FromFile(meme.LocalPath)
            });
        }

        options.MediaResolver ??= (sha256, _) =>
        {
            if (localPathByHash.TryGetValue(sha256, out string? path) && File.Exists(path))
                return ValueTask.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true));
            throw new FileNotFoundException($"Media file for hash '{sha256}' not found.");
        };

        var request = new OmpExportRequest
        {
            Profile = profile,
            Generator = generator,
            Categories = ompCategories,
            Items = ompItems
        };

        IProgress<OmpProgress>? ompProgress = progress is null
            ? null
            : new Progress<OmpProgress>(p =>
                progress.Report(new BatchProgress((uint)Math.Max(0, p.ProcessedCount), (uint)Math.Max(0, p.TotalCount), p.CurrentTarget)));

        return await _exporter.ExportAsync(request, options, ompProgress, ct).ConfigureAwait(false);
    }

    public async Task<OmpInspectResult> InspectOmpAsync(
        IReadOnlyList<string> packagePaths,
        OmpImportOptions? options = null,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        IProgress<OmpProgress>? ompProgress = progress is null
            ? null
            : new Progress<OmpProgress>(p =>
                progress.Report(new BatchProgress((uint)Math.Max(0, p.ProcessedCount), (uint)Math.Max(0, p.TotalCount), p.CurrentTarget)));

        return await _importer.InspectAsync(packagePaths, options, ompProgress, ct).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<string, OmpImportItemStatus> ClassifyItems(OmpInspectResult inspectResult)
    {
        var existingHashes = new HashSet<string>(
            _engine.GetAllMemes().Select(m => m.Hash),
            StringComparer.OrdinalIgnoreCase);

        var result = new Dictionary<string, OmpImportItemStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in inspectResult.Items)
        {
            result[item.Sha256] = existingHashes.Contains(item.Sha256)
                ? OmpImportItemStatus.ExistingDuplicate
                : OmpImportItemStatus.New;
        }
        return result;
    }

    public async Task<OmpCommitResult> CommitOmpImportAsync(
        OmpInspectResult inspectResult,
        IReadOnlyList<OmpImportSelection> selections,
        OmpCategoryMergePolicy categoryPolicy,
        Action<string>? onCategoryCreated = null,
        IProgress<BatchProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inspectResult);
        ArgumentNullException.ThrowIfNull(selections);

        if (selections.Count == 0)
            return new OmpCommitResult(ImportResult.Empty, 0, Array.Empty<string>());

        var existingCategories = _engine.GetCategories();
        var existingCategorySet = new HashSet<string>(existingCategories, StringComparer.OrdinalIgnoreCase);
        var createdCategories = new List<string>();
        int appliedCategoryCount = 0;

        foreach (var cat in inspectResult.Categories)
        {
            if (string.IsNullOrWhiteSpace(cat.Name))
                continue;

            bool exists = existingCategorySet.Contains(cat.Name);
            if (!exists)
            {
                if (await _engine.AddCategoryAsync(cat.Name).ConfigureAwait(false))
                {
                    existingCategorySet.Add(cat.Name);
                    createdCategories.Add(cat.Name);
                    onCategoryCreated?.Invoke(cat.Name);
                    appliedCategoryCount++;
                }
            }
            else if (categoryPolicy != OmpCategoryMergePolicy.CreateMissingOnly)
            {
                appliedCategoryCount++;
            }
        }

        if (categoryPolicy == OmpCategoryMergePolicy.OverwriteExisting && inspectResult.Categories.Count > 0)
        {
            var currentOrder = _engine.GetCategories().ToList();
            var importedNames = inspectResult.Categories
                .OrderBy(c => c.Index ?? long.MaxValue)
                .Select(c => c.Name)
                .Where(n => existingCategorySet.Contains(n))
                .ToList();

            var mergedOrder = new List<string>(importedNames);
            foreach (var existing in currentOrder)
            {
                if (!mergedOrder.Contains(existing, StringComparer.OrdinalIgnoreCase))
                    mergedOrder.Add(existing);
            }

            await _engine.ReorderCategoriesAsync(mergedOrder).ConfigureAwait(false);
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), "MemeManager_OmpStage_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDir);

        try
        {
            var selectionBySha = selections
                .GroupBy(s => s.Item.Sha256, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var selectedOmpItems = selectionBySha.Values.Select(s => s.Item).ToList();
            var specs = new List<BatchImportItemSpec>(selectedOmpItems.Count);
            var existingHashes = new HashSet<string>(
                _engine.GetAllMemes().Select(m => m.Hash),
                StringComparer.OrdinalIgnoreCase);

            await foreach (var verified in _importer.ReadVerifiedMediaAsync(inspectResult, selectedOmpItems, ct: ct).ConfigureAwait(false))
            {
                await using (verified)
                {
                    if (!selectionBySha.TryGetValue(verified.Item.Sha256, out var sel))
                        continue;

                    bool isDuplicate = existingHashes.Contains(verified.Item.Sha256);
                    if (isDuplicate && sel.DuplicatePolicy == OmpDuplicatePolicy.Skip)
                        continue;

                    string ext = Path.GetExtension(verified.Item.FilePath);
                    if (string.IsNullOrEmpty(ext))
                        ext = ".png";

                    string stagedPath = Path.Combine(stagingDir, $"{verified.Item.Sha256}{ext}");
                    await using (var fs = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                    {
                        await verified.ContentStream.CopyToAsync(fs, 65536, ct).ConfigureAwait(false);
                    }

                    bool overwrite = isDuplicate && sel.DuplicatePolicy == OmpDuplicatePolicy.OverwriteMetadata;
                    string effectiveTitle = string.IsNullOrWhiteSpace(sel.Title)
                        ? Path.GetFileNameWithoutExtension(verified.Item.FilePath)
                        : sel.Title;

                    specs.Add(new BatchImportItemSpec(
                        stagedPath,
                        verified.Item.Sha256,
                        ext,
                        string.IsNullOrWhiteSpace(sel.TargetCategory) ? "Default" : sel.TargetCategory,
                        effectiveTitle,
                        overwrite));
                }
            }

            if (specs.Count == 0)
                return new OmpCommitResult(ImportResult.Empty, appliedCategoryCount, createdCategories);

            var importResult = await _engine.ImportBatchSpecsAsync(
                specs,
                progress,
                created =>
                {
                    createdCategories.Add(created);
                    onCategoryCreated?.Invoke(created);
                }).ConfigureAwait(false);

            return new OmpCommitResult(importResult, appliedCategoryCount, createdCategories);
        }
        finally
        {
            TryDeleteDirectoryQuietly(stagingDir);
        }
    }

    private static void TryDeleteDirectoryQuietly(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }
}
