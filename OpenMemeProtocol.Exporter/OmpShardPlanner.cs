using System.Security.Cryptography;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Exporter;

internal sealed record PreparedExportItem(
    OmpItem ManifestItem,
    OmpMediaSource? MediaSource,
    long EstimatedPackageOverheadBytes);

internal sealed record ExportShard(
    int PartNumber,
    IReadOnlyList<OmpCategory> Categories,
    IReadOnlyList<PreparedExportItem> Items);

internal static class OmpShardPlanner
{
    private const long EstimatedManifestHeaderBytes = 512;
    private const long EstimatedItemJsonBytes = 512;
    private const long EstimatedZipEntryOverheadBytes = 128;

    public static IReadOnlyList<ExportShard> PlanShards(
        IReadOnlyList<OmpCategory> allCategories,
        IReadOnlyList<PreparedExportItem> allItems,
        long? maxPackageSizeBytes)
    {
        if (allCategories.Count == 0 && allItems.Count == 0)
        {
            throw new OmpPackageException(
                "A3.6",
                "Cannot export an empty OMP package (0 categories and 0 items).");
        }

        var categoryMap = new Dictionary<string, OmpCategory>(StringComparer.Ordinal);
        foreach (var cat in allCategories)
            categoryMap.TryAdd(cat.Name, cat);

        // Categories-only package
        if (allItems.Count == 0)
        {
            return [new ExportShard(1, allCategories, Array.Empty<PreparedExportItem>())];
        }

        bool splitBySize = maxPackageSizeBytes.HasValue && maxPackageSizeBytes.Value > 0;
        long sizeCap = splitBySize ? maxPackageSizeBytes!.Value : long.MaxValue;

        if (!splitBySize && allItems.Count <= OmpConstants.DefaultMaxItemsPerPackage && allCategories.Count <= OmpConstants.DefaultMaxCategoriesPerPackage)
        {
            return [new ExportShard(1, allCategories, allItems)];
        }

        // Group items so empty-category items come first, then grouped by first category (keeping same-category items together).
        var orderedItems = allItems
            .OrderBy(i => i.ManifestItem.Categories.Count == 0 ? 0 : 1)
            .ThenBy(i => i.ManifestItem.Categories.Count == 0 ? string.Empty : i.ManifestItem.Categories[0].Name, StringComparer.Ordinal)
            .ThenBy(i => i.ManifestItem.Index ?? long.MaxValue)
            .ToList();

        var shards = new List<ExportShard>();
        var currentItems = new List<PreparedExportItem>();
        var currentCategories = new Dictionary<string, OmpCategory>(StringComparer.Ordinal);
        long currentEstimatedBytes = EstimatedManifestHeaderBytes;

        // Track categories that have no items so they are placed in the first shard.
        var referencedCategoryNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in orderedItems)
        {
            foreach (var c in item.ManifestItem.Categories)
                referencedCategoryNames.Add(c.Name);
        }

        var unreferencedCategories = allCategories
            .Where(c => !referencedCategoryNames.Contains(c.Name))
            .ToList();

        foreach (var emptyCat in unreferencedCategories)
        {
            currentCategories.TryAdd(emptyCat.Name, emptyCat);
        }

        foreach (var item in orderedItems)
        {
            long itemCost = item.ManifestItem.Size + EstimatedItemJsonBytes + EstimatedZipEntryOverheadBytes;
            int newCatCount = 0;
            foreach (var cRef in item.ManifestItem.Categories)
            {
                if (!currentCategories.ContainsKey(cRef.Name))
                    newCatCount++;
            }

            bool exceedsSize = currentItems.Count > 0 && splitBySize && (currentEstimatedBytes + itemCost > sizeCap);
            bool exceedsItemCap = currentItems.Count >= OmpConstants.DefaultMaxItemsPerPackage;
            bool exceedsCatCap = currentCategories.Count + newCatCount > OmpConstants.DefaultMaxCategoriesPerPackage;

            if (exceedsSize || exceedsItemCap || exceedsCatCap)
            {
                FlushShard(shards, currentCategories, currentItems);
                currentItems = new List<PreparedExportItem>();
                currentCategories = new Dictionary<string, OmpCategory>(StringComparer.Ordinal);
                currentEstimatedBytes = EstimatedManifestHeaderBytes;
            }

            foreach (var cRef in item.ManifestItem.Categories)
            {
                if (categoryMap.TryGetValue(cRef.Name, out var declared))
                    currentCategories.TryAdd(cRef.Name, declared);
                else
                    currentCategories.TryAdd(cRef.Name, new OmpCategory { Name = cRef.Name });
            }

            currentItems.Add(item);
            currentEstimatedBytes += itemCost;
        }

        if (currentItems.Count > 0 || currentCategories.Count > 0)
        {
            FlushShard(shards, currentCategories, currentItems);
        }

        if (shards.Count > OmpConstants.MaxSplitParts)
        {
            throw new OmpPackageException(
                "EXPORT_PART_LIMIT",
                $"Export requires {shards.Count} parts, exceeding the maximum allowed {OmpConstants.MaxSplitParts} parts.");
        }

        return shards;
    }

    private static void FlushShard(
        List<ExportShard> shards,
        Dictionary<string, OmpCategory> currentCategories,
        List<PreparedExportItem> currentItems)
    {
        var sortedCats = currentCategories.Values
            .OrderBy(c => c.Index ?? long.MaxValue)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();

        shards.Add(new ExportShard(shards.Count + 1, sortedCats, currentItems));
    }
}
