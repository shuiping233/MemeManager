using System.Text.Json.Serialization;
using MemeManager.Infrastructure;

namespace MemeManager.Models;

public class MemeModel
{
    public string Hash { get; set; } = string.Empty;

    public string Extension { get; set; } = string.Empty;

    public string FileName => $"{Hash}{Extension}";

    public string LocalPath { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    [JsonIgnore]
    public MemeSearchKey? SearchKey { get; set; }

    public List<string> Tags { get; set; } = new();

    public DateTime DateAdded { get; set; } = DateTime.UtcNow;

    public int UsageCount { get; set; }

    public uint Priority { get; set; }

    public MemeSearchKey EnsureSearchKey()
    {
        var current = SearchKey;
        if (current != null && ReferenceEquals(current.SourceTitle, Title))
            return current;

        return RefreshSearchKey();
    }

    public MemeSearchKey RefreshSearchKey()
    {
        var key = SearchMatcher.BuildKey(Title);
        SearchKey = key;
        return key;
    }

    public bool MatchKeyword(string? keyword, out IReadOnlyList<MatchHighlightSpan> titleHighlights)
    {
        var normalized = SearchMatcher.NormalizeQuery(keyword);
        return MatchNormalizedKeyword(normalized, out titleHighlights);
    }

    internal bool MatchNormalizedKeyword(string normalizedQuery, out IReadOnlyList<MatchHighlightSpan> titleHighlights)
    {
        titleHighlights = Array.Empty<MatchHighlightSpan>();
        if (string.IsNullOrEmpty(normalizedQuery)) return false;

        if (SearchMatcher.TryMatch(Title, EnsureSearchKey(), normalizedQuery, out titleHighlights))
            return true;

        return Tags is not null
            && Tags.Any(t => SearchMatcher.IsMatch(t, key: null, normalizedQuery));
    }

    /// <summary>
    /// 关键词模糊匹配 Title 或 Tags（含拼音与跳字）时返回 true；keyword 为 null/空/空白时返回 false。
    /// </summary>
    public bool HasKeyword(string? keyword) => MatchKeyword(keyword, out _);

    /// <summary>
    /// 关键词完全等于 Category 时返回 true；keyword 为 null/空/空白时返回 false（若作为搜索过滤用途需要上游自行 if (!string.IsNullOrWhiteSpace(...)) 阻挡无效值进入）。
    /// </summary>
    public bool MatchesCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return false;
        return Category.Equals(category, StringComparison.OrdinalIgnoreCase);
    }
}
