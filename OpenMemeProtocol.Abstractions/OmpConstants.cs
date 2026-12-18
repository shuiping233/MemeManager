namespace OpenMemeProtocol.Abstractions;

public static class OmpConstants
{
    public const string ProtocolVersion = "1.0.0";
    public const int SupportedMajorVersion = 1;
    public const string ContainerModePacked = "packed";
    public const string PackageExtension = ".omp";

    public const string MimeTypeEntryName = "mimetype";
    public const string MimeTypeContent = "application/omp+zip";
    public const int MimeTypeLength = 19;
    public const uint MimeTypeCrc32 = 0x20ABEFF1u;
    public const int MimeTypeDataOffset = 38;

    public const string ManifestEntryName = "manifest.jsonl";
    public const string ImagesDirectoryPrefix = "images/";

    public const int MaxSplitParts = 1024;
    public const int MaxManifestLineBytes = 1024 * 1024;
    public const int MaxJsonDepth = 32;
    public const long DefaultMaxManifestBytes = 256L * 1024 * 1024;
    public const long DefaultMaxImageBytes = 256L * 1024 * 1024;
    public const int DefaultMaxCategoriesPerPackage = 10_000;
    public const int DefaultMaxItemsPerPackage = 100_000;
    public const int RecommendedMaxItemsPerPackage = 10_000;

    public const string ComponentMetadata = "OMP/metadata";
    public const string ComponentSource = "OMP/source";
    public const string ComponentTheme = "OMP/theme";
    public const string StandardComponentNamespacePrefix = "OMP/";
}
