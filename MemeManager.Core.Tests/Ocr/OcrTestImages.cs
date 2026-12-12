namespace MemeManager.Tests;

internal static class OcrTestImages
{
    public static string TestDataDirectory { get; } =
        Path.Combine(AppContext.BaseDirectory, "TestData", "Ocr");

    public static string PathOf(string name)
    {
        foreach (var extension in new[] { ".png", ".jpg" })
        {
            var path = Path.Combine(TestDataDirectory, name + extension);
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException(
            $"OCR test image not found: {name}.png or {name}.jpg", TestDataDirectory);
    }

    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }
}
