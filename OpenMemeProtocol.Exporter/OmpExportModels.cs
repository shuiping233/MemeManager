using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Exporter;

public sealed class OmpMediaSource
{
    public string? FilePath { get; }
    public ReadOnlyMemory<byte>? Bytes { get; }
    public Func<CancellationToken, ValueTask<Stream>>? StreamFactory { get; }
    public Func<string, CancellationToken, ValueTask<Stream>>? Sha256Resolver { get; }

    private OmpMediaSource(
        string? filePath = null,
        ReadOnlyMemory<byte>? bytes = null,
        Func<CancellationToken, ValueTask<Stream>>? streamFactory = null,
        Func<string, CancellationToken, ValueTask<Stream>>? sha256Resolver = null)
    {
        FilePath = filePath;
        Bytes = bytes;
        StreamFactory = streamFactory;
        Sha256Resolver = sha256Resolver;
    }

    public static OmpMediaSource FromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return new OmpMediaSource(filePath: filePath);
    }

    public static OmpMediaSource FromBytes(ReadOnlyMemory<byte> bytes) =>
        new OmpMediaSource(bytes: bytes);

    public static OmpMediaSource FromStreamFactory(Func<CancellationToken, ValueTask<Stream>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new OmpMediaSource(streamFactory: factory);
    }

    public static OmpMediaSource FromSha256Resolver(Func<string, CancellationToken, ValueTask<Stream>> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return new OmpMediaSource(sha256Resolver: resolver);
    }
}

public sealed class OmpExportItem
{
    public string Name { get; set; } = string.Empty;
    public string? Sha256 { get; set; }
    public string Extension { get; set; } = string.Empty;
    public long? Index { get; set; }
    public List<OmpItemCategoryRef> Categories { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public OmpMetadataComponent? Metadata { get; set; }
    public OmpSourceComponent? Source { get; set; }
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
    public OmpMediaSource? Media { get; set; }
}

public sealed class OmpExportRequest
{
    public OmpProfile Profile { get; set; } = OmpProfile.Shared;
    public string Generator { get; set; } = "OpenMemeProtocol.Exporter/1.0.0";
    public DateTimeOffset? CreatedAt { get; set; }
    public Dictionary<string, string>? Components { get; set; }
    public Dictionary<string, System.Text.Json.JsonElement>? HeaderExtra { get; set; }
    public List<OmpCategory> Categories { get; set; } = new();
    public List<OmpExportItem> Items { get; set; } = new();
}

public sealed class OmpExportOptions
{
    public string OutputDirectory { get; set; } = string.Empty;
    public string BaseFileName { get; set; } = "export";
    public string? OutputFilePath { get; set; }
    public long? MaxPackageSizeBytes { get; set; }
    public bool CompressManifest { get; set; } = true;
    public bool StrictMediaValidation { get; set; }
    public Func<string, CancellationToken, ValueTask<Stream>>? MediaResolver { get; set; }
}

public sealed record OmpExportedPackageInfo(
    int PartNumber,
    string FilePath,
    string FileName,
    long ByteSize,
    int ItemCount,
    int CategoryCount);

public sealed class OmpExportResult
{
    public bool IsSplit => Packages.Count > 1;
    public int PartCount => Packages.Count;
    public long TotalBytes { get; init; }
    public int TotalItems { get; init; }
    public int TotalCategories { get; init; }
    public IReadOnlyList<OmpExportedPackageInfo> Packages { get; init; } = Array.Empty<OmpExportedPackageInfo>();
    public IReadOnlyList<OmpDiagnostic> Warnings { get; init; } = Array.Empty<OmpDiagnostic>();
}
