using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;
using OpenMemeProtocol.Exporter;
using OpenMemeProtocol.Importer;
using Xunit;

namespace OpenMemeProtocol.Tests;

public sealed class OmpImporterTests : IDisposable
{
    private readonly string _tempDir;

    public OmpImporterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "OmpImporterTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static byte[] CreateSamplePng(byte seed = 1, int extraBytes = 64)
    {
        byte[] data = new byte[8 + extraBytes];
        data[0] = 0x89; data[1] = 0x50; data[2] = 0x4E; data[3] = 0x47;
        data[4] = 0x0D; data[5] = 0x0A; data[6] = 0x1A; data[7] = 0x0A;
        for (int i = 8; i < data.Length; i++)
            data[i] = (byte)((seed + i) & 0xFF);
        return data;
    }

    [Fact]
    public async Task StrictSecurityRecommendations_WhenEnabled_ThrowsNotImplementedException()
    {
        var importer = new OmpImporter();
        var options = new OmpImportOptions { EnableStrictSecurityRecommendations = true };

        await Assert.ThrowsAsync<NotImplementedException>(() =>
            importer.InspectAsync(["dummy.omp"], options, ct: TestContext.Current.CancellationToken));

        await Assert.ThrowsAsync<NotImplementedException>(async () =>
        {
            await foreach (var _ in importer.StreamInspectAsync(["dummy.omp"], options, ct: TestContext.Current.CancellationToken))
            {
            }
        });
    }

    [Fact]
    public async Task RoundTrip_ExportThenInspectStreamAndReadVerifiedMedia_Succeeds()
    {
        byte[] pngBytes = CreateSamplePng(3, 128);
        string expectedSha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));

        var exporter = new OmpExporter();
        var exportResult = await exporter.ExportAsync(
            new OmpExportRequest
            {
                Profile = OmpProfile.Backup,
                Generator = "MemeManager.Tests/1.0",
                Categories = [new OmpCategory { Name = "Reactions", Index = 2 }],
                Items =
                [
                    new OmpExportItem
                    {
                        Name = "ThumbsUp",
                        Extension = ".png",
                        Index = 5,
                        Categories = [new OmpItemCategoryRef { Name = "Reactions", Index = 0 }],
                        Tags = ["good"],
                        Metadata = new OmpMetadataComponent { UseCount = 42 },
                        Media = OmpMediaSource.FromBytes(pngBytes)
                    }
                ]
            },
            new OmpExportOptions { OutputDirectory = _tempDir, BaseFileName = "roundtrip" },
            ct: TestContext.Current.CancellationToken);

        var importer = new OmpImporter();
        var events = new List<OmpManifestEventKind>();
        await foreach (var ev in importer.StreamInspectAsync(
            [exportResult.Packages[0].FilePath],
            ct: TestContext.Current.CancellationToken))
        {
            events.Add(ev.Kind);
        }

        Assert.Equal(
            [
                OmpManifestEventKind.PackageStarted,
                OmpManifestEventKind.HeaderParsed,
                OmpManifestEventKind.CategoryParsed,
                OmpManifestEventKind.ItemParsed,
                OmpManifestEventKind.PackageCompleted
            ],
            events);

        var inspect = await importer.InspectAsync(
            [exportResult.Packages[0].FilePath],
            new OmpImportOptions { VerifyMediaHashesDuringInspect = true },
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(OmpProfile.Backup, inspect.Profile);
        Assert.Single(inspect.Categories);
        Assert.Single(inspect.Items);
        Assert.Equal(expectedSha, inspect.Items[0].Sha256);

        var delivered = new List<(string Sha, byte[] Bytes, OmpMediaKind Kind)>();
        await foreach (var media in importer.ReadVerifiedMediaAsync(inspect, ct: TestContext.Current.CancellationToken))
        {
            await using (media)
            {
                using var ms = new MemoryStream();
                await media.ContentStream.CopyToAsync(ms, TestContext.Current.CancellationToken);
                delivered.Add((media.Item.Sha256, ms.ToArray(), media.MediaKind));
            }
        }

        Assert.Single(delivered);
        Assert.Equal(expectedSha, delivered[0].Sha);
        Assert.Equal(pngBytes, delivered[0].Bytes);
        Assert.Equal(OmpMediaKind.Png, delivered[0].Kind);
    }

    [Fact]
    public async Task SplitPackages_DiscoverSiblingPartsAndMerge_Succeeds()
    {
        var exporter = new OmpExporter();
        var exportResult = await exporter.ExportAsync(
            new OmpExportRequest
            {
                Profile = OmpProfile.Shared,
                Categories =
                [
                    new OmpCategory { Name = "Empty", Index = 0 },
                    new OmpCategory { Name = "Memes", Index = 10 }
                ],
                Items =
                [
                    new OmpExportItem { Name = "A", Extension = ".png", Index = 1, Categories = [new OmpItemCategoryRef { Name = "Memes", Index = 1 }], Media = OmpMediaSource.FromBytes(CreateSamplePng(1, 1500)) },
                    new OmpExportItem { Name = "B", Extension = ".png", Index = 2, Categories = [new OmpItemCategoryRef { Name = "Memes", Index = 2 }], Media = OmpMediaSource.FromBytes(CreateSamplePng(2, 1500)) },
                    new OmpExportItem { Name = "C", Extension = ".png", Index = 3, Categories = [new OmpItemCategoryRef { Name = "Memes", Index = 3 }], Media = OmpMediaSource.FromBytes(CreateSamplePng(3, 1500)) }
                ]
            },
            new OmpExportOptions
            {
                OutputDirectory = _tempDir,
                BaseFileName = "multi",
                MaxPackageSizeBytes = 2500
            },
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(3, exportResult.PartCount);

        var discovered = OmpSplitDiscovery.DiscoverSiblingParts(exportResult.Packages[1].FilePath);
        Assert.Equal(3, discovered.Count);
        Assert.EndsWith("multi.part001.omp", discovered[0]);
        Assert.EndsWith("multi.part002.omp", discovered[1]);
        Assert.EndsWith("multi.part003.omp", discovered[2]);

        var importer = new OmpImporter();
        var inspect = await importer.InspectAsync(discovered, ct: TestContext.Current.CancellationToken);

        Assert.Equal(2, inspect.Categories.Count);
        Assert.Equal(3, inspect.Items.Count);

        int count = 0;
        await foreach (var media in importer.ReadVerifiedMediaAsync(inspect, ct: TestContext.Current.CancellationToken))
        {
            await using (media)
                count++;
        }
        Assert.Equal(3, count);
    }

    [Fact]
    public async Task InspectAsync_RejectsPolyglotOffset0AndInvalidSemVer()
    {
        string polyglotPath = Path.Combine(_tempDir, "polyglot.omp");
        await File.WriteAllBytesAsync(polyglotPath, "MZ\x90\x00not_a_zip_at_offset_0_padding_padding_padding"u8.ToArray(), TestContext.Current.CancellationToken);

        var importer = new OmpImporter();
        var ex1 = await Assert.ThrowsAsync<OmpPackageException>(() =>
            importer.InspectAsync([polyglotPath], ct: TestContext.Current.CancellationToken));
        Assert.Equal("A1.1", ex1.Code);

        string badVerPath = Path.Combine(_tempDir, "badver.omp");
        using (var fs = File.Create(badVerPath))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var mime = archive.CreateEntry(OmpConstants.MimeTypeEntryName, CompressionLevel.NoCompression);
            using (var ms = mime.Open())
                ms.Write(Encoding.ASCII.GetBytes(OmpConstants.MimeTypeContent));

            var man = archive.CreateEntry(OmpConstants.ManifestEntryName, CompressionLevel.NoCompression);
            using (var sw = new StreamWriter(man.Open(), new UTF8Encoding(false)))
            {
                sw.NewLine = "\n";
                sw.WriteLine("{\"$type\":\"header\",\"omp_version\":\"1.0\",\"mode\":\"packed\",\"generator\":\"x\",\"created_at\":\"2026-01-01T00:00:00Z\"}");
                sw.WriteLine("{\"$type\":\"category\",\"name\":\"c\",\"index\":0}");
            }
        }

        var ex2 = await Assert.ThrowsAsync<OmpPackageException>(() =>
            importer.InspectAsync([badVerPath], ct: TestContext.Current.CancellationToken));
        Assert.Equal("A3.4", ex2.Code);
    }

    [Fact]
    public async Task InspectAsync_SkipsInvalidComponentSemVerAndDetectsTamperedMedia()
    {
        byte[] pngBytes = CreateSamplePng(5, 32);
        string sha = Convert.ToHexStringLower(SHA256.HashData(pngBytes));
        string path = Path.Combine(_tempDir, "tampered.omp");

        using (var fs = File.Create(path))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var mime = archive.CreateEntry(OmpConstants.MimeTypeEntryName, CompressionLevel.NoCompression);
            using (var ms = mime.Open())
                ms.Write(Encoding.ASCII.GetBytes(OmpConstants.MimeTypeContent));

            var man = archive.CreateEntry(OmpConstants.ManifestEntryName, CompressionLevel.NoCompression);
            using (var sw = new StreamWriter(man.Open(), new UTF8Encoding(false)))
            {
                sw.NewLine = "\n";
                sw.WriteLine("{\"$type\":\"header\",\"omp_version\":\"1.0.0\",\"mode\":\"packed\",\"profile\":\"shared\",\"generator\":\"x\",\"created_at\":\"2026-01-01T00:00:00Z\",\"components\":{\"OMP/metadata\":\"1.0\"}}");
                sw.WriteLine($"{{\"$type\":\"item\",\"name\":\"tampered\",\"filepath\":\"images/{sha}.png\",\"size\":{pngBytes.Length},\"sha256\":\"{sha}\",\"extra\":{{\"OMP/metadata\":{{\"use_count\":5}}}}}}");
            }

            var img = archive.CreateEntry($"images/{sha}.png", CompressionLevel.NoCompression);
            using (var imgStream = img.Open())
            {
                byte[] tampered = (byte[])pngBytes.Clone();
                tampered[^1] ^= 0xFF;
                imgStream.Write(tampered);
            }
        }

        var importer = new OmpImporter();
        var inspect = await importer.InspectAsync([path], ct: TestContext.Current.CancellationToken);

        Assert.Contains(inspect.Diagnostics, d => d.Code == "C3.3");
        Assert.Single(inspect.Items);
        Assert.False(inspect.Items[0].Extra.ContainsKey(OmpConstants.ComponentMetadata));

        var ex = await Assert.ThrowsAsync<OmpPackageException>(async () =>
        {
            await foreach (var _ in importer.ReadVerifiedMediaAsync(inspect, ct: TestContext.Current.CancellationToken))
            {
            }
        });
        Assert.Equal("B4.2", ex.Code);
    }
}
