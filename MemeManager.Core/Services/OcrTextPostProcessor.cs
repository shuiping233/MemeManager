using System.Text;
using MemeManager.Models;

namespace MemeManager.Services;

public static class OcrTextPostProcessor
{
    public const string RemoveSpacesRule = "RemoveSpaces";
    public const string RemoveEnglishPunctuationRule = "RemoveEnglishPunctuation";
    public const string RemoveChinesePunctuationRule = "RemoveChinesePunctuation";
    public const string RemoveEnglishLettersRule = "RemoveEnglishLetters";
    public const string RemoveDigitsRule = "RemoveDigits";

    public static Dictionary<string, OcrRuleConfig> CreateDefaultRules() => new(StringComparer.Ordinal)
    {
        [RemoveSpacesRule] = new OcrRuleConfig { Enabled = false },
        [RemoveEnglishPunctuationRule] = new OcrRuleConfig { Enabled = false },
        [RemoveChinesePunctuationRule] = new OcrRuleConfig { Enabled = false },
        [RemoveEnglishLettersRule] = new OcrRuleConfig { Enabled = false },
        [RemoveDigitsRule] = new OcrRuleConfig { Enabled = false },
    };

    public static Dictionary<string, OcrRuleConfig> EnsureDefaultRules(IDictionary<string, OcrRuleConfig>? rules)
    {
        var result = rules != null
            ? new Dictionary<string, OcrRuleConfig>(rules, StringComparer.Ordinal)
            : new Dictionary<string, OcrRuleConfig>(StringComparer.Ordinal);

        if (!result.ContainsKey(RemoveSpacesRule))
            result[RemoveSpacesRule] = new OcrRuleConfig { Enabled = false };
        if (!result.ContainsKey(RemoveEnglishPunctuationRule))
            result[RemoveEnglishPunctuationRule] = new OcrRuleConfig { Enabled = false };
        if (!result.ContainsKey(RemoveChinesePunctuationRule))
            result[RemoveChinesePunctuationRule] = new OcrRuleConfig { Enabled = false };
        if (!result.ContainsKey(RemoveEnglishLettersRule))
            result[RemoveEnglishLettersRule] = new OcrRuleConfig { Enabled = false };
        if (!result.ContainsKey(RemoveDigitsRule))
            result[RemoveDigitsRule] = new OcrRuleConfig { Enabled = false };

        return result;
    }

    public static bool IsRuleEnabled(IReadOnlyDictionary<string, OcrRuleConfig>? rules, string ruleName) =>
        rules != null && rules.TryGetValue(ruleName, out var cfg) && cfg.Enabled;

    public static string Apply(string? text, IReadOnlyDictionary<string, OcrRuleConfig>? rules)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return Apply(
            text,
            IsRuleEnabled(rules, RemoveSpacesRule),
            IsRuleEnabled(rules, RemoveEnglishPunctuationRule),
            IsRuleEnabled(rules, RemoveChinesePunctuationRule),
            IsRuleEnabled(rules, RemoveEnglishLettersRule),
            IsRuleEnabled(rules, RemoveDigitsRule));
    }

    public static string Apply(
        string? text,
        bool removeSpaces,
        bool removeEnglishPunctuation,
        bool removeChinesePunctuation,
        bool removeEnglishLetters = false,
        bool removeDigits = false)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (!removeSpaces && !removeEnglishPunctuation && !removeChinesePunctuation && !removeEnglishLetters && !removeDigits)
            return text;

        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (removeSpaces && char.IsWhiteSpace(ch))
                continue;
            if (removeEnglishPunctuation && IsEnglishPunctuationOrSymbol(ch))
                continue;
            if (removeChinesePunctuation && IsChinesePunctuationOrSymbol(ch))
                continue;
            if (removeEnglishLetters && IsEnglishLetter(ch))
                continue;
            if (removeDigits && IsAsciiDigit(ch))
                continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private static bool IsEnglishLetter(char ch) =>
        ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsAsciiDigit(char ch) =>
        ch is >= '0' and <= '9';

    private static bool IsEnglishPunctuationOrSymbol(char ch) =>
        ch <= 0x7F && !char.IsWhiteSpace(ch) && (char.IsPunctuation(ch) || char.IsSymbol(ch));

    private static bool IsChinesePunctuationOrSymbol(char ch)
    {
        if (ch <= 0x7F || char.IsWhiteSpace(ch))
            return false;

        return ch switch
        {
            '\u00B7' => true,
            >= '\u2010' and <= '\u2027' => true,
            >= '\u2030' and <= '\u205E' => true,
            >= '\u3000' and <= '\u303F' => true,
            >= '\uFE10' and <= '\uFE19' => true,
            >= '\uFE30' and <= '\uFE6B' => true,
            >= '\uFF01' and <= '\uFF0F' => true,
            >= '\uFF1A' and <= '\uFF20' => true,
            >= '\uFF3B' and <= '\uFF40' => true,
            >= '\uFF5B' and <= '\uFF65' => true,
            >= '\uFFE0' and <= '\uFFE6' => true,
            _ => false
        };
    }
}
