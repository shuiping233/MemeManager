using System.Text.Json;
using OpenMemeProtocol.Abstractions;
using Xunit;

namespace OpenMemeProtocol.Tests;

public class OmpManifestModelsTests
{
    [Fact]
    public void OmpJsonContext_RoundTripsHeaderCategoryAndItem()
    {
        var header = new OmpHeader
        {
            OmpVersion = OmpConstants.ProtocolVersion,
            Mode = OmpConstants.ContainerModePacked,
            Profile = OmpProfile.Backup.ToWireValue(),
            Generator = "MemeManager/2.1",
            CreatedAt = "2026-12-18T12:00:00Z",
            Components = new Dictionary<string, string> { [OmpConstants.ComponentMetadata] = "1.0.0" }
        };

        string headerJson = JsonSerializer.Serialize(header, OmpJsonContext.Default.OmpHeader);
        var parsedHeader = JsonSerializer.Deserialize(headerJson, OmpJsonContext.Default.OmpHeader);
        Assert.NotNull(parsedHeader);
        Assert.Equal("header", parsedHeader.Type);
        Assert.Equal("backup", parsedHeader.Profile);
        Assert.True(OmpProfileExtensions.TryParse(parsedHeader.Profile, out var profile));
        Assert.Equal(OmpProfile.Backup, profile);

        var item = new OmpItem
        {
            Name = "Test",
            FilePath = "images/59e4d4309f0259e63f4f3359dc04dc4da9b32caf3abf1fb34003e5de26fee0e8.jpg",
            Size = 141974,
            Sha256 = "59e4d4309f0259e63f4f3359dc04dc4da9b32caf3abf1fb34003e5de26fee0e8",
            Index = 0,
            Categories = [new OmpItemCategoryRef { Name = "Cat", Index = 0 }],
            Tags = ["tag1"]
        };

        string itemJson = JsonSerializer.Serialize(item, OmpJsonContext.Default.OmpItem);
        var parsedItem = JsonSerializer.Deserialize(itemJson, OmpJsonContext.Default.OmpItem);
        Assert.NotNull(parsedItem);
        Assert.Equal(item.Sha256, parsedItem.Sha256);
        Assert.Single(parsedItem.Categories);
    }
}
