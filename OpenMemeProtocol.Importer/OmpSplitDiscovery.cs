using OpenMemeProtocol.Abstractions;

namespace OpenMemeProtocol.Importer;

public static class OmpSplitDiscovery
{
    /// <summary>
    /// Discovers sibling split packages in the same directory using ^(.+)\.part(\d{3,4})\.omp$.
    /// Returns a single-element list containing filePath if it is not a standard split part name.
    /// </summary>
    public static IReadOnlyList<string> DiscoverSiblingParts(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        string fileName = Path.GetFileName(fullPath);

        if (!OmpValidation.TryParseSplitPartFileName(fileName, out string baseName, out _))
            return [fullPath];

        string? dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            return [fullPath];

        var candidates = new List<(int PartNumber, string Path)>();
        foreach (string candidate in Directory.EnumerateFiles(dir, $"{baseName}.part*{OmpConstants.PackageExtension}", SearchOption.TopDirectoryOnly))
        {
            string candName = Path.GetFileName(candidate);
            if (OmpValidation.TryParseSplitPartFileName(candName, out string candBase, out int partNumber) &&
                string.Equals(candBase, baseName, StringComparison.Ordinal))
            {
                candidates.Add((partNumber, Path.GetFullPath(candidate)));
            }
        }

        if (candidates.Count == 0)
            return [fullPath];

        return candidates
            .OrderBy(c => c.PartNumber)
            .Select(c => c.Path)
            .ToList();
    }
}
