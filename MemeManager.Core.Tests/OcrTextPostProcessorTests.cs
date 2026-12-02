using MemeManager.Models;
using MemeManager.Services;
using Xunit;

namespace MemeManager.Core.Tests;

public sealed class OcrTextPostProcessorTests
{
    [Fact]
    public void CreateDefaultRules_UsesPascalCaseKeysAndDefaultsDisabled()
    {
        var rules = OcrTextPostProcessor.CreateDefaultRules();

        Assert.Equal(5, rules.Count);
        Assert.False(rules["RemoveSpaces"].Enabled);
        Assert.False(rules["RemoveEnglishPunctuation"].Enabled);
        Assert.False(rules["RemoveChinesePunctuation"].Enabled);
        Assert.False(rules["RemoveEnglishLetters"].Enabled);
        Assert.False(rules["RemoveDigits"].Enabled);
    }

    [Fact]
    public void EnsureDefaultRules_PreservesExistingAndFillsMissing()
    {
        var partial = new Dictionary<string, OcrRuleConfig>
        {
            [OcrTextPostProcessor.RemoveSpacesRule] = new OcrRuleConfig { Enabled = true },
        };

        var merged = OcrTextPostProcessor.EnsureDefaultRules(partial);

        Assert.True(merged[OcrTextPostProcessor.RemoveSpacesRule].Enabled);
        Assert.False(merged[OcrTextPostProcessor.RemoveEnglishPunctuationRule].Enabled);
        Assert.False(merged[OcrTextPostProcessor.RemoveChinesePunctuationRule].Enabled);
        Assert.False(merged[OcrTextPostProcessor.RemoveEnglishLettersRule].Enabled);
        Assert.False(merged[OcrTextPostProcessor.RemoveDigitsRule].Enabled);
    }

    [Fact]
    public void Apply_RemovesOnlyConfiguredCategories()
    {
        const string input = "Hello, 世界！\u3000a_b-c。（测试）123";

        Assert.Equal(input, OcrTextPostProcessor.Apply(input, OcrTextPostProcessor.CreateDefaultRules()));
        Assert.Equal("Hello,世界！a_b-c。（测试）123", OcrTextPostProcessor.Apply(input, removeSpaces: true, removeEnglishPunctuation: false, removeChinesePunctuation: false));
        Assert.Equal("Hello 世界！\u3000abc。（测试）123", OcrTextPostProcessor.Apply(input, removeSpaces: false, removeEnglishPunctuation: true, removeChinesePunctuation: false));
        Assert.Equal("Hello, 世界\u3000a_b-c测试123", OcrTextPostProcessor.Apply(input, removeSpaces: false, removeEnglishPunctuation: false, removeChinesePunctuation: true));
        Assert.Equal("Hello世界abc测试123", OcrTextPostProcessor.Apply(input, removeSpaces: true, removeEnglishPunctuation: true, removeChinesePunctuation: true));
        Assert.Equal(", 世界！\u3000_-。（测试）123", OcrTextPostProcessor.Apply(input, removeSpaces: false, removeEnglishPunctuation: false, removeChinesePunctuation: false, removeEnglishLetters: true));
        Assert.Equal("Hello, 世界！\u3000a_b-c。（测试）", OcrTextPostProcessor.Apply(input, removeSpaces: false, removeEnglishPunctuation: false, removeChinesePunctuation: false, removeEnglishLetters: false, removeDigits: true));
        Assert.Equal("世界测试", OcrTextPostProcessor.Apply(input, true, true, true, true, true));
    }

    [Fact]
    public void Apply_WhenOnlySpacesAndPunctuation_ReturnsEmptyString()
    {
        var cleaned = OcrTextPostProcessor.Apply("  ...，，！？  ", true, true, true);
        Assert.Equal(string.Empty, cleaned);
    }

    [Fact]
    public void Apply_RemovesChineseMiddleDotWithChinesePunctuationRule()
    {
        const string input = "亚历山大·大帝";
        Assert.Equal(input, OcrTextPostProcessor.Apply(input, false, removeEnglishPunctuation: true, removeChinesePunctuation: false));
        Assert.Equal("亚历山大大帝", OcrTextPostProcessor.Apply(input, false, removeEnglishPunctuation: false, removeChinesePunctuation: true));
    }
}
