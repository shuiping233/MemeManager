using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenMemeProtocol.Abstractions;

public sealed class OmpHeader
{
    [JsonPropertyName("$type")]
    public string Type { get; set; } = "header";

    [JsonPropertyName("omp_version")]
    public string OmpVersion { get; set; } = OmpConstants.ProtocolVersion;

    [JsonPropertyName("mode")]
    public string Mode { get; set; } = OmpConstants.ContainerModePacked;

    [JsonPropertyName("profile")]
    public string Profile { get; set; } = OmpProfile.Shared.ToWireValue();

    [JsonPropertyName("generator")]
    public string Generator { get; set; } = string.Empty;

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [JsonPropertyName("components")]
    public Dictionary<string, string> Components { get; set; } = new();

    [JsonPropertyName("extra")]
    public Dictionary<string, JsonElement> Extra { get; set; } = new();
}

public sealed class OmpCategory
{
    [JsonPropertyName("$type")]
    public string Type { get; set; } = "category";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public long? Index { get; set; }

    [JsonPropertyName("extra")]
    public Dictionary<string, JsonElement> Extra { get; set; } = new();
}

public sealed class OmpItemCategoryRef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public long? Index { get; set; }
}

public sealed class OmpItem
{
    [JsonPropertyName("$type")]
    public string Type { get; set; } = "item";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("filepath")]
    public string FilePath { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public long? Index { get; set; }

    [JsonPropertyName("categories")]
    public List<OmpItemCategoryRef> Categories { get; set; } = new();

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = new();

    [JsonPropertyName("extra")]
    public Dictionary<string, JsonElement> Extra { get; set; } = new();
}

public sealed class OmpMetadataComponent
{
    [JsonPropertyName("created_at")]
    public string? CreatedAt { get; set; }

    [JsonPropertyName("imported_at")]
    public string? ImportedAt { get; set; }

    [JsonPropertyName("use_count")]
    public long UseCount { get; set; }

    [JsonPropertyName("last_used_at")]
    public string? LastUsedAt { get; set; }
}

public sealed class OmpSourceLink
{
    [JsonPropertyName("platform")]
    public string? Platform { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

public sealed class OmpSourceAuthor
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("links")]
    public List<OmpSourceLink>? Links { get; set; }
}

public sealed class OmpSourceComponent
{
    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("author")]
    public OmpSourceAuthor? Author { get; set; }
}

public sealed class OmpThemePalette
{
    [JsonPropertyName("background_color")]
    public string? BackgroundColor { get; set; }

    [JsonPropertyName("text_color")]
    public string? TextColor { get; set; }
}

public sealed class OmpThemeComponent
{
    [JsonPropertyName("light")]
    public OmpThemePalette? Light { get; set; }

    [JsonPropertyName("dark")]
    public OmpThemePalette? Dark { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(OmpHeader))]
[JsonSerializable(typeof(OmpCategory))]
[JsonSerializable(typeof(OmpItem))]
[JsonSerializable(typeof(OmpMetadataComponent))]
[JsonSerializable(typeof(OmpSourceComponent))]
[JsonSerializable(typeof(OmpThemeComponent))]
public partial class OmpJsonContext : JsonSerializerContext
{
}
