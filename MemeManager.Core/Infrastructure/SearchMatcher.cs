using MemeManager.Models;
using ToolGood.Words.Pinyin;

namespace MemeManager.Infrastructure;

/// <summary>
/// 纯核心搜索构建与匹配引擎：支持原文包含、中英混排连续拼音/首字母/原文混写匹配及紧凑 ASCII 跳字模糊匹配，
/// 并同步产出供 UI 高亮的原文字符区间。
/// </summary>
public static class SearchMatcher
{
    public const int MinFuzzyLength = 2;

    public static string NormalizeQuery(string? query)
        => string.IsNullOrWhiteSpace(query) ? string.Empty : query.Trim().ToLowerInvariant();

    public static MemeSearchKey BuildKey(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return MemeSearchKey.Empty;

        var script = ClassifyScript(text);
        var titleLower = text.ToLowerInvariant();

        if (script is not (SearchTextScript.Chinese or SearchTextScript.Mixed))
            return new MemeSearchKey(text, script, titleLower, Array.Empty<string?>());

        string[] rawPinyin;
        try
        {
            rawPinyin = WordsHelper.GetPinyinList(text, false);
        }
        catch
        {
            rawPinyin = Array.Empty<string>();
        }

        var charPinyins = new string?[text.Length];
        int len = rawPinyin.Length > 0 ? Math.Min(text.Length, rawPinyin.Length) : 0;
        for (int i = 0; i < len; i++)
        {
            if (!IsChineseChar(text[i])) continue;
            string py = rawPinyin[i].Trim().ToLowerInvariant();
            if (py.Length > 0)
                charPinyins[i] = py;
        }

        return new MemeSearchKey(text, script, titleLower, charPinyins);
    }

    public static bool IsMatch(string? text, MemeSearchKey? key, string? query)
    {
        var q = NormalizeQuery(query);
        if (q.Length == 0 || string.IsNullOrEmpty(text)) return false;

        var effectiveKey = key != null && ReferenceEquals(key.SourceTitle, text)
            ? key
            : BuildKey(text);
        return TryMatch(text, effectiveKey, q, out _);
    }

    public static bool TryMatch(
        string? originalTitle,
        MemeSearchKey? key,
        string normalizedQuery,
        out IReadOnlyList<MatchHighlightSpan> highlights)
    {
        highlights = Array.Empty<MatchHighlightSpan>();
        if (string.IsNullOrEmpty(originalTitle) || string.IsNullOrEmpty(normalizedQuery))
            return false;

        var effectiveKey = key != null && ReferenceEquals(key.SourceTitle, originalTitle)
            ? key
            : BuildKey(originalTitle);

        // 1. 原文子串匹配（任意长度 >= 1）
        int literalIdx = originalTitle.IndexOf(normalizedQuery, StringComparison.OrdinalIgnoreCase);
        if (literalIdx >= 0)
        {
            int safeLen = Math.Min(normalizedQuery.Length, originalTitle.Length - literalIdx);
            if (safeLen > 0)
                highlights = new[] { new MatchHighlightSpan(literalIdx, safeLen) };
            return true;
        }

        // 2. 连续混合匹配（仅含中文时启用：支持纯拼音、首字母以及英文/符号/中文连续混输，严格不跳字）
        if (effectiveKey.HasChinese && TryMatchContiguousMixed(originalTitle, effectiveKey.CharPinyins, normalizedQuery, out highlights))
            return true;

        // 3. 紧凑 ASCII 跳字模糊（查询长度 >= 2；纯十六进制长哈希跳过跳字以避免噪声）
        if (normalizedQuery.Length >= MinFuzzyLength
            && !IsLikelyHexHash(originalTitle)
            && TryMatchCompactAsciiFuzzy(originalTitle, normalizedQuery, out highlights))
        {
            return true;
        }

        return false;
    }

    internal static SearchTextScript ClassifyScript(string text)
    {
        bool hasAscii = false;
        bool hasChinese = false;

        foreach (char c in text)
        {
            if (IsChineseChar(c))
                hasChinese = true;
            else if (char.IsAsciiLetterOrDigit(c))
                hasAscii = true;

            if (hasAscii && hasChinese)
                return SearchTextScript.Mixed;
        }

        if (hasChinese) return SearchTextScript.Chinese;
        if (hasAscii) return SearchTextScript.Ascii;
        return SearchTextScript.None;
    }

    private static bool IsChineseChar(char c)
        => (c >= '\u4E00' && c <= '\u9FFF')
        || (c >= '\u3400' && c <= '\u4DBF')
        || (c >= '\uF900' && c <= '\uFAFF');

    private static bool IsAsciiAlphaOrDigit(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiLetterOrDigit(c))
                return false;
        }
        return text.Length > 0;
    }

    private static bool TryMatchContiguousMixed(
        string originalTitle,
        IReadOnlyList<string?> charPinyins,
        string q,
        out IReadOnlyList<MatchHighlightSpan> highlights)
    {
        highlights = Array.Empty<MatchHighlightSpan>();
        int titleLen = Math.Min(originalTitle.Length, charPinyins.Count);
        if (titleLen == 0) return false;

        var failedStates = new HashSet<int>();
        int qStride = q.Length + 1;

        for (int start = 0; start < titleLen; start++)
        {
            int end = MatchContiguousAt(originalTitle, charPinyins, titleLen, q, start, 0, failedStates, qStride);
            if (end > start)
            {
                highlights = new[] { new MatchHighlightSpan(start, end - start) };
                return true;
            }
        }

        return false;
    }

    private static int MatchContiguousAt(
        string title,
        IReadOnlyList<string?> charPinyins,
        int titleLen,
        string q,
        int tIdx,
        int qPos,
        HashSet<int> failedStates,
        int qStride)
    {
        if (qPos == q.Length) return tIdx;
        if (tIdx >= titleLen) return -1;

        int state = tIdx * qStride + qPos;
        if (failedStates.Contains(state)) return -1;

        char tc = title[tIdx];
        string? py = charPinyins[tIdx];
        int remaining = q.Length - qPos;

        if (!string.IsNullOrEmpty(py))
        {
            // 汉字位置：允许匹配原字、完整音节（或末尾前缀）、或单字拼音首字母
            if (char.ToLowerInvariant(tc) == q[qPos])
            {
                int end = MatchContiguousAt(title, charPinyins, titleLen, q, tIdx + 1, qPos + 1, failedStates, qStride);
                if (end >= 0) return end;
            }

            var qRemainSpan = q.AsSpan(qPos);
            if (remaining <= py.Length)
            {
                if (py.AsSpan().StartsWith(qRemainSpan, StringComparison.Ordinal))
                    return tIdx + 1;
            }
            else if (qRemainSpan.StartsWith(py.AsSpan(), StringComparison.Ordinal))
            {
                int end = MatchContiguousAt(title, charPinyins, titleLen, q, tIdx + 1, qPos + py.Length, failedStates, qStride);
                if (end >= 0) return end;
            }

            if (py.Length > 1 && q[qPos] == py[0])
            {
                int end = MatchContiguousAt(title, charPinyins, titleLen, q, tIdx + 1, qPos + 1, failedStates, qStride);
                if (end >= 0) return end;
            }
        }
        else if (char.ToLowerInvariant(tc) == q[qPos])
        {
            int end = MatchContiguousAt(title, charPinyins, titleLen, q, tIdx + 1, qPos + 1, failedStates, qStride);
            if (end >= 0) return end;
        }

        failedStates.Add(state);
        return -1;
    }

    private static bool IsLikelyHexHash(string text)
    {
        if (text.Length < 16) return false;
        foreach (char c in text)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }
        return true;
    }

    private static bool TryMatchCompactAsciiFuzzy(
        string originalTitle,
        string q,
        out IReadOnlyList<MatchHighlightSpan> highlights)
    {
        highlights = Array.Empty<MatchHighlightSpan>();
        if (!IsAsciiAlphaOrDigit(q)) return false;

        // 优先匹配单词首/CamelCase 缩写（例如 hc -> Happy Cat / HappyCat，hlc -> Happy Little Cat）
        if (TryMatchWordInitials(originalTitle, q, out highlights))
            return true;

        var titleLower = originalTitle.ToLowerInvariant();
        if (!TryFindCompactSubsequence(titleLower, q, maxGap: 4, maxTotalSkips: 6, out var indices))
            return false;

        var rawSpans = new List<MatchHighlightSpan>(indices.Count);
        foreach (int idx in indices)
        {
            if (idx < originalTitle.Length)
                rawSpans.Add(new MatchHighlightSpan(idx, 1));
        }
        highlights = MergeSpans(rawSpans);
        return rawSpans.Count > 0;
    }

    private static bool TryMatchWordInitials(
        string originalTitle,
        string q,
        out IReadOnlyList<MatchHighlightSpan> highlights)
    {
        highlights = Array.Empty<MatchHighlightSpan>();
        var initialChars = new List<char>();
        var initialIndices = new List<int>();

        for (int i = 0; i < originalTitle.Length; i++)
        {
            char c = originalTitle[i];
            if (!char.IsAsciiLetterOrDigit(c)) continue;

            bool isWordStart = i == 0
                || !char.IsAsciiLetterOrDigit(originalTitle[i - 1])
                || (char.IsUpper(c) && char.IsLower(originalTitle[i - 1]))
                || (char.IsAsciiLetter(c) && char.IsAsciiDigit(originalTitle[i - 1]));

            if (isWordStart)
            {
                initialChars.Add(char.ToLowerInvariant(c));
                initialIndices.Add(i);
            }
        }

        if (initialChars.Count < q.Length) return false;

        var initStr = new string(initialChars.ToArray());
        int matchIdx = initStr.IndexOf(q, StringComparison.Ordinal);
        if (matchIdx < 0) return false;

        var rawSpans = new List<MatchHighlightSpan>(q.Length);
        for (int i = 0; i < q.Length; i++)
            rawSpans.Add(new MatchHighlightSpan(initialIndices[matchIdx + i], 1));

        highlights = MergeSpans(rawSpans);
        return true;
    }

    // 仅在严格受限的字符间隙与总跳字数内找最紧凑子序列，避免长标题或编号名随机凑字。
    private static bool TryFindCompactSubsequence(
        string haystack,
        string needle,
        int maxGap,
        int maxTotalSkips,
        out List<int> bestIndices)
    {
        bestIndices = new List<int>();
        if (haystack.Length < needle.Length) return false;

        int bestSpan = int.MaxValue;

        for (int start = 0; start <= haystack.Length - needle.Length; start++)
        {
            if (haystack[start] != needle[0]) continue;

            var current = new List<int>(needle.Length) { start };
            int nIdx = 1;
            int prev = start;
            for (int hIdx = start + 1; hIdx < haystack.Length && nIdx < needle.Length; hIdx++)
            {
                if (hIdx - prev - 1 > maxGap)
                    break;

                if (haystack[hIdx] == needle[nIdx])
                {
                    current.Add(hIdx);
                    prev = hIdx;
                    nIdx++;
                }
            }

            if (nIdx == needle.Length)
            {
                int span = current[^1] - current[0] + 1;
                int skips = span - needle.Length;
                if (skips <= maxTotalSkips && span < bestSpan)
                {
                    bestSpan = span;
                    bestIndices = current;
                    if (skips == 0) break;
                }
            }
        }

        return bestIndices.Count == needle.Length;
    }

    public static IReadOnlyList<MatchHighlightSpan> MergeSpans(IReadOnlyList<MatchHighlightSpan> spans)
    {
        if (spans.Count <= 1) return spans;

        var sorted = spans.OrderBy(s => s.Start).ThenBy(s => s.Length).ToList();
        var merged = new List<MatchHighlightSpan>(sorted.Count) { sorted[0] };

        for (int i = 1; i < sorted.Count; i++)
        {
            var prev = merged[^1];
            var cur = sorted[i];
            int prevEnd = prev.Start + prev.Length;
            int curEnd = cur.Start + cur.Length;
            if (cur.Start <= prevEnd)
                merged[^1] = new MatchHighlightSpan(prev.Start, Math.Max(prevEnd, curEnd) - prev.Start);
            else
                merged.Add(cur);
        }

        return merged;
    }
}
