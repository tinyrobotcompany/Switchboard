using System.Runtime.Versioning;
using Switchboard.Api.Plans;

namespace Switchboard.Api.Tests.Plans;

/// <summary>
/// #170 review: a new repository's folder is made only where nothing is, never reused, so a folder or a link that
/// appears after the form was checked is never taken for one Switchboard made.
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class NewFolderTests : IDisposable
{
    private readonly string parent = Directory.CreateTempSubdirectory("switchboard-new-folder-").FullName;

    public void Dispose() => Directory.Delete(parent, recursive: true);

    [Fact]
    public void A_folder_where_nothing_is_is_made_empty()
    {
        var folder = Path.Combine(parent, "plant-care");

        Assert.True(NewFolder.TryCreate(folder));

        Assert.True(Directory.Exists(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        Assert.Equal([folder], Directory.EnumerateFileSystemEntries(parent)); // Nothing staged is left beside it.
    }

    [Fact]
    public void A_failure_that_is_not_something_already_there_reports_its_own_cause()
    {
        // R6 (#170 rules, review 7): "already exists" only when something is there; a name too long for the file
        // system is another failure, and is reported as itself.
        var folder = Path.Combine(parent, new string('n', 300));

        Assert.ThrowsAny<IOException>(() => NewFolder.TryCreate(folder));
        Assert.Empty(Directory.EnumerateFileSystemEntries(parent)); // Nothing staged is left behind.
    }

    [Fact]
    public void A_folder_that_already_exists_even_empty_is_not_taken()
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent, "plant-care")).FullName;

        Assert.False(NewFolder.TryCreate(folder));

        Assert.Equal([folder], Directory.EnumerateFileSystemEntries(parent));
    }

    [Fact]
    public void A_link_is_not_taken_and_where_it_points_is_left_alone()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(parent, "elsewhere")).FullName;
        var link = Path.Combine(parent, "plant-care");
        Directory.CreateSymbolicLink(link, elsewhere);

        Assert.False(NewFolder.TryCreate(link));

        Assert.Equal(elsewhere, new DirectoryInfo(link).LinkTarget);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
        Assert.Equal(2, Directory.EnumerateFileSystemEntries(parent).Count());
    }
}
