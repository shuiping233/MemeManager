using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Exporter;
using Xunit;

namespace OpenMemeProtocol.Tests;

public sealed class OmpExporterTests : IDisposable
{
    private readonly string _tempDir;

    public OmpExporterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "OmpExporterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static byte[] CreateSamplePng(byte seed = 1, int extraBytes = 32)
    {
        byte[] data = new byte[8 + extraBytes];
        data[0] = 0x89; data[1] = 0x50; data[2] = 0x4E; data[3] = 0x47;
        data[4] = 0x0D; data[5] = 0x0A; data[6] = 0x1A; data[7] = 0x0A;
        for (int i = 8; i < data.Length; i++)
            data[i] = (byte)((seed + i) & 0xFF);
        return data;
    }

    [Fact]
    public async Task ExportAsync_SinglePackage_WritesValidMimeTypeAtOffset0AndManifestOrder()
    {
        byte[] pngBytes = CreateSamplePng(1, 64);
        string expectedSha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));

        var exporter = new OmpExporter();
        var request = new OmpExportRequest
        {
            Profile = OmpProfile.Backup,
            Generator = "MemeManager.Tests/1.0",
            Categories = [new OmpCategory { Name = "Cats", Index = 0 }],
            Items =
            [
                new OmpExportItem
                {
                    Name = "Cute Cat",
                    Extension = ".png",
                    Index = 0,
                    Categories = [new OmpItemCategoryRef { Name = "Cats", Index = 0 }],
                    Tags = ["cat", "cute"],
                    Metadata = new OmpMetadataComponent { UseCount = 5, CreatedAt = "2026-12-18T00:00:00Z" },
                    Media = OmpMediaSource.FromBytes(pngBytes)
                }
            ]
        };

        var options = new OmpExportOptions
        {
            OutputDirectory = _tempDir,
            BaseFileName = "backup_test"
        };

        var result = await exporter.ExportAsync(request, options, ct: TestContext.Current.CancellationToken);

        Assert.False(result.IsSplit);
        Assert.Equal(1, result.PartCount);
        Assert.Equal(1, result.TotalItems);
        Assert.Single(result.Packages);

        string packagePath = result.Packages[0].FilePath;
        Assert.True(File.Exists(packagePath));
        Assert.Equal("backup_test.omp", result.Packages[0].FileName);

        byte[] raw = await File.ReadAllBytesAsync(packagePath, TestContext.Current.CancellationToken);
        // LFH signature at offset 0
        Assert.Equal(0x04034B50u, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0, 4)));
        // Bit 3 = 0, Method = 0, CRC32 = 0x20ABEFF1, ExtraFieldLength = 0
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(6, 2));
        ushort method = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(8, 2));
        uint crc = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(14, 4));
        ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(26, 2));
        ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(28, 2));
        Assert.Equal(0, flags & 0x0008);
        Assert.Equal(0, method);
        Assert.Equal(OmpConstants.MimeTypeCrc32, crc);
        Assert.Equal(8, nameLen);
        Assert.Equal(0, extraLen);
        Assert.Equal(OmpConstants.MimeTypeContent, Encoding.ASCII.GetString(raw, OmpConstants.MimeTypeDataOffset, OmpConstants.MimeTypeLength));

        using var archive = ZipFile.OpenRead(packagePath);
        Assert.Equal(3, archive.Entries.Count);
        Assert.Equal(OmpConstants.MimeTypeEntryName, archive.Entries[0].FullName);
        Assert.Equal(OmpConstants.ManifestEntryName, archive.Entries[1].FullName);
        Assert.Equal($"images/{expectedSha}.png", archive.Entries[2].FullName);

        using var reader = new StreamReader(archive.Entries[1].Open(), Encoding.UTF8);
        var lines = (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);

        var header = JsonSerializer.Deserialize(lines[0], OmpJsonContext.Default.OmpHeader);
        Assert.NotNull(header);
        Assert.Equal("backup", header.Profile);

        var item = JsonSerializer.Deserialize(lines[2], OmpJsonContext.Default.OmpItem);
        Assert.NotNull(item);
        Assert.True(item.Extra.ContainsKey(OmpConstants.ComponentMetadata));
    }

    [Fact]
    public async Task ExportAsync_SharedProfileWithSha256ResolverAndAsyncEnumerable_Works()
    {
        byte[] pngBytes = CreateSamplePng(7, 48);
        string sha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));

        async IAsyncEnumerable<OmpExportItem> StreamItems()
        {
            await Task.Yield();
            yield return new OmpExportItem
            {
                Name = "Resolver Item",
                Sha256 = sha,
                Extension = ".png",
                Metadata = new OmpMetadataComponent { UseCount = 99 }
            };
        }

        var exporter = new OmpExporter();
        var options = new OmpExportOptions
        {
            OutputDirectory = _tempDir,
            BaseFileName = "shared_stream",
            MediaResolver = (requestedSha, _) =>
            {
                Assert.Equal(sha, requestedSha);
                return ValueTask.FromResult<Stream>(new MemoryStream(pngBytes, writable: false));
            }
        };

        var result = await exporter.ExportAsync(
            OmpProfile.Shared,
            "MemeManager.Tests/1.0",
            Array.Empty<OmpCategory>(),
            StreamItems(),
            options,
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(1, result.TotalItems);
        using var archive = ZipFile.OpenRead(result.Packages[0].FilePath);
        using var reader = new StreamReader(archive.Entries[1].Open(), Encoding.UTF8);
        var lines = (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var item = JsonSerializer.Deserialize(lines[1], OmpJsonContext.Default.OmpItem);
        Assert.NotNull(item);
        // Shared profile should not emit personal OMP/metadata
        Assert.False(item.Extra.ContainsKey(OmpConstants.ComponentMetadata));
    }

    [Fact]
    public async Task ExportAsync_SplitByMaxSize_ProducesNumberedPartsWithStandaloneCategories()
    {
        byte[] png1 = CreateSamplePng(1, 2000);
        byte[] png2 = CreateSamplePng(2, 2000);
        byte[] png3 = CreateSamplePng(3, 2000);

        var request = new OmpExportRequest
        {
            Profile = OmpProfile.Shared,
            Categories =
            [
                new OmpCategory { Name = "EmptyCat", Index = 0 },
                new OmpCategory { Name = "CatA", Index = 5 }
            ],
            Items =
            [
                new OmpExportItem { Name = "One", Extension = ".png", Index = 10, Categories = [new OmpItemCategoryRef { Name = "CatA", Index = 1 }], Media = OmpMediaSource.FromBytes(png1) },
                new OmpExportItem { Name = "Two", Extension = ".png", Index = 20, Categories = [new OmpItemCategoryRef { Name = "CatA", Index = 2 }], Media = OmpMediaSource.FromBytes(png2) },
                new OmpExportItem { Name = "Three", Extension = ".png", Index = 30, Categories = [new OmpItemCategoryRef { Name = "CatA", Index = 3 }], Media = OmpMediaSource.FromBytes(png3) }
            ]
        };

        var exporter = new OmpExporter();
        var result = await exporter.ExportAsync(request, new OmpExportOptions
        {
            OutputDirectory = _tempDir,
            BaseFileName = "pack",
            MaxPackageSizeBytes = 3200
        }, ct: TestContext.Current.CancellationToken);

        Assert.True(result.IsSplit);
        Assert.Equal(3, result.PartCount);
        Assert.Equal("pack.part001.omp", result.Packages[0].FileName);
        Assert.Equal("pack.part002.omp", result.Packages[1].FileName);
        Assert.Equal("pack.part003.omp", result.Packages[2].FileName);
        Assert.Equal(3, result.TotalItems);

        // Verify empty category is in part 1 and each part is valid standalone
        using var part1 = ZipFile.OpenRead(result.Packages[0].FilePath);
        using var r1 = new StreamReader(part1.GetEntry(OmpConstants.ManifestEntryName)!.Open(), Encoding.UTF8);
        string manifest1 = await r1.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("\"EmptyCat\"", manifest1);
        Assert.Contains("\"CatA\"", manifest1);
    }

    [Fact]
    public async Task ExportAsync_EmptyRequest_ThrowsA36AndDangerousMediaIsSkipped()
    {
        var exporter = new OmpExporter();
        var ex = await Assert.ThrowsAsync<OmpPackageException>(() =>
            exporter.ExportAsync(new OmpExportRequest(), new OmpExportOptions { OutputDirectory = _tempDir }, ct: TestContext.Current.CancellationToken));
        Assert.Equal("A3.6", ex.Code);

        byte[] exePayload = "MZ\x90\x00\x03\x00\x00\x00"u8.ToArray();
        byte[] validPng = CreateSamplePng(9, 16);
        var req = new OmpExportRequest
        {
            Items =
            [
                new OmpExportItem { Name = "Bad", Extension = ".png", Media = OmpMediaSource.FromBytes(exePayload) },
                new OmpExportItem { Name = "Good", Extension = ".png", Media = OmpMediaSource.FromBytes(validPng) }
            ]
        };

        var result = await exporter.ExportAsync(req, new OmpExportOptions { OutputDirectory = _tempDir, BaseFileName = "safe" }, ct: TestContext.Current.CancellationToken);
        Assert.Equal(1, result.TotalItems);
        Assert.Single(result.Warnings);
        Assert.Equal("B4.3", result.Warnings[0].Code);
    }
}
