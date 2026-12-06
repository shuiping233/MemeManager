using MemeManager.Models;
using Xunit;

namespace MemeManager.Tests;

public class MemeDataCacheTests
{
    private static MemeModel MakeMeme(
        string category,
        string hash,
        string title = "title",
        uint priority = 1,
        string ext = ".png",
        DateTime? dateAdded = null)
        => new()
        {
            Category = category,
            Hash = hash,
            Extension = ext,
            LocalPath = Path.Combine("C:\\data", category, $"{hash}{ext}"),
            Title = title,
            Priority = priority,
            DateAdded = dateAdded ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

    [Fact]
    public void AddMeme_And_GetAllMemes_ReturnsSnapshotAndUpdatesCounts()
    {
        var cache = new MemeDataCache();
        var m1 = MakeMeme("Cats", "h1");
        cache.AddMeme(m1);

        var snapshot = cache.GetAllMemes();
        cache.AddMeme(MakeMeme("Cats", "h2"));

        Assert.Single(snapshot);
        Assert.Equal(2, cache.GetAllMemes().Count);

        var (counts, total) = cache.ComputeCounts();
        Assert.Equal(2, total);
        Assert.Equal(2, counts["cats"]);
    }

    [Fact]
    public void GetMemes_WithinCategory_SortsByPriorityThenDateDescending()
    {
        var cache = new MemeDataCache();
        var olderLow = MakeMeme("Cats", "h1", priority: 1, dateAdded: new DateTime(2026, 1, 1));
        var olderHigh = MakeMeme("Cats", "h2", priority: 5, dateAdded: new DateTime(2026, 1, 1));
        var newerHigh = MakeMeme("Cats", "h3", priority: 5, dateAdded: new DateTime(2026, 1, 2));
        cache.AddMeme(olderLow);
        cache.AddMeme(olderHigh);
        cache.AddMeme(newerHigh);
        cache.AddMeme(MakeMeme("Dogs", "h4", priority: 99));

        var result = cache.GetMemes("cats");

        Assert.Equal(new[] { "h3", "h2", "h1" }, result.Select(m => m.Hash));
    }

    [Fact]
    public void GetMemes_AllCategories_UsesCompositeOrderAndFilter()
    {
        var cache = new MemeDataCache();
        cache.SetCategoryOrderList(new[] { "FirstCat", "SecondCat" });

        // SecondCat 内高 Priority 不能压过 FirstCat 的高分类权重
        cache.AddMeme(MakeMeme("SecondCat", "s1", title: "funny dog", priority: 999));
        cache.AddMeme(MakeMeme("FirstCat", "f1", title: "funny cat", priority: 1));
        cache.AddMeme(MakeMeme("FirstCat", "f2", title: "funny bird", priority: 3));

        var all = cache.GetMemes();
        Assert.Equal(new[] { "f2", "f1", "s1" }, all.Select(m => m.Hash));

        var filtered = cache.GetMemes(keyword: "FUNNY");
        Assert.Equal(3, filtered.Count);
        Assert.Single(cache.GetMemes(keyword: "cat"));
    }

    [Fact]
    public void RenameMemeTitle_UpdatesReverseIndexAndRemovesEmptyOldKey()
    {
        var cache = new MemeDataCache();
        var m1 = MakeMeme("Cats", "h1", title: "OldTitle");
        var m2 = MakeMeme("Cats", "h2", title: "SharedTitle");
        var m3 = MakeMeme("Cats", "h3", title: "SharedTitle");
        cache.AddMeme(m1);
        cache.AddMeme(m2);
        cache.AddMeme(m3);

        cache.RenameMemeTitle(m1, "NewTitle");
        Assert.Empty(cache.ReverseLookupByTitle("OldTitle"));
        Assert.Equal(new[] { "h1.png" }, cache.ReverseLookupByTitle("newtitle"));

        cache.RenameMemeTitle(m2, "AnotherTitle");
        Assert.Equal(new[] { "h3.png" }, cache.ReverseLookupByTitle("SharedTitle"));
        Assert.Equal(new[] { "h2.png" }, cache.ReverseLookupByTitle("AnotherTitle"));
    }

    [Fact]
    public void RemoveMeme_CleansCountsAndReverseIndex()
    {
        var cache = new MemeDataCache();
        var meme = MakeMeme("Cats", "h1", title: "Target");
        cache.AddMeme(meme);

        Assert.True(cache.RemoveMeme(meme));
        Assert.False(cache.RemoveMeme(meme));

        Assert.Empty(cache.GetAllMemes());
        Assert.Empty(cache.ReverseLookupByTitle("Target"));
        var (counts, total) = cache.ComputeCounts();
        Assert.Equal(0, total);
        Assert.False(counts.ContainsKey("Cats"));
    }

    [Fact]
    public void MoveMeme_UpdatesCategoryCountsLocationAndPriority()
    {
        var cache = new MemeDataCache();
        var meme = MakeMeme("Cats", "h1", priority: 1);
        cache.AddMeme(meme);

        cache.MoveMeme(meme, "Dogs", "C:\\data\\Dogs\\h1.png", 10);

        var (counts, total) = cache.ComputeCounts();
        Assert.Equal(1, total);
        Assert.False(counts.ContainsKey("Cats"));
        Assert.Equal(1, counts["Dogs"]);
        Assert.Equal("Dogs", meme.Category);
        Assert.Equal("C:\\data\\Dogs\\h1.png", meme.LocalPath);
        Assert.Equal(10u, meme.Priority);
        Assert.Contains("Dogs", cache.GetCategories());
    }

    [Fact]
    public void GetCategories_SortsByPriorityDescendingThenNameAscending()
    {
        var cache = new MemeDataCache();
        cache.AddCategory("Beta");
        cache.AddCategory("Alpha");
        cache.AddCategory("Top");
        cache.SetCategoryOrders(new Dictionary<string, uint>
        {
            ["Top"] = 10,
            ["Beta"] = 0,
            ["Alpha"] = 0
        });

        var cats = cache.GetCategories(new[] { "DiskOnly" });

        // Top(10) 最前，Alpha/Beta/DiskOnly 优先级均为 0，按字母升序
        Assert.Equal(new[] { "Top", "Alpha", "Beta", "DiskOnly" }, cats);
    }

    [Fact]
    public void RenameCategory_UpdatesMemesCountsAndOrder()
    {
        var cache = new MemeDataCache();
        cache.RegisterCategory("Dogs");
        cache.SetCategoryOrderList(new[] { "Cats", "Dogs" });
        var m = MakeMeme("Cats", "h1");
        cache.AddMeme(m);

        bool orderChanged = cache.RenameCategory("Cats", "Kitties", file => Path.Combine("C:\\data\\Kitties", file));

        Assert.True(orderChanged);
        Assert.Equal("Kitties", m.Category);
        Assert.Equal(Path.Combine("C:\\data\\Kitties", "h1.png"), m.LocalPath);

        var (counts, _) = cache.ComputeCounts();
        Assert.False(counts.ContainsKey("Cats"));
        Assert.Equal(1, counts["Kitties"]);
        Assert.Equal(new[] { "Kitties", "Dogs" }, cache.GetCategories());
    }

    [Fact]
    public void RemoveCategory_DropsMemesCountsRegistrationAndOrder()
    {
        var cache = new MemeDataCache();
        cache.SetCategoryOrderList(new[] { "Cats", "Dogs" });
        cache.AddMeme(MakeMeme("Cats", "h1", title: "Gone"));
        cache.AddMeme(MakeMeme("Dogs", "h2", title: "Stay"));

        int removed = cache.RemoveCategory("Cats");

        Assert.Equal(1, removed);
        Assert.Empty(cache.ReverseLookupByTitle("Gone"));
        Assert.Equal(new[] { "h2.png" }, cache.ReverseLookupByTitle("Stay"));
        Assert.Equal(new[] { "Dogs" }, cache.GetCategories());

        var (counts, total) = cache.ComputeCounts();
        Assert.Equal(1, total);
        Assert.False(counts.ContainsKey("Cats"));
        Assert.Equal(1, counts["Dogs"]);
    }

    [Fact]
    public void UpdateCategoryPriorities_And_IncrementUsage_Work()
    {
        var cache = new MemeDataCache();
        var m1 = MakeMeme("Cats", "h1", priority: 1);
        var m2 = MakeMeme("Dogs", "h1", priority: 1);
        cache.AddMeme(m1);
        cache.AddMeme(m2);

        cache.UpdateCategoryPriorities("Cats", new Dictionary<string, uint> { ["h1.png"] = 42 });
        Assert.Equal(42u, m1.Priority);
        Assert.Equal(1u, m2.Priority);

        Assert.True(cache.IncrementUsage("h1"));
        Assert.Equal(1, m1.UsageCount);
        Assert.False(cache.IncrementUsage("missing"));
    }

    [Fact]
    public void FindMeme_And_GetCategoryFileMap_MatchCaseInsensitively()
    {
        var cache = new MemeDataCache();
        var meme = MakeMeme("Cats", "AbCd");
        cache.AddMeme(meme);

        Assert.Same(meme, cache.FindMeme("CATS", "abcd.PNG"));
        Assert.Null(cache.FindMeme("Dogs", "abcd.png"));

        var map = cache.GetCategoryFileMap("cats");
        Assert.Single(map);
        Assert.Same(meme, map["ABCD.PNG"]);
    }

    [Fact]
    public void SearchMemes_ReturnsTitleHighlights_And_RebuildsKeyOnRename()
    {
        var cache = new MemeDataCache();
        var m = MakeMeme("Cats", "h1", title: "开心音乐猫");
        cache.AddMeme(m);

        var res1 = cache.SearchMemes("Cats", "yy");
        Assert.Single(res1.Memes);
        Assert.True(res1.TitleHighlights.TryGetValue("h1", out var spans1));
        Assert.Equal("音乐", m.Title.Substring(spans1![0].Start, spans1[0].Length));

        // 改名后 SearchKey 同步重算，不再匹配旧标题拼音，改匹配新标题拼音
        cache.RenameMemeTitle(m, "伤心快乐狗");
        Assert.Empty(cache.SearchMemes("Cats", "yy").Memes);

        var res2 = cache.SearchMemes("Cats", "kl");
        Assert.Single(res2.Memes);
        Assert.True(res2.TitleHighlights.TryGetValue("h1", out var spans2));
        Assert.Equal("快乐", m.Title.Substring(spans2![0].Start, spans2[0].Length));

        // 空关键词时不返回高亮表
        Assert.Empty(cache.SearchMemes("Cats", "").TitleHighlights);
    }

    [Fact]
    public void AddMeme_IgnoresDuplicateFileNameInSameCategory_AllowsDifferentCategory()
    {
        var cache = new MemeDataCache();
        cache.AddMeme(MakeMeme("Cats", "samehash", title: "First"));
        cache.AddMeme(MakeMeme("Cats", "samehash", title: "DuplicateInSameCategory"));
        cache.AddMeme(MakeMeme("Dogs", "samehash", title: "AllowedInOtherCategory"));

        var cats = cache.GetMemes("Cats");
        var dogs = cache.GetMemes("Dogs");
        Assert.Single(cats);
        Assert.Equal("First", cats[0].Title);
        Assert.Single(dogs);
    }

    [Fact]
    public void RemoveMemes_BatchRemovesItems_UpdatesCountsAndTitleIndex()
    {
        var cache = new MemeDataCache();
        var m1 = MakeMeme("Cats", "h1", title: "Alpha");
        var m2 = MakeMeme("Cats", "h2", title: "Beta");
        var m3 = MakeMeme("Cats", "h3", title: "Gamma");
        cache.AddMeme(m1);
        cache.AddMeme(m2);
        cache.AddMeme(m3);

        cache.RemoveMemes(new[] { m1, m3 });

        var remaining = cache.GetMemes("Cats");
        Assert.Single(remaining);
        Assert.Equal("Beta", remaining[0].Title);
        Assert.Empty(cache.SearchMemes("Cats", "Alpha").Memes);
        Assert.Single(cache.SearchMemes("Cats", "Beta").Memes);
    }
}
