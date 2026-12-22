using Mist.Driver;

namespace Mist.Tests.Driver;

[Trait("Tier", "2")]
public sealed class GitRevisionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"mist_revision_{Guid.NewGuid():N}");

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void ADetachedHead_IsItsOwnCommit()
    {
        Write("aaa", ".git", "HEAD");
        var first = Capture();
        Write("bbb", ".git", "HEAD");

        Assert.StartsWith("aaa", first, StringComparison.Ordinal);
        Assert.StartsWith("bbb", Capture(), StringComparison.Ordinal);
    }

    [Fact]
    public void APackedBranch_IsReadFromThePackedRefs_UntilALooseRefReplacesIt()
    {
        Write("ref: refs/heads/main", ".git", "HEAD");
        Write("# pack-refs\nccc refs/heads/main\nddd refs/heads/other\n", ".git", "packed-refs");
        var packed = Capture();
        Write("eee", ".git", "refs", "heads", "main");

        Assert.StartsWith("ccc", packed, StringComparison.Ordinal);
        Assert.StartsWith("eee", Capture(), StringComparison.Ordinal);
    }

    [Fact]
    public void ALinkedWorktree_ReadsItsOwnHead_AndTheSharedBranch()
    {
        Write("gitdir: main.git/worktrees/w", ".git");
        Write("ref: refs/heads/work", "main.git", "worktrees", "w", "HEAD");
        Write("../..", "main.git", "worktrees", "w", "commondir");
        Write("fff", "main.git", "refs", "heads", "work");

        Assert.StartsWith("fff", Capture(), StringComparison.Ordinal);
    }

    [Fact]
    public void ABranchWithNoReadableCommit_CannotBeChecked()
    {
        Write("ref: refs/heads/.invalid", ".git", "HEAD");

        Assert.Null(Capture());
    }

    private string? Capture()
    {
        return GitRevision.Capture(Directory.CreateDirectory(Path.Combine(root, "src", "Lib")).FullName);
    }

    private void Write(string contents, params string[] path)
    {
        var file = Path.Combine([root, .. path]);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, contents);
    }
}