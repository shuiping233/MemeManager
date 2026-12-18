using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Exporter;

public sealed class OmpExporter
{
    public async Task<OmpExportResult> ExportAsync(
        OmpExportRequest request,
        OmpExportOptions options,
        IProgress<OmpProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);

        return await ExportCoreAsync(
            request.Profile,
            request.Generator,
            request.CreatedAt,
            request.Components,
            request.HeaderExtra,
            request.Categories,
            request.Items,
            options,
            progress,
            ct).ConfigureAwait(false);
    }

    public async Task<OmpExportResult> ExportAsync(
        OmpProfile profile,
        string generator,
        IReadOnlyList<OmpCategory> categories,
        IAsyncEnumerable<OmpExportItem> items,
        OmpExportOptions options,
        DateTimeOffset? createdAt = null,
        Dictionary<string, string>? components = null,
        Dictionary<string, JsonElement>? headerExtra = null,
        IProgress<OmpProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);

        var collected = new List<OmpExportItem>();
        await foreach (var item in items.WithCancellation(ct).ConfigureAwait(false))
        {
            collected.Add(item);
        }

        return await ExportCoreAsync(
            profile,
            generator,
            createdAt,
            components,
            headerExtra,
            categories,
            collected,
            options,
            progress,
            ct).ConfigureAwait(false);
    }

    private static async Task<OmpExportResult> ExportCoreAsync(
        OmpProfile profile,
        string generator,
        DateTimeOffset? createdAt,
        Dictionary<string, string>? components,
        Dictionary<string, JsonElement>? headerExtra,
        IReadOnlyList<OmpCategory> rawCategories,
        IReadOnlyList<OmpExportItem> rawItems,
        OmpExportOptions options,
        IProgress<OmpProgress>? progress,
        CancellationToken ct)
    {
        var warnings = new List<OmpDiagnostic>();
        var categories = NormalizeCategories(rawCategories, warnings);
        var preparedItems = await PrepareItemsAsync(rawItems, profile, options, warnings, progress, ct).ConfigureAwait(false);

        var shards = OmpShardPlanner.PlanShards(categories, preparedItems, options.MaxPackageSizeBytes);
        bool isSplit = shards.Count > 1;
        if (isSplit && !string.IsNullOrWhiteSpace(options.OutputFilePath))
        {
            throw new OmpPackageException(
                "EXPORT_SINGLE_PATH_SPLIT",
                "Cannot split into multiple packages when OutputFilePath is explicitly fixed.");
        }

        var header = BuildHeader(profile, generator, createdAt, components, headerExtra);
        var exportedPackages = new List<OmpExportedPackageInfo>(shards.Count);
        int processedSoFar = 0;

        for (int i = 0; i < shards.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var shard = shards[i];
            string targetPath = ResolveTargetPath(options, shard.PartNumber, isSplit);

            long byteSize = await OmpPackageWriter.WritePackageAsync(
                targetPath,
                header,
                shard,
                options.CompressManifest,
                (item, token) => OpenMediaStreamAsync(item, options, token),
                progress,
                processedSoFar,
                preparedItems.Count,
                ct).ConfigureAwait(false);

            processedSoFar += shard.Items.Count;
            exportedPackages.Add(new OmpExportedPackageInfo(
                shard.PartNumber,
                targetPath,
                Path.GetFileName(targetPath),
                byteSize,
                shard.Items.Count,
                shard.Categories.Count));
        }

        return new OmpExportResult
        {
            TotalBytes = exportedPackages.Sum(p => p.ByteSize),
            TotalItems = preparedItems.Count,
            TotalCategories = categories.Count,
            Packages = exportedPackages,
            Warnings = warnings
        };
    }

    private static OmpHeader BuildHeader(
        OmpProfile profile,
        string generator,
        DateTimeOffset? createdAt,
        Dictionary<string, string>? components,
        Dictionary<string, JsonElement>? headerExtra)
    {
        var comps = components is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(components, StringComparer.Ordinal);

        comps.TryAdd(OmpConstants.ComponentMetadata, OmpConstants.ProtocolVersion);

        return new OmpHeader
        {
            Type = "header",
            OmpVersion = OmpConstants.ProtocolVersion,
            Mode = OmpConstants.ContainerModePacked,
            Profile = profile.ToWireValue(),
            Generator = string.IsNullOrWhiteSpace(generator) ? "OpenMemeProtocol.Exporter/1.0.0" : generator,
            CreatedAt = (createdAt ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Components = comps,
            Extra = headerExtra ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        };
    }

    private static List<OmpCategory> NormalizeCategories(
        IReadOnlyList<OmpCategory> rawCategories,
        List<OmpDiagnostic> warnings)
    {
        var map = new Dictionary<string, OmpCategory>(StringComparer.Ordinal);
        foreach (var cat in rawCategories)
        {
            string name = OmpValidation.NormalizeTextNfc(cat.Name);
            if (string.IsNullOrEmpty(name))
            {
                warnings.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B3.1", "Skipped category with empty name."));
                continue;
            }

            if (map.ContainsKey(name))
                warnings.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B5.2", $"Duplicate category '{name}' deduplicated.", name));

            map[name] = new OmpCategory
            {
                Type = "category",
                Name = name,
                Index = cat.Index is >= 0 ? cat.Index : null,
                Extra = cat.Extra ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            };
        }

        return map.Values
            .OrderBy(c => c.Index ?? long.MaxValue)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static async Task<List<PreparedExportItem>> PrepareItemsAsync(
        IReadOnlyList<OmpExportItem> rawItems,
        OmpProfile profile,
        OmpExportOptions options,
        List<OmpDiagnostic> warnings,
        IProgress<OmpProgress>? progress,
        CancellationToken ct)
    {
        var result = new List<PreparedExportItem>(rawItems.Count);
        var seenHashes = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < rawItems.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = rawItems[i];

            (string sha256, long size, OmpMediaKind mediaKind) = await ProbeMediaAsync(src, options, ct).ConfigureAwait(false);
            if (size <= 0 || size > OmpConstants.DefaultMaxImageBytes)
            {
                warnings.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.3", $"Skipped item '{src.Name}' due to invalid size {size}.", src.Name));
                continue;
            }

            if (mediaKind == OmpMediaKind.DangerousBlocked ||
                (options.StrictMediaValidation && !OmpMediaFormat.IsAllowedStandardMedia(mediaKind)))
            {
                warnings.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.3", $"Skipped item '{src.Name}' due to disallowed media format ({mediaKind}).", src.Name));
                continue;
            }

            if (!seenHashes.Add(sha256))
            {
                warnings.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B5.1", $"Duplicate item sha256 '{sha256}' skipped during export.", sha256));
                continue;
            }

            string ext = NormalizeExtension(src.Extension, src.Media?.FilePath);
            string filePath = $"{OmpConstants.ImagesDirectoryPrefix}{sha256}{ext}";

            var extra = src.Extra is null
                ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                : new Dictionary<string, JsonElement>(src.Extra, StringComparer.Ordinal);

            if (profile == OmpProfile.Backup && src.Metadata is not null)
                extra[OmpConstants.ComponentMetadata] = JsonSerializer.SerializeToElement(src.Metadata, OmpJsonContext.Default.OmpMetadataComponent);

            if (src.Source is not null)
                extra[OmpConstants.ComponentSource] = JsonSerializer.SerializeToElement(src.Source, OmpJsonContext.Default.OmpSourceComponent);

            var categories = NormalizeItemCategories(src.Categories);
            var tags = src.Tags
                .Select(OmpValidation.NormalizeTextNfc)
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var manifestItem = new OmpItem
            {
                Type = "item",
                Name = OmpValidation.NormalizeTextNfc(src.Name),
                FilePath = filePath,
                Size = size,
                Sha256 = sha256,
                Index = src.Index is >= 0 ? src.Index : null,
                Categories = categories,
                Tags = tags,
                Extra = extra
            };

            result.Add(new PreparedExportItem(manifestItem, src.Media, size));
            progress?.Report(new OmpProgress("Preparing", i + 1, rawItems.Count, manifestItem.Name));
        }

        return result;
    }

    private static List<OmpItemCategoryRef> NormalizeItemCategories(List<OmpItemCategoryRef> refs)
    {
        var map = new Dictionary<string, OmpItemCategoryRef>(StringComparer.Ordinal);
        foreach (var r in refs)
        {
            string name = OmpValidation.NormalizeTextNfc(r.Name);
            if (string.IsNullOrEmpty(name))
                continue;
            map[name] = new OmpItemCategoryRef
            {
                Name = name,
                Index = r.Index is >= 0 ? r.Index : null
            };
        }
        return map.Values.ToList();
    }

    private static string NormalizeExtension(string? ext, string? sourcePath)
    {
        string candidate = string.IsNullOrWhiteSpace(ext) && !string.IsNullOrWhiteSpace(sourcePath)
            ? Path.GetExtension(sourcePath)
            : ext ?? string.Empty;

        if (string.IsNullOrWhiteSpace(candidate))
            return string.Empty;

        candidate = candidate.Trim().ToLowerInvariant();
        if (!candidate.StartsWith('.'))
            candidate = "." + candidate;

        return candidate.Length is >= 2 and <= 17 && candidate.Skip(1).All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            ? candidate
            : string.Empty;
    }

    private static async Task<(string Sha256, long Size, OmpMediaKind Kind)> ProbeMediaAsync(
        OmpExportItem item,
        OmpExportOptions options,
        CancellationToken ct)
    {
        await using var stream = await OpenRawMediaStreamAsync(item.Media, item.Sha256, options.MediaResolver, ct).ConfigureAwait(false);
        byte[] headerBuf = new byte[32];
        int headerRead = 0;
        long totalBytes = 0;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];

        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (headerRead < headerBuf.Length)
            {
                int toCopy = Math.Min(read, headerBuf.Length - headerRead);
                Buffer.BlockCopy(buffer, 0, headerBuf, headerRead, toCopy);
                headerRead += toCopy;
            }
            hasher.AppendData(buffer, 0, read);
            totalBytes += read;
        }

        string actualHash = Convert.ToHexStringLower(hasher.GetHashAndReset());
        if (!string.IsNullOrWhiteSpace(item.Sha256))
        {
            string expected = item.Sha256.Trim().ToLowerInvariant();
            if (!string.Equals(expected, actualHash, StringComparison.Ordinal))
                throw new OmpPackageException("B4.2", $"Item '{item.Name}' SHA-256 mismatch: expected {expected}, got {actualHash}.");
        }

        var kind = OmpMediaFormat.DetectFromHeader(headerBuf.AsSpan(0, headerRead));
        return (actualHash, totalBytes, kind);
    }

    private static ValueTask<Stream> OpenMediaStreamAsync(
        PreparedExportItem item,
        OmpExportOptions options,
        CancellationToken ct)
    {
        return OpenRawMediaStreamAsync(item.MediaSource, item.ManifestItem.Sha256, options.MediaResolver, ct);
    }

    private static async ValueTask<Stream> OpenRawMediaStreamAsync(
        OmpMediaSource? source,
        string? sha256,
        Func<string, CancellationToken, ValueTask<Stream>>? globalResolver,
        CancellationToken ct)
    {
        if (source?.FilePath is not null)
            return new FileStream(source.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);

        if (source?.Bytes is { } mem)
            return new MemoryStream(mem.ToArray(), writable: false);

        if (source?.StreamFactory is not null)
            return await source.StreamFactory(ct).ConfigureAwait(false);

        if (source?.Sha256Resolver is not null && !string.IsNullOrWhiteSpace(sha256))
            return await source.Sha256Resolver(sha256, ct).ConfigureAwait(false);

        if (globalResolver is not null && !string.IsNullOrWhiteSpace(sha256))
            return await globalResolver(sha256, ct).ConfigureAwait(false);

        throw new InvalidOperationException("No media source or MediaResolver provided for export item.");
    }

    private static string ResolveTargetPath(OmpExportOptions options, int partNumber, bool isSplit)
    {
        if (!isSplit && !string.IsNullOrWhiteSpace(options.OutputFilePath))
            return Path.GetFullPath(options.OutputFilePath);

        if (string.IsNullOrWhiteSpace(options.OutputDirectory))
            throw new ArgumentException("OutputDirectory is required when OutputFilePath is not specified.", nameof(options));

        string baseName = string.IsNullOrWhiteSpace(options.BaseFileName) ? "export" : options.BaseFileName.Trim();
        if (baseName.EndsWith(OmpConstants.PackageExtension, StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^OmpConstants.PackageExtension.Length];

        string fileName = isSplit
            ? OmpValidation.FormatSplitPartFileName(baseName, partNumber)
            : baseName + OmpConstants.PackageExtension;

        return Path.Combine(Path.GetFullPath(options.OutputDirectory), fileName);
    }
}
