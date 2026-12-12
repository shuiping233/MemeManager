using Xunit;

namespace MemeManager.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OcrCollection
{
    public const string Name = "Ocr";
}
