using MemeManager.Infrastructure;
using MemeManager.Models;
using Xunit;

namespace MemeManager.Tests;

public class SearchMatcherTests
{
    private static string ExtractHighlighted(string title, IReadOnlyList<MatchHighlightSpan> spans)
        => string.Join("|", spans.Select(s => title.Substring(s.Start, s.Length)));

    [Fact]
    public void BuildKey_PureAscii_SkipsPinyinAndMarksAsciiScript()
    {
        var key = SearchMatcher.BuildKey("Happy Cat 2026");

        Assert.Equal(SearchTextScript.Ascii, key.Script);
        Assert.False(key.HasChinese);
        Assert.Empty(key.Tokens);
        Assert.Equal(string.Empty, key.Initials);
    }

    [Fact]
    public void BuildKey_MixedText_MarksMixedScriptAndDisambiguatesPolyphones()
    {
        var key = SearchMatcher.BuildKey("hello 音乐猫");

        Assert.Equal(SearchTextScript.Mixed, key.Script);
        Assert.True(key.HasChinese);
        Assert.Equal("hyym", key.Initials);
        Assert.Equal(new[] { "hello", "yin", "yue", "mao" }, key.Tokens.Select(t => t.Text));
    }

    [Fact]
    public void TryMatch_ChinesePolyphone_SupportsChineseFullPinyinSyllableAndInitials()
    {
        const string title = "开心音乐猫";
        var key = SearchMatcher.BuildKey(title);

        Assert.True(SearchMatcher.TryMatch(title, key, "音乐", out var s1));
        Assert.Equal("音乐", ExtractHighlighted(title, s1));

        Assert.True(SearchMatcher.TryMatch(title, key, "yinyue", out var s2));
        Assert.Equal("音乐", ExtractHighlighted(title, s2));

        Assert.True(SearchMatcher.TryMatch(title, key, "yin", out var s3));
        Assert.Equal("音", ExtractHighlighted(title, s3));

        Assert.True(SearchMatcher.TryMatch(title, key, "yy", out var s4));
        Assert.Equal("音乐", ExtractHighlighted(title, s4));

        // 拼音不限长度：单字母应可命中首音前缀
        Assert.True(SearchMatcher.TryMatch(title, key, "y", out var s5));
        Assert.Equal("音", ExtractHighlighted(title, s5));
    }

    [Fact]
    public void TryMatch_PreventsCrossSyllableFalsePositive()
    {
        const string title = "仙女"; // xian nv
        var key = SearchMatcher.BuildKey(title);

        Assert.False(SearchMatcher.TryMatch(title, key, "an", out _));
        Assert.False(SearchMatcher.TryMatch(title, key, "annv", out _));
        Assert.True(SearchMatcher.TryMatch(title, key, "xiannv", out var spans));
        Assert.Equal("仙女", ExtractHighlighted(title, spans));
    }

    [Fact]
    public void TryMatch_AsciiFuzzy_RequiresAtLeastTwoCharacters()
    {
        const string title = "Happy Cat";
        var key = SearchMatcher.BuildKey(title);

        // 2 个及以上字符触发保序跳字 fuzzy
        Assert.True(SearchMatcher.TryMatch(title, key, "hc", out var spans));
        Assert.Equal("H|C", ExtractHighlighted(title, spans));

        // 单字符仅原文包含，不匹配不存在的字符
        Assert.True(SearchMatcher.TryMatch(title, key, "h", out var s1));
        Assert.Equal("H", ExtractHighlighted(title, s1));
        Assert.False(SearchMatcher.TryMatch(title, key, "z", out _));
    }

    [Fact]
    public void TryMatch_PinyinRequiresAdjacentCharacters_RejectsScatteredSentenceMatch()
    {
        const string adjacent = "专注助手设置";
        var adjKey = SearchMatcher.BuildKey(adjacent);
        Assert.True(SearchMatcher.TryMatch(adjacent, adjKey, "zzz", out var adjSpans));
        Assert.Equal("专注助", ExtractHighlighted(adjacent, adjSpans));

        // 拼音禁止跨字跳匹配：长句里散落的 z 不应被拼凑出来
        const string scattered = "如何在削减用量的同时加回5小时-如何在涨价的同时上传用户代码-如何在中转站伪装Claude";
        var scatKey = SearchMatcher.BuildKey(scattered);
        Assert.False(SearchMatcher.TryMatch(scattered, scatKey, "zzzzzzzz", out _));

        const string title = "开心音乐猫"; // kxyym
        var key = SearchMatcher.BuildKey(title);
        Assert.False(SearchMatcher.TryMatch(title, key, "kym", out _));
        Assert.True(SearchMatcher.TryMatch(title, key, "yym", out var seqSpans));
        Assert.Equal("音乐猫", ExtractHighlighted(title, seqSpans));
    }

    [Fact]
    public void TryMatch_HexHashTitle_SkipsFuzzyAndOnlyAllowsContiguousSubstring()
    {
        const string hashTitle = "848b6005038c51ebf9b71bc2683177c304e31ff8987be3ef7171116335fbc63a";
        var key = SearchMatcher.BuildKey(hashTitle);

        Assert.False(SearchMatcher.TryMatch(hashTitle, key, "1111111", out _));
        Assert.True(SearchMatcher.TryMatch(hashTitle, key, "17111", out var spans));
        Assert.Equal("17111", ExtractHighlighted(hashTitle, spans));
    }

    [Fact]
    public void TryMatch_EnglishWordInitials_SupportsMultiWordAbbreviation()
    {
        const string title = "Happy Little Cat";
        var key = SearchMatcher.BuildKey(title);

        Assert.True(SearchMatcher.TryMatch(title, key, "hlc", out var spans));
        Assert.Equal("H|L|C", ExtractHighlighted(title, spans));
    }

    [Fact]
    public void TryMatch_DoesNotSplitSpaceSeparatedPhrase()
    {
        const string title = "猫和老鼠";
        var key = SearchMatcher.BuildKey(title);

        // 不拆空格：搜 "猫 鼠"（原串含空格）应按完整输入判定而不拆词误当 AND
        Assert.False(SearchMatcher.TryMatch(title, key, "猫 鼠", out _));
    }

    [Fact]
    public void TryMatch_MixedPrefixSyllable_MatchesPartialSecondSyllable()
    {
        const string title = "音乐";
        var key = SearchMatcher.BuildKey(title);

        Assert.True(SearchMatcher.TryMatch(title, key, "yiny", out var spans));
        Assert.Equal("音乐", ExtractHighlighted(title, spans));
    }
}
