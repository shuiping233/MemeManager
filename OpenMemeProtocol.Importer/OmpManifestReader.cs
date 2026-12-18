using System.Text;
using System.Text.Json;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Importer;

internal static class OmpManifestReader
{
    public static async IAsyncEnumerable<ManifestRawLine> ReadLinesBoundedAsync(
        Stream manifestStream,
        long maxManifestBytes,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        long totalRead = 0;
        byte[] readBuffer = new byte[16384];
        using var lineBuffer = new MemoryStream(4096);
        bool skippingOverlongLine = false;
        int lineNumber = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int bytesRead = await manifestStream.ReadAsync(readBuffer, ct).ConfigureAwait(false);
            if (bytesRead == 0)
                break;

            totalRead += bytesRead;
            if (totalRead > maxManifestBytes)
                throw new OmpPackageException("A3.8", $"manifest.jsonl exceeds maximum allowed size ({maxManifestBytes} bytes).");

            for (int i = 0; i < bytesRead; i++)
            {
                byte b = readBuffer[i];
                if (b == (byte)'\n')
                {
                    lineNumber++;
                    if (skippingOverlongLine)
                    {
                        skippingOverlongLine = false;
                        lineBuffer.SetLength(0);
                        yield return new ManifestRawLine(lineNumber, null, TooLong: true);
                    }
                    else
                    {
                        string text = Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length).TrimEnd('\r');
                        lineBuffer.SetLength(0);
                        if (!string.IsNullOrWhiteSpace(text))
                            yield return new ManifestRawLine(lineNumber, text, TooLong: false);
                    }
                }
                else if (!skippingOverlongLine)
                {
                    if (lineBuffer.Length >= OmpConstants.MaxManifestLineBytes)
                    {
                        skippingOverlongLine = true;
                        lineBuffer.SetLength(0);
                    }
                    else
                    {
                        lineBuffer.WriteByte(b);
                    }
                }
            }
        }

        if (skippingOverlongLine)
        {
            yield return new ManifestRawLine(lineNumber + 1, null, TooLong: true);
        }
        else if (lineBuffer.Length > 0)
        {
            string text = Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length).TrimEnd('\r');
            if (!string.IsNullOrWhiteSpace(text))
                yield return new ManifestRawLine(lineNumber + 1, text, TooLong: false);
        }
    }

    public static bool TryParseJsonDocument(string json, out JsonDocument? doc, out string? errorCode, out string? errorMessage)
    {
        doc = null;
        errorCode = null;
        errorMessage = null;

        try
        {
            var options = new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = OmpConstants.MaxJsonDepth
            };
            doc = JsonDocument.Parse(json, options);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                doc = null;
                errorCode = "B1.1";
                errorMessage = "JSONL line root must be a JSON object.";
                return false;
            }
            return true;
        }
        catch (JsonException ex)
        {
            errorCode = ex.Message.Contains("depth", StringComparison.OrdinalIgnoreCase) ? "B1.2" : "B1.1";
            errorMessage = ex.Message;
            return false;
        }
    }

    public readonly record struct ManifestRawLine(int LineNumber, string? Text, bool TooLong);
}
