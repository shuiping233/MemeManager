using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Importer;

internal static class OmpZipContainerValidator
{
    private const uint LocalFileHeaderSignature = 0x04034B50u;
    private static readonly byte[] MimeTypeExpectedBytes = Encoding.ASCII.GetBytes(OmpConstants.MimeTypeContent);

    public static void ValidatePackageStream(Stream fileStream, string packagePath, OmpImportOptions options, out HashSet<string> imageEntries)
    {
        if (fileStream.Length > options.MaxArchiveBytes)
            throw new OmpPackageException("A4.1", $"Archive '{packagePath}' exceeds max archive size ({options.MaxArchiveBytes} bytes).");

        if (fileStream.Length < OmpConstants.MimeTypeDataOffset + OmpConstants.MimeTypeLength)
            throw new OmpPackageException("A1.1", $"Archive '{packagePath}' is too small to be a valid OMP ZIP container.");

        Span<byte> prefix = stackalloc byte[OmpConstants.MimeTypeDataOffset + OmpConstants.MimeTypeLength];
        fileStream.Position = 0;
        fileStream.ReadExactly(prefix);

        uint lfhSig = BinaryPrimitives.ReadUInt32LittleEndian(prefix[..4]);
        if (lfhSig != LocalFileHeaderSignature)
            throw new OmpPackageException("A1.1", $"Offset 0 of '{packagePath}' is not a valid ZIP Local File Header.");

        ushort lfhFlags = BinaryPrimitives.ReadUInt16LittleEndian(prefix.Slice(6, 2));
        if ((lfhFlags & 0x0001) != 0 || (lfhFlags & 0x0040) != 0 || (lfhFlags & 0x2000) != 0)
            throw new OmpPackageException("A1.7", $"Archive '{packagePath}' uses forbidden ZIP encryption.");
        if ((lfhFlags & 0x0008) != 0)
            throw new OmpPackageException("A1.6", $"Archive '{packagePath}' mimetype entry has forbidden Data Descriptor flag (Bit 3).");

        ushort lfhMethod = BinaryPrimitives.ReadUInt16LittleEndian(prefix.Slice(8, 2));
        if (lfhMethod != 0)
            throw new OmpPackageException("A1.10", $"Archive '{packagePath}' mimetype entry is not stored uncompressed.");

        var mimeSlice = prefix.Slice(OmpConstants.MimeTypeDataOffset, OmpConstants.MimeTypeLength);
        if (!mimeSlice.SequenceEqual(MimeTypeExpectedBytes))
            throw new OmpPackageException("A1.10", $"Archive '{packagePath}' mimetype payload at offset 38 does not match '{OmpConstants.MimeTypeContent}'.");

        fileStream.Position = 0;
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new OmpPackageException("A1.2", $"Archive '{packagePath}' has corrupted ZIP directory: {ex.Message}");
        }

        using (archive)
        {
            if (archive.Entries.Count > options.MaxEntriesPerPackage)
                throw new OmpPackageException("A1.13", $"Archive '{packagePath}' exceeds max entry count ({options.MaxEntriesPerPackage}).");

            if (archive.Entries.Count < 2)
                throw new OmpPackageException("A1.11", $"Archive '{packagePath}' is missing required mimetype or manifest.jsonl entry.");

            if (!string.Equals(archive.Entries[0].FullName, OmpConstants.MimeTypeEntryName, StringComparison.Ordinal))
                throw new OmpPackageException("A1.10", $"First ZIP entry in '{packagePath}' must be '{OmpConstants.MimeTypeEntryName}'.");

            if (!string.Equals(archive.Entries[1].FullName, OmpConstants.ManifestEntryName, StringComparison.Ordinal))
                throw new OmpPackageException("A1.11", $"Second ZIP entry in '{packagePath}' must be '{OmpConstants.ManifestEntryName}'.");

            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            imageEntries = new HashSet<string>(StringComparer.Ordinal);
            long totalDeclaredImageBytes = 0;

            foreach (var entry in archive.Entries)
            {
                string name = entry.FullName;
                if (!seenNames.Add(name))
                    throw new OmpPackageException("A1.4", $"Archive '{packagePath}' contains duplicate ZIP entry '{name}'.");

                if (name is OmpConstants.MimeTypeEntryName or OmpConstants.ManifestEntryName or OmpConstants.ImagesDirectoryPrefix)
                    continue;

                if (name.Contains('\\') || name.Contains('\0') || name.Contains("..", StringComparison.Ordinal) || name.Contains(':'))
                    throw new OmpPackageException("A1.12", $"Archive '{packagePath}' contains unsafe entry path '{name}'.");

                if (!OmpValidation.IsValidImageFilePath(name, out _))
                    throw new OmpPackageException("A2.1", $"Archive '{packagePath}' contains non-conforming entry '{name}'.");

                totalDeclaredImageBytes += entry.Length;
                if (totalDeclaredImageBytes > options.MaxTotalMediaBytes)
                    throw new OmpPackageException("A4.2", $"Archive '{packagePath}' exceeds max total media bytes ({options.MaxTotalMediaBytes}).");

                imageEntries.Add(name);
            }
        }
    }
}
