namespace MemeManager.Models;

/// <summary>标题包含的脚本类别，用于短路跳过非中文标题的拼音构建与匹配。</summary>
public enum SearchTextScript
{
    None = 0,
    Ascii = 1,
    Chinese = 2,
    Mixed = 3
}

public readonly record struct SearchToken(string Text, int SourceStart, int SourceLength, bool IsChinese);

public readonly record struct MatchHighlightSpan(int Start, int Length);

/// <summary>纯内存预计算搜索键（不落盘序列化），封装文本类别、音节表与首字母映射。</summary>
public sealed class MemeSearchKey
{
    public static MemeSearchKey Empty { get; } = new(
        string.Empty,
        SearchTextScript.None,
        string.Empty,
        Array.Empty<SearchToken>(),
        string.Empty,
        Array.Empty<int>());

    public MemeSearchKey(
        string sourceTitle,
        SearchTextScript script,
        string titleLower,
        IReadOnlyList<SearchToken> tokens,
        string initials,
        IReadOnlyList<int> initialTokenIndices)
    {
        SourceTitle = sourceTitle;
        Script = script;
        TitleLower = titleLower;
        Tokens = tokens;
        Initials = initials;
        InitialTokenIndices = initialTokenIndices;
    }

    public string SourceTitle { get; }
    public SearchTextScript Script { get; }
    public string TitleLower { get; }
    public IReadOnlyList<SearchToken> Tokens { get; }
    public string Initials { get; }
    public IReadOnlyList<int> InitialTokenIndices { get; }

    public bool HasChinese => Script is SearchTextScript.Chinese or SearchTextScript.Mixed;
}

public sealed record SearchQueryResult(
    IReadOnlyList<MemeModel> Memes,
    IReadOnlyDictionary<string, IReadOnlyList<MatchHighlightSpan>> TitleHighlights);
