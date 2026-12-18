using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Importer;

public sealed class OmpImportOptions
{
    /// <summary>
    /// Enables strict security recommendations from implementation-notes.md.
    /// Currently unimplemented; setting to true throws NotImplementedException.
    /// </summary>
    public bool EnableStrictSecurityRecommendations { get; set; }

    public long MaxArchiveBytes { get; set; } = 4L * 1024 * 1024 * 1024;
    public int MaxEntriesPerPackage { get; set; } = 100_003;
    public long MaxManifestBytes { get; set; } = OmpConstants.DefaultMaxManifestBytes;
    public long MaxImageBytes { get; set; } = OmpConstants.DefaultMaxImageBytes;
    public long MaxTotalMediaBytes { get; set; } = 16L * 1024 * 1024 * 1024;
    public bool VerifyMediaHashesDuringInspect { get; set; }
}

public sealed record OmpImportedItemLocation(
    string PackagePath,
    string EntryName);

public sealed class OmpInspectResult
{
    public OmpHeader PrimaryHeader { get; init; } = new();
    public OmpProfile Profile { get; init; } = OmpProfile.Shared;
    public IReadOnlyList<string> PackagePaths { get; init; } = Array.Empty<string>();
    public IReadOnlyList<OmpCategory> Categories { get; init; } = Array.Empty<OmpCategory>();
    public IReadOnlyList<OmpItem> Items { get; init; } = Array.Empty<OmpItem>();
    public IReadOnlyDictionary<string, OmpImportedItemLocation> ItemLocations { get; init; } = new Dictionary<string, OmpImportedItemLocation>(StringComparer.Ordinal);
    public IReadOnlyList<OmpDiagnostic> Diagnostics { get; init; } = Array.Empty<OmpDiagnostic>();
}

public enum OmpManifestEventKind
{
    PackageStarted = 0,
    HeaderParsed = 1,
    CategoryParsed = 2,
    ItemParsed = 3,
    DiagnosticRaised = 4,
    PackageCompleted = 5
}

public sealed record OmpManifestEvent(
    OmpManifestEventKind Kind,
    string PackagePath,
    OmpHeader? Header = null,
    OmpCategory? Category = null,
    OmpItem? Item = null,
    OmpImportedItemLocation? Location = null,
    OmpDiagnostic? Diagnostic = null);

public sealed class OmpVerifiedMedia : IAsyncDisposable, IDisposable
{
    public OmpItem Item { get; }
    public Stream ContentStream { get; }
    public OmpMediaKind MediaKind { get; }
    public string SourcePackagePath { get; }

    public OmpVerifiedMedia(OmpItem item, Stream contentStream, OmpMediaKind mediaKind, string sourcePackagePath)
    {
        Item = item;
        ContentStream = contentStream;
        MediaKind = mediaKind;
        SourcePackagePath = sourcePackagePath;
    }

    public void Dispose() => ContentStream.Dispose();
    public ValueTask DisposeAsync() => ContentStream.DisposeAsync();
}
