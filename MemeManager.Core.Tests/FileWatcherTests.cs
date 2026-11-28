using MemeManager.Infrastructure;
using Xunit;

namespace MemeManager.Tests;

public class FileWatcherTests
{
    [Theory]
    [InlineData(@"C:\data\Cats\abc.png", true)]
    [InlineData(@"C:\data\Cats\abc.GIF", true)]
    [InlineData(@"C:\data\Cats\abc.webp", true)]
    [InlineData(@"C:\data\log\debug.png", false)]
    [InlineData(@"C:\data\LOG\capture.jpg", false)]
    [InlineData(@"C:\data\Cats\.metadata.json", false)]
    [InlineData(@"C:\data\Cats\notes.txt", false)]
    public void ShouldTrack_FiltersNonImagesAndLogFolder(string path, bool expected)
    {
        Assert.Equal(expected, FileWatcher.ShouldTrack(path));
    }

    [Fact]
    public void ToChange_ExtractsTopLevelCategoryAndFileName()
    {
        var baseDir = @"C:\MemeData";

        var inCat = FileWatcher.ToChange(baseDir, @"C:\MemeData\Cats\abc.png");
        Assert.Equal("Cats", inCat.Category);
        Assert.Equal("abc.png", inCat.FileName);

        var atRoot = FileWatcher.ToChange(baseDir, @"C:\MemeData\loose.png");
        Assert.Equal(string.Empty, atRoot.Category);
        Assert.Equal("loose.png", atRoot.FileName);
    }

    [Fact]
    public void ClassifyChanges_PairsCrossCategoryDeleteAndCreateAsMove()
    {
        var baseDir = @"C:\MemeData";
        var deleted = new[] { @"C:\MemeData\Cats\abc.png" };
        var created = new[] { @"C:\MemeData\Dogs\ABC.png" };

        var (moves, removed, added) = FileWatcher.ClassifyChanges(baseDir, deleted, created);

        var move = Assert.Single(moves);
        Assert.Equal("Cats", move.From.Category);
        Assert.Equal("abc.png", move.From.FileName);
        Assert.Equal("Dogs", move.To.Category);
        Assert.Equal("ABC.png", move.To.FileName);
        Assert.Empty(removed);
        Assert.Empty(added);
    }

    [Fact]
    public void ClassifyChanges_SameCategoryRenameBecomesRemovedAndAdded()
    {
        var baseDir = @"C:\MemeData";
        var deleted = new[] { @"C:\MemeData\Cats\old.png" };
        var created = new[] { @"C:\MemeData\Cats\new.png" };

        var (moves, removed, added) = FileWatcher.ClassifyChanges(baseDir, deleted, created);

        Assert.Empty(moves);
        Assert.Equal(new FileWatcher.Change("Cats", "old.png"), Assert.Single(removed));
        Assert.Equal(new FileWatcher.Change("Cats", "new.png"), Assert.Single(added));
    }

    [Fact]
    public void ClassifyChanges_SameFileNameSameCategory_NotPairedAsMove()
    {
        var baseDir = @"C:\MemeData";
        var deleted = new[] { @"C:\MemeData\Cats\same.png" };
        var created = new[] { @"C:\MemeData\cats\same.png" };

        var (moves, removed, added) = FileWatcher.ClassifyChanges(baseDir, deleted, created);

        Assert.Empty(moves);
        Assert.Single(removed);
        Assert.Single(added);
    }

    [Fact]
    public void ClassifyChanges_DeduplicatesRepeatedEventsForSameFileName()
    {
        var baseDir = @"C:\MemeData";
        var deleted = new[] { @"C:\MemeData\Cats\a.png", @"C:\MemeData\Cats\a.png" };
        var created = Array.Empty<string>();

        var (moves, removed, added) = FileWatcher.ClassifyChanges(baseDir, deleted, created);

        Assert.Empty(moves);
        Assert.Single(removed);
        Assert.Empty(added);
    }
}
