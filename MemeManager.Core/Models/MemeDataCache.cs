using MemeManager.Infrastructure;

namespace MemeManager.Models;

/// <summary>
/// 表情包内存缓存与索引管理（无磁盘 IO、无 UI 依赖，线程安全）。
/// 统一维护表情列表、标题反查索引、分类顺序与分类计数不变量。
/// </summary>
public sealed class MemeDataCache
{
    private readonly Lock _lock = new();
    private readonly List<MemeModel> _memes = new();
    private readonly Dictionary<string, List<string>> _titleReverseMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, uint> _categoryOrder = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _categoryCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _registeredCategories = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<MemeModel> GetAllMemes()
    {
        lock (_lock)
            return _memes.ToList();
    }

    public IReadOnlyList<MemeModel> GetMemes(string? category = null, string? keyword = null)
        => SearchMemes(category, keyword).Memes;

    public SearchQueryResult SearchMemes(string? category = null, string? keyword = null)
    {
        bool allCategories = string.IsNullOrWhiteSpace(category);
        var normalizedQuery = SearchMatcher.NormalizeQuery(keyword);
        bool hasQuery = normalizedQuery.Length > 0;

        List<MemeModel> snapshot;
        Dictionary<string, uint>? orderSnapshot = null;
        var highlights = hasQuery
            ? new Dictionary<string, IReadOnlyList<MatchHighlightSpan>>(StringComparer.OrdinalIgnoreCase)
            : (IReadOnlyDictionary<string, IReadOnlyList<MatchHighlightSpan>>)new Dictionary<string, IReadOnlyList<MatchHighlightSpan>>();

        lock (_lock)
        {
            snapshot = new List<MemeModel>(hasQuery ? 32 : _memes.Count);
            foreach (var m in _memes)
            {
                if (!allCategories && !m.MatchesCategory(category!))
                    continue;

                if (hasQuery)
                {
                    if (!m.MatchNormalizedKeyword(normalizedQuery, out var titleSpans))
                        continue;

                    if (titleSpans.Count > 0 && !string.IsNullOrEmpty(m.Hash))
                        ((Dictionary<string, IReadOnlyList<MatchHighlightSpan>>)highlights)[m.Hash] = titleSpans;
                }

                snapshot.Add(m);
            }

            if (allCategories)
                orderSnapshot = new Dictionary<string, uint>(_categoryOrder, StringComparer.OrdinalIgnoreCase);
        }

        // “全部表情”按「分类顺序(高 32 位) | 分类内优先级(低 32 位)」复合排序，避免各分类 Priority 1..N 交错。
        List<MemeModel> sorted = allCategories
            ? snapshot
                .OrderByDescending(m =>
                    (orderSnapshot!.TryGetValue(m.Category, out var catPrio) ? (long)catPrio : 0L) << 32
                    | (m.Priority & 0xFFFFFFFFL))
                .ThenByDescending(m => m.DateAdded)
                .ToList()
            : snapshot
                .OrderByDescending(m => m.Priority)
                .ThenByDescending(m => m.DateAdded)
                .ToList();

        return new SearchQueryResult(sorted, highlights);
    }

    public IReadOnlyList<string> GetCategories(IEnumerable<string>? additionalCategories = null)
    {
        var set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, uint> orderSnapshot;

        lock (_lock)
        {
            foreach (var cat in _registeredCategories)
                if (!string.IsNullOrWhiteSpace(cat))
                    set.Add(cat);

            foreach (var kv in _categoryCounts)
                if (kv.Value > 0 && !string.IsNullOrWhiteSpace(kv.Key))
                    set.Add(kv.Key);

            if (additionalCategories != null)
            {
                foreach (var cat in additionalCategories)
                    if (!string.IsNullOrWhiteSpace(cat))
                        set.Add(cat);
            }

            orderSnapshot = new Dictionary<string, uint>(_categoryOrder, StringComparer.OrdinalIgnoreCase);
        }

        var result = set.ToArray();
        result.Sort((a, b) =>
        {
            int pa = orderSnapshot.TryGetValue(a, out var va) ? (int)va : 0;
            int pb = orderSnapshot.TryGetValue(b, out var vb) ? (int)vb : 0;
            int cmp = pb.CompareTo(pa);
            return cmp != 0 ? cmp : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    public (Dictionary<string, int> counts, int total) ComputeCounts()
    {
        lock (_lock)
        {
            return (
                new Dictionary<string, int>(_categoryCounts, StringComparer.OrdinalIgnoreCase),
                _memes.Count);
        }
    }

    public Dictionary<string, MemeModel> GetCategoryFileMap(string category)
    {
        var result = new Dictionary<string, MemeModel>(StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            foreach (var m in _memes)
            {
                if (m.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                    result[m.FileName] = m;
            }
        }
        return result;
    }

    public MemeModel? FindMeme(string category, string fileName)
    {
        lock (_lock)
        {
            return _memes.FirstOrDefault(m =>
                m.Category.Equals(category, StringComparison.OrdinalIgnoreCase)
                && m.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        }
    }

    public IReadOnlyList<string> ReverseLookupByTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return Array.Empty<string>();

        lock (_lock)
        {
            if (_titleReverseMap.TryGetValue(title, out var list))
                return list.ToList();
        }
        return Array.Empty<string>();
    }

    public void ClearMemes()
    {
        lock (_lock)
        {
            _memes.Clear();
            _titleReverseMap.Clear();
            _categoryCounts.Clear();
            _registeredCategories.Clear();
        }
    }

    public void RegisterCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        lock (_lock)
            _registeredCategories.Add(category);
    }

    public void AddMeme(MemeModel meme)
    {
        lock (_lock)
            AddMemeCore(meme);
    }

    public bool RemoveMeme(MemeModel meme)
    {
        lock (_lock)
            return RemoveMemeCore(meme);
    }

    public void RemoveMemes(IEnumerable<MemeModel> memes)
    {
        var toRemove = new HashSet<MemeModel>(memes, ReferenceEqualityComparer.Instance);
        if (toRemove.Count == 0) return;

        lock (_lock)
        {
            if (toRemove.Count == 1)
            {
                foreach (var meme in toRemove)
                    RemoveMemeCore(meme);
                return;
            }

            _memes.RemoveAll(m =>
            {
                if (!toRemove.Contains(m)) return false;
                UnindexTitleCore(m);
                DecrementCategoryCount(m.Category);
                return true;
            });
        }
    }

    public void MoveMeme(MemeModel meme, string targetCategory, string newLocalPath, uint newPriority)
    {
        lock (_lock)
        {
            if (_memes.Contains(meme))
            {
                DecrementCategoryCount(meme.Category);
                IncrementCategoryCount(targetCategory);
            }

            if (!string.IsNullOrWhiteSpace(targetCategory))
                _registeredCategories.Add(targetCategory);

            meme.Category = targetCategory;
            meme.LocalPath = newLocalPath;
            meme.Priority = newPriority;
        }
    }

    public void RenameMemeTitle(MemeModel meme, string newTitle)
    {
        lock (_lock)
        {
            UnindexTitleCore(meme);
            meme.Title = newTitle;
            meme.RefreshSearchKey();
            IndexTitleCore(meme);
        }
    }

    public void UpdateCategoryPriorities(string category, IReadOnlyDictionary<string, uint> prioritiesByFileName)
    {
        lock (_lock)
        {
            foreach (var m in _memes)
            {
                if (m.Category.Equals(category, StringComparison.OrdinalIgnoreCase)
                    && prioritiesByFileName.TryGetValue(m.FileName, out var priority))
                {
                    m.Priority = priority;
                }
            }
        }
    }

    public bool IncrementUsage(string hash)
    {
        lock (_lock)
        {
            var meme = _memes.FirstOrDefault(m => m.Hash == hash);
            if (meme == null) return false;
            meme.UsageCount++;
            return true;
        }
    }

    public void AddCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        lock (_lock)
        {
            _registeredCategories.Add(category);
            _categoryOrder[category] = 0;
        }
    }

    public int RemoveCategory(string category)
    {
        lock (_lock)
        {
            var toRemove = _memes
                .Where(m => m.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var m in toRemove)
                RemoveMemeCore(m);

            _categoryCounts.Remove(category);
            _registeredCategories.Remove(category);
            _categoryOrder.Remove(category);
            return toRemove.Count;
        }
    }

    /// <summary>
    /// 同步分类改名后的内存缓存与分类顺序；返回分类顺序表是否发生了键迁移。
    /// </summary>
    public bool RenameCategory(string oldCategory, string newCategory, Func<string, string> resolveNewLocalPath)
    {
        lock (_lock)
        {
            foreach (var m in _memes)
            {
                if (m.Category.Equals(oldCategory, StringComparison.OrdinalIgnoreCase))
                {
                    m.Category = newCategory;
                    m.LocalPath = resolveNewLocalPath(m.FileName);
                }
            }

            if (_categoryCounts.Remove(oldCategory, out var oldCount) && oldCount > 0)
            {
                _categoryCounts[newCategory] = _categoryCounts.TryGetValue(newCategory, out var existing)
                    ? existing + oldCount
                    : oldCount;
            }

            _registeredCategories.Remove(oldCategory);
            if (!string.IsNullOrWhiteSpace(newCategory))
                _registeredCategories.Add(newCategory);

            if (_categoryOrder.TryGetValue(oldCategory, out var prio))
            {
                _categoryOrder.Remove(oldCategory);
                _categoryOrder[newCategory] = prio;
                return true;
            }
            return false;
        }
    }

    public void SetCategoryOrders(IReadOnlyDictionary<string, uint> orders)
    {
        lock (_lock)
        {
            _categoryOrder.Clear();
            foreach (var kv in orders)
                _categoryOrder[kv.Key] = kv.Value;
        }
    }

    public void SetCategoryOrderList(IReadOnlyList<string> orderedNames)
    {
        lock (_lock)
        {
            uint p = (uint)orderedNames.Count;
            foreach (var name in orderedNames)
                _categoryOrder[name] = p--;
        }
    }

    public Dictionary<string, CategoryOrderEntry> ExportCategoryOrderSnapshot()
    {
        lock (_lock)
        {
            return _categoryOrder.ToDictionary(
                kv => kv.Key,
                kv => new CategoryOrderEntry { Priority = kv.Value });
        }
    }

    private void AddMemeCore(MemeModel meme)
    {
        if (ContainsSameFileInCategoryCore(meme.Category, meme.FileName))
            return;

        meme.EnsureSearchKey();
        _memes.Add(meme);
        IndexTitleCore(meme);
        if (!string.IsNullOrWhiteSpace(meme.Category))
        {
            _registeredCategories.Add(meme.Category);
            IncrementCategoryCount(meme.Category);
        }
    }

    private bool ContainsSameFileInCategoryCore(string category, string fileName) =>
        _memes.Any(m =>
            string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(m.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    private bool RemoveMemeCore(MemeModel meme)
    {
        if (!_memes.Remove(meme)) return false;
        UnindexTitleCore(meme);
        DecrementCategoryCount(meme.Category);
        return true;
    }

    private void IndexTitleCore(MemeModel meme)
    {
        if (string.IsNullOrWhiteSpace(meme.Title)) return;
        if (!_titleReverseMap.TryGetValue(meme.Title, out var list))
        {
            list = new List<string>();
            _titleReverseMap[meme.Title] = list;
        }
        list.Add(meme.FileName);
    }

    private void UnindexTitleCore(MemeModel meme)
    {
        if (string.IsNullOrWhiteSpace(meme.Title)) return;
        if (_titleReverseMap.TryGetValue(meme.Title, out var list))
        {
            list.Remove(meme.FileName);
            if (list.Count == 0)
                _titleReverseMap.Remove(meme.Title);
        }
    }

    private void IncrementCategoryCount(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        _categoryCounts[category] = _categoryCounts.TryGetValue(category, out var c) ? c + 1 : 1;
    }

    private void DecrementCategoryCount(string category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        if (!_categoryCounts.TryGetValue(category, out var c)) return;
        if (c <= 1)
            _categoryCounts.Remove(category);
        else
            _categoryCounts[category] = c - 1;
    }
}
