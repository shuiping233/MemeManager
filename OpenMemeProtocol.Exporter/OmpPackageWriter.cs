using System.IO.Compression;
using System.Text;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Exporter;

internal static class OmpPackageWriter
{
    private static readonly DateTimeOffset MimeTypeTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly byte[] MimeTypeBytes = Encoding.ASCII.GetBytes(OmpConstants.MimeTypeContent);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<long> WritePackageAsync(
        string targetPath,
        OmpHeader header,
        ExportShard shard,
        bool compressManifest,
        Func<PreparedExportItem, CancellationToken, ValueTask<Stream>> openMediaStream,
        IProgress<OmpProgress>? progress,
        int baseProcessedCount,
        int totalItemCount,
        CancellationToken ct)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string tempPath = targetPath + $".{Guid.NewGuid():N}.tmp";
        var entryTimestamp = new DateTimeOffset(DateTime.UtcNow, TimeSpan.Zero);

        try
        {
            await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536, useAsync: true))
            {
                using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true, Utf8NoBom))
                {
                    // Entry #1: mimetype (Store, offset 0, 1980-01-01 00:00:00)
                    var mimeEntry = archive.CreateEntry(OmpConstants.MimeTypeEntryName, CompressionLevel.NoCompression);
                    mimeEntry.LastWriteTime = MimeTypeTimestamp;
                    await using (var mimeStream = mimeEntry.Open())
                    {
                        await mimeStream.WriteAsync(MimeTypeBytes, ct).ConfigureAwait(false);
                    }

                    // Entry #2: manifest.jsonl (UTF-8 without BOM, \n line endings)
                    var manifestLevel = compressManifest ? CompressionLevel.Optimal : CompressionLevel.NoCompression;
                    var manifestEntry = archive.CreateEntry(OmpConstants.ManifestEntryName, manifestLevel);
                    manifestEntry.LastWriteTime = entryTimestamp;
                    await using (var manifestStream = manifestEntry.Open())
                    await using (var writer = new StreamWriter(manifestStream, Utf8NoBom, bufferSize: 65536, leaveOpen: true))
                    {
                        writer.NewLine = "\n";
                        await writer.WriteLineAsync(JsonSerializer.Serialize(header, OmpJsonContext.Default.OmpHeader)).ConfigureAwait(false);

                        foreach (var category in shard.Categories)
                        {
                            ct.ThrowIfCancellationRequested();
                            await writer.WriteLineAsync(JsonSerializer.Serialize(category, OmpJsonContext.Default.OmpCategory)).ConfigureAwait(false);
                        }

                        foreach (var item in shard.Items)
                        {
                            ct.ThrowIfCancellationRequested();
                            await writer.WriteLineAsync(JsonSerializer.Serialize(item.ManifestItem, OmpJsonContext.Default.OmpItem)).ConfigureAwait(false);
                        }

                        await writer.FlushAsync(ct).ConfigureAwait(false);
                    }

                    // Entry #3+: images/* (Store / NoCompression)
                    for (int i = 0; i < shard.Items.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var item = shard.Items[i];
                        var imgEntry = archive.CreateEntry(item.ManifestItem.FilePath, CompressionLevel.NoCompression);
                        imgEntry.LastWriteTime = entryTimestamp;

                        await using (var src = await openMediaStream(item, ct).ConfigureAwait(false))
                        await using (var dst = imgEntry.Open())
                        {
                            await src.CopyToAsync(dst, 65536, ct).ConfigureAwait(false);
                        }

                        progress?.Report(new OmpProgress(
                            "Exporting",
                            baseProcessedCount + i + 1,
                            totalItemCount,
                            item.ManifestItem.Name));
                    }
                }

                await fs.FlushAsync(ct).ConfigureAwait(false);
            }

            if (File.Exists(targetPath))
                File.Delete(targetPath);
            File.Move(tempPath, targetPath);

            return new FileInfo(targetPath).Length;
        }
        catch
        {
            TryDeleteQuietly(tempPath);
            throw;
        }
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of temp file
        }
    }
}
