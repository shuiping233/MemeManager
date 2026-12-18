using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Importer;

public sealed class OmpImporter
{
    public async Task<OmpInspectResult> InspectAsync(
        IReadOnlyList<string> packagePaths,
        OmpImportOptions? options = null,
        IProgress<OmpProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packagePaths);
        if (packagePaths.Count == 0)
            throw new ArgumentException("At least one package path is required.", nameof(packagePaths));

        options ??= new OmpImportOptions();
        EnsureSupportedOptions(options);

        OmpHeader? primaryHeader = null;
        OmpProfile primaryProfile = OmpProfile.Shared;
        var categories = new Dictionary<string, OmpCategory>(StringComparer.Ordinal);
        var items = new Dictionary<string, OmpItem>(StringComparer.Ordinal);
        var locations = new Dictionary<string, OmpImportedItemLocation>(StringComparer.Ordinal);
        var diagnostics = new List<OmpDiagnostic>();

        await foreach (var ev in StreamInspectAsync(packagePaths, options, progress, ct).ConfigureAwait(false))
        {
            switch (ev.Kind)
            {
                case OmpManifestEventKind.HeaderParsed when ev.Header is not null:
                    if (primaryHeader is null)
                    {
                        primaryHeader = ev.Header;
                        OmpProfileExtensions.TryParse(ev.Header.Profile, out primaryProfile);
                    }
                    break;
                case OmpManifestEventKind.CategoryParsed when ev.Category is not null:
                    categories[ev.Category.Name] = ev.Category;
                    break;
                case OmpManifestEventKind.ItemParsed when ev.Item is not null && ev.Location is not null:
                    items[ev.Item.Sha256] = ev.Item;
                    locations[ev.Item.Sha256] = ev.Location;
                    break;
                case OmpManifestEventKind.DiagnosticRaised when ev.Diagnostic is not null:
                    diagnostics.Add(ev.Diagnostic);
                    break;
            }
        }

        var sortedCategories = categories.Values
            .OrderBy(c => c.Index ?? long.MaxValue)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .ToList();

        var sortedItems = items.Values
            .OrderBy(i => i.Index ?? long.MaxValue)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToList();

        return new OmpInspectResult
        {
            PrimaryHeader = primaryHeader ?? new OmpHeader(),
            Profile = primaryProfile,
            PackagePaths = packagePaths.ToList(),
            Categories = sortedCategories,
            Items = sortedItems,
            ItemLocations = locations,
            Diagnostics = diagnostics
        };
    }

    public async IAsyncEnumerable<OmpManifestEvent> StreamInspectAsync(
        IReadOnlyList<string> packagePaths,
        OmpImportOptions? options = null,
        IProgress<OmpProgress>? progress = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(packagePaths);
        if (packagePaths.Count == 0)
            throw new ArgumentException("At least one package path is required.", nameof(packagePaths));

        options ??= new OmpImportOptions();
        EnsureSupportedOptions(options);

        for (int p = 0; p < packagePaths.Count; p++)
        {
            ct.ThrowIfCancellationRequested();
            string packagePath = Path.GetFullPath(packagePaths[p]);
            yield return new OmpManifestEvent(OmpManifestEventKind.PackageStarted, packagePath);

            await using var fs = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            OmpZipContainerValidator.ValidatePackageStream(fs, packagePath, options, out var imageEntries);

            fs.Position = 0;
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
            var manifestEntry = archive.GetEntry(OmpConstants.ManifestEntryName)
                ?? throw new OmpPackageException("A1.11", $"Archive '{packagePath}' is missing manifest.jsonl.");

            await using var manifestStream = manifestEntry.Open();

            OmpHeader? header = null;
            var invalidComponents = new HashSet<string>(StringComparer.Ordinal);
            var packageCategoryNames = new HashSet<string>(StringComparer.Ordinal);
            var packageItemHashes = new HashSet<string>(StringComparer.Ordinal);
            int validEntityCount = 0;
            int totalRawEntities = 0;

            await foreach (var rawLine in OmpManifestReader.ReadLinesBoundedAsync(manifestStream, options.MaxManifestBytes, ct).ConfigureAwait(false))
            {
                if (rawLine.TooLong)
                {
                    if (header is null)
                        throw new OmpPackageException("A3.3", $"Header line in '{packagePath}' exceeds {OmpConstants.MaxManifestLineBytes} bytes.");

                    yield return new OmpManifestEvent(
                        OmpManifestEventKind.DiagnosticRaised,
                        packagePath,
                        Diagnostic: new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B1.3", $"Line {rawLine.LineNumber} exceeded 1 MiB and was skipped.", packagePath));
                    continue;
                }

                if (!OmpManifestReader.TryParseJsonDocument(rawLine.Text!, out var doc, out string? errCode, out string? errMsg))
                {
                    if (header is null)
                        throw new OmpPackageException("A3.3", $"Invalid header JSON in '{packagePath}': {errMsg}");

                    yield return new OmpManifestEvent(
                        OmpManifestEventKind.DiagnosticRaised,
                        packagePath,
                        Diagnostic: new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, errCode!, $"Line {rawLine.LineNumber}: {errMsg}", packagePath));
                    continue;
                }

                using (doc)
                {
                    var root = doc!.RootElement;
                    string? entityType = root.TryGetProperty("$type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                        ? typeEl.GetString()
                        : null;

                    if (header is null)
                    {
                        if (!string.Equals(entityType, "header", StringComparison.Ordinal))
                            throw new OmpPackageException("A3.2", $"First non-empty line in '{packagePath}' must be '$type: header'.");

                        header = ParseAndValidateHeader(root, packagePath, invalidComponents, out var headerDiagnostics);
                        foreach (var diag in headerDiagnostics)
                            yield return new OmpManifestEvent(OmpManifestEventKind.DiagnosticRaised, packagePath, Diagnostic: diag);

                        yield return new OmpManifestEvent(OmpManifestEventKind.HeaderParsed, packagePath, Header: header);
                        continue;
                    }

                    if (string.IsNullOrEmpty(entityType))
                    {
                        yield return new OmpManifestEvent(
                            OmpManifestEventKind.DiagnosticRaised,
                            packagePath,
                            Diagnostic: new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B1.5", $"Line {rawLine.LineNumber} missing valid '$type'.", packagePath));
                        continue;
                    }

                    totalRawEntities++;

                    if (string.Equals(entityType, "category", StringComparison.Ordinal))
                    {
                        var cat = ParseCategory(root, packageCategoryNames, invalidComponents, out var catDiags);
                        foreach (var diag in catDiags)
                            yield return new OmpManifestEvent(OmpManifestEventKind.DiagnosticRaised, packagePath, Diagnostic: diag);

                        if (cat is not null)
                        {
                            validEntityCount++;
                            yield return new OmpManifestEvent(OmpManifestEventKind.CategoryParsed, packagePath, Category: cat);
                        }
                    }
                    else if (string.Equals(entityType, "item", StringComparison.Ordinal))
                    {
                        var item = ParseItem(root, imageEntries, packageItemHashes, options, invalidComponents, out var itemDiags);
                        foreach (var diag in itemDiags)
                            yield return new OmpManifestEvent(OmpManifestEventKind.DiagnosticRaised, packagePath, Diagnostic: diag);

                        if (item is not null)
                        {
                            if (options.VerifyMediaHashesDuringInspect)
                            {
                                var mediaEntry = archive.GetEntry(item.FilePath)!;
                                await using var mediaStream = mediaEntry.Open();
                                var mediaCheck = await VerifyMediaStreamAsync(mediaStream, item, options, ct).ConfigureAwait(false);
                                if (!mediaCheck.IsValid)
                                {
                                    yield return new OmpManifestEvent(
                                        OmpManifestEventKind.DiagnosticRaised,
                                        packagePath,
                                        Diagnostic: mediaCheck.ErrorDiagnostic);
                                    continue;
                                }
                            }

                            validEntityCount++;
                            yield return new OmpManifestEvent(
                                OmpManifestEventKind.ItemParsed,
                                packagePath,
                                Item: item,
                                Location: new OmpImportedItemLocation(packagePath, item.FilePath));
                        }
                    }
                }
            }

            if (header is null)
                throw new OmpPackageException("A3.2", $"Archive '{packagePath}' contains an empty manifest.");

            if (totalRawEntities == 0)
                throw new OmpPackageException("A3.6", $"Archive '{packagePath}' is completely empty (0 categories and 0 items).");

            if (validEntityCount == 0)
                throw new OmpPackageException("A3.7", $"All entities in '{packagePath}' failed validation; zero valid entities remain.");

            progress?.Report(new OmpProgress("Inspecting", p + 1, packagePaths.Count, Path.GetFileName(packagePath)));
            yield return new OmpManifestEvent(OmpManifestEventKind.PackageCompleted, packagePath);
        }
    }

    public async IAsyncEnumerable<OmpVerifiedMedia> ReadVerifiedMediaAsync(
        OmpInspectResult inspectResult,
        IReadOnlyList<OmpItem>? selectedItems = null,
        OmpImportOptions? options = null,
        IProgress<OmpProgress>? progress = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inspectResult);
        options ??= new OmpImportOptions();
        EnsureSupportedOptions(options);

        var itemsToRead = selectedItems ?? inspectResult.Items;
        var openArchives = new Dictionary<string, (FileStream Stream, ZipArchive Archive)>(StringComparer.OrdinalIgnoreCase);

        try
        {
            for (int i = 0; i < itemsToRead.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = itemsToRead[i];
                if (!inspectResult.ItemLocations.TryGetValue(item.Sha256, out var location))
                    throw new OmpPackageException("B2.4", $"No package location found for item '{item.Sha256}'.");

                if (!openArchives.TryGetValue(location.PackagePath, out var handle))
                {
                    var fs = new FileStream(location.PackagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
                    var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
                    handle = (fs, archive);
                    openArchives[location.PackagePath] = handle;
                }

                var entry = handle.Archive.GetEntry(location.EntryName)
                    ?? throw new OmpPackageException("B2.4", $"Missing media entry '{location.EntryName}' in '{location.PackagePath}'.");

                await using var entryStream = entry.Open();
                var verified = await BufferAndVerifyMediaAsync(entryStream, item, options, location.PackagePath, ct).ConfigureAwait(false);
                if (!verified.IsValid)
                    throw new OmpPackageException(verified.ErrorDiagnostic!.Code, verified.ErrorDiagnostic.Message);

                progress?.Report(new OmpProgress("Extracting", i + 1, itemsToRead.Count, item.Name));
                yield return verified.Media!;
            }
        }
        finally
        {
            foreach (var handle in openArchives.Values)
            {
                handle.Archive.Dispose();
                await handle.Stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task<OmpVerifiedMedia> OpenVerifiedMediaAsync(
        OmpInspectResult inspectResult,
        OmpItem item,
        OmpImportOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inspectResult);
        ArgumentNullException.ThrowIfNull(item);
        options ??= new OmpImportOptions();
        EnsureSupportedOptions(options);

        if (!inspectResult.ItemLocations.TryGetValue(item.Sha256, out var location))
            throw new OmpPackageException("B2.4", $"No package location found for item '{item.Sha256}'.");

        await using var fs = new FileStream(location.PackagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.GetEntry(location.EntryName)
            ?? throw new OmpPackageException("B2.4", $"Missing media entry '{location.EntryName}' in '{location.PackagePath}'.");

        await using var entryStream = entry.Open();
        var verified = await BufferAndVerifyMediaAsync(entryStream, item, options, location.PackagePath, ct).ConfigureAwait(false);
        if (!verified.IsValid)
            throw new OmpPackageException(verified.ErrorDiagnostic!.Code, verified.ErrorDiagnostic.Message);

        return verified.Media!;
    }

    private static void EnsureSupportedOptions(OmpImportOptions options)
    {
        if (options.EnableStrictSecurityRecommendations)
            throw new NotImplementedException("Strict security recommendations are not implemented in this version.");
    }

    private static OmpHeader ParseAndValidateHeader(
        JsonElement root,
        string packagePath,
        HashSet<string> invalidComponents,
        out List<OmpDiagnostic> diagnostics)
    {
        diagnostics = new List<OmpDiagnostic>();

        string? versionStr = GetOptionalString(root, "omp_version");
        if (!SemVer.TryParse(versionStr, out var ver) || ver.Major != OmpConstants.SupportedMajorVersion)
            throw new OmpPackageException("A3.4", $"Unsupported or invalid omp_version '{versionStr}' in '{packagePath}'.");

        string mode = GetOptionalString(root, "mode") ?? OmpConstants.ContainerModePacked;
        if (!string.Equals(mode, OmpConstants.ContainerModePacked, StringComparison.Ordinal))
            throw new OmpPackageException("A3.5", $"Unsupported mode '{mode}' in '{packagePath}'.");

        string? generator = GetOptionalString(root, "generator");
        string? createdAt = GetOptionalString(root, "created_at");
        if (string.IsNullOrWhiteSpace(generator) || string.IsNullOrWhiteSpace(createdAt))
            throw new OmpPackageException("A3.3", $"Header in '{packagePath}' is missing required 'generator' or 'created_at'.");

        string rawProfile = GetOptionalString(root, "profile") ?? OmpProfile.Shared.ToWireValue();
        if (!OmpProfileExtensions.TryParse(rawProfile, out var profile))
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C1.6", $"Unknown profile '{rawProfile}' defaulted to 'shared'.", packagePath));
        }

        var components = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("components", out var compEl) && compEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in compEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String || !SemVer.TryParse(prop.Value.GetString(), out var compVer))
                {
                    invalidComponents.Add(prop.Name);
                    diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C3.3", $"Skipped component '{prop.Name}' with invalid SemVer.", prop.Name));
                    continue;
                }

                if (compVer.Major != OmpConstants.SupportedMajorVersion)
                {
                    invalidComponents.Add(prop.Name);
                    diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C3.3", $"Skipped component '{prop.Name}' with unsupported major version {compVer}.", prop.Name));
                    continue;
                }

                components[prop.Name] = compVer.ToString();
            }
        }

        var extra = ParseExtra(root, invalidComponents);

        return new OmpHeader
        {
            Type = "header",
            OmpVersion = ver.ToString(),
            Mode = mode,
            Profile = profile.ToWireValue(),
            Generator = OmpValidation.SanitizeDisplayText(generator),
            CreatedAt = createdAt,
            Components = components,
            Extra = extra
        };
    }

    private static OmpCategory? ParseCategory(
        JsonElement root,
        HashSet<string> seenNames,
        HashSet<string> invalidComponents,
        out List<OmpDiagnostic> diagnostics)
    {
        diagnostics = new List<OmpDiagnostic>();
        string name = OmpValidation.NormalizeTextNfc(GetOptionalString(root, "name"));
        if (string.IsNullOrEmpty(name))
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B3.1", "Skipped category with empty or null name."));
            return null;
        }

        if (!seenNames.Add(name))
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B3.2", $"Duplicate category '{name}'; using last-valid-wins.", name));

        long? index = ParseOptionalNonNegativeIndex(root, "index", diagnostics);
        return new OmpCategory
        {
            Type = "category",
            Name = OmpValidation.SanitizeDisplayText(name),
            Index = index,
            Extra = ParseExtra(root, invalidComponents)
        };
    }

    private static OmpItem? ParseItem(
        JsonElement root,
        HashSet<string> imageEntries,
        HashSet<string> seenHashes,
        OmpImportOptions options,
        HashSet<string> invalidComponents,
        out List<OmpDiagnostic> diagnostics)
    {
        diagnostics = new List<OmpDiagnostic>();

        string? filePath = GetOptionalString(root, "filepath");
        if (string.IsNullOrEmpty(filePath) || !OmpValidation.IsValidImageFilePath(filePath, out var pathSha))
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.1", $"Skipped item with invalid filepath '{filePath}'.", filePath));
            return null;
        }

        string? sha256 = GetOptionalString(root, "sha256");
        if (string.IsNullOrEmpty(sha256) || !OmpValidation.IsValidSha256(sha256) || !MemoryExtensions.Equals(sha256.AsSpan(), pathSha, StringComparison.Ordinal))
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.2", $"Skipped item '{filePath}' due to invalid or mismatched sha256.", filePath));
            return null;
        }

        if (!root.TryGetProperty("size", out var sizeEl) || sizeEl.ValueKind != JsonValueKind.Number || !sizeEl.TryGetInt64(out long size) || size <= 0 || size > options.MaxImageBytes)
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.3", $"Skipped item '{sha256}' due to invalid size.", sha256));
            return null;
        }

        if (!imageEntries.Contains(filePath))
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.4", $"Skipped item '{sha256}' because media entry '{filePath}' is missing.", filePath));
            return null;
        }

        if (!seenHashes.Add(sha256))
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B5.1", $"Duplicate item '{sha256}' in package; using last-valid-wins.", sha256));

        string? rawName = GetOptionalString(root, "name");
        if (rawName is null)
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C1.5", $"Item '{sha256}' missing name; defaulted to empty string.", sha256));
        string name = OmpValidation.SanitizeDisplayText(OmpValidation.NormalizeTextNfc(rawName));

        long? index = ParseOptionalNonNegativeIndex(root, "index", diagnostics);
        var categories = ParseItemCategories(root, diagnostics);
        var tags = ParseTags(root, diagnostics);

        return new OmpItem
        {
            Type = "item",
            Name = name,
            FilePath = filePath,
            Size = size,
            Sha256 = sha256,
            Index = index,
            Categories = categories,
            Tags = tags,
            Extra = ParseExtra(root, invalidComponents)
        };
    }

    private static List<OmpItemCategoryRef> ParseItemCategories(JsonElement root, List<OmpDiagnostic> diagnostics)
    {
        var map = new Dictionary<string, OmpItemCategoryRef>(StringComparer.Ordinal);
        if (!root.TryGetProperty("categories", out var catEl) || catEl.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var el in catEl.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.5", "Dropped invalid item category reference."));
                continue;
            }

            string catName = OmpValidation.SanitizeDisplayText(OmpValidation.NormalizeTextNfc(GetOptionalString(el, "name")));
            if (string.IsNullOrEmpty(catName))
            {
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.5", "Dropped item category reference with empty name."));
                continue;
            }

            if (map.ContainsKey(catName))
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B2.6", $"Deduplicated category reference '{catName}' within item.", catName));

            map[catName] = new OmpItemCategoryRef
            {
                Name = catName,
                Index = ParseOptionalNonNegativeIndex(el, "index", diagnostics)
            };
        }

        return map.Values.ToList();
    }

    private static List<string> ParseTags(JsonElement root, List<OmpDiagnostic> diagnostics)
    {
        if (!root.TryGetProperty("tags", out var tagsEl) || tagsEl.ValueKind == JsonValueKind.Null)
            return [];

        if (tagsEl.ValueKind != JsonValueKind.Array)
        {
            diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C2.1", "Item tags was not an array; defaulted to empty."));
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var el in tagsEl.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.String)
            {
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C2.2", "Filtered non-string tag."));
                continue;
            }

            string tag = OmpValidation.SanitizeDisplayText(OmpValidation.NormalizeTextNfc(el.GetString()));
            if (string.IsNullOrEmpty(tag))
            {
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C2.2", "Filtered empty tag."));
                continue;
            }

            if (seen.Add(tag))
                result.Add(tag);
            else
                diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C2.3", $"Deduplicated tag '{tag}'.", tag));
        }

        return result;
    }

    private static Dictionary<string, JsonElement> ParseExtra(JsonElement root, HashSet<string> invalidComponents)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!root.TryGetProperty("extra", out var extraEl) || extraEl.ValueKind != JsonValueKind.Object)
            return result;

        foreach (var prop in extraEl.EnumerateObject())
        {
            if (!OmpValidation.IsValidComponentKey(prop.Name) || invalidComponents.Contains(prop.Name))
                continue;
            result[prop.Name] = prop.Value.Clone();
        }
        return result;
    }

    private static long? ParseOptionalNonNegativeIndex(JsonElement obj, string propName, List<OmpDiagnostic> diagnostics)
    {
        if (!obj.TryGetProperty(propName, out var el) || el.ValueKind == JsonValueKind.Null)
            return null;

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long val) && val >= 0)
            return val;

        diagnostics.Add(new OmpDiagnostic(OmpErrorSeverity.FieldRecoverable, "C1.2", $"Invalid '{propName}' value; defaulted to null."));
        return null;
    }

    private static string? GetOptionalString(JsonElement obj, string propName)
    {
        return obj.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;
    }

    private static async Task<(bool IsValid, OmpDiagnostic? ErrorDiagnostic)> VerifyMediaStreamAsync(
        Stream stream,
        OmpItem item,
        OmpImportOptions options,
        CancellationToken ct)
    {
        long maxAllowed = Math.Min(item.Size, options.MaxImageBytes);
        byte[] headerBuf = new byte[32];
        int headerRead = 0;
        long totalRead = 0;
        byte[] buffer = new byte[65536];
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            totalRead += read;
            if (totalRead > maxAllowed)
            {
                return (false, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.1", $"Media '{item.FilePath}' actual size exceeds declared {item.Size}.", item.FilePath));
            }

            if (headerRead < headerBuf.Length)
            {
                int toCopy = Math.Min(read, headerBuf.Length - headerRead);
                Buffer.BlockCopy(buffer, 0, headerBuf, headerRead, toCopy);
                headerRead += toCopy;
            }
            hasher.AppendData(buffer, 0, read);
        }

        if (totalRead != item.Size)
            return (false, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.1", $"Media '{item.FilePath}' size mismatch: expected {item.Size}, got {totalRead}.", item.FilePath));

        string actualHash = Convert.ToHexStringLower(hasher.GetHashAndReset());
        if (!string.Equals(actualHash, item.Sha256, StringComparison.Ordinal))
            return (false, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.2", $"Media '{item.FilePath}' SHA-256 mismatch.", item.FilePath));

        var kind = OmpMediaFormat.DetectFromHeader(headerBuf.AsSpan(0, headerRead));
        if (kind == OmpMediaKind.DangerousBlocked)
            return (false, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.3", $"Media '{item.FilePath}' blocked due to dangerous payload signature.", item.FilePath));

        return (true, null);
    }

    private static async Task<(bool IsValid, OmpVerifiedMedia? Media, OmpDiagnostic? ErrorDiagnostic)> BufferAndVerifyMediaAsync(
        Stream stream,
        OmpItem item,
        OmpImportOptions options,
        string sourcePackagePath,
        CancellationToken ct)
    {
        long maxAllowed = Math.Min(item.Size, options.MaxImageBytes);
        var ms = new MemoryStream((int)Math.Min(item.Size, 1024 * 1024));
        byte[] headerBuf = new byte[32];
        int headerRead = 0;
        long totalRead = 0;
        byte[] buffer = new byte[65536];
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > maxAllowed)
                {
                    await ms.DisposeAsync().ConfigureAwait(false);
                    return (false, null, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.1", $"Media '{item.FilePath}' actual size exceeds declared {item.Size}.", item.FilePath));
                }

                if (headerRead < headerBuf.Length)
                {
                    int toCopy = Math.Min(read, headerBuf.Length - headerRead);
                    Buffer.BlockCopy(buffer, 0, headerBuf, headerRead, toCopy);
                    headerRead += toCopy;
                }

                hasher.AppendData(buffer, 0, read);
                await ms.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            if (totalRead != item.Size)
            {
                await ms.DisposeAsync().ConfigureAwait(false);
                return (false, null, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.1", $"Media '{item.FilePath}' size mismatch: expected {item.Size}, got {totalRead}.", item.FilePath));
            }

            string actualHash = Convert.ToHexStringLower(hasher.GetHashAndReset());
            if (!string.Equals(actualHash, item.Sha256, StringComparison.Ordinal))
            {
                await ms.DisposeAsync().ConfigureAwait(false);
                return (false, null, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.2", $"Media '{item.FilePath}' SHA-256 mismatch.", item.FilePath));
            }

            var kind = OmpMediaFormat.DetectFromHeader(headerBuf.AsSpan(0, headerRead));
            if (kind == OmpMediaKind.DangerousBlocked)
            {
                await ms.DisposeAsync().ConfigureAwait(false);
                return (false, null, new OmpDiagnostic(OmpErrorSeverity.EntityRecoverable, "B4.3", $"Media '{item.FilePath}' blocked due to dangerous payload signature.", item.FilePath));
            }

            ms.Position = 0;
            return (true, new OmpVerifiedMedia(item, ms, kind, sourcePackagePath), null);
        }
        catch
        {
            await ms.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
