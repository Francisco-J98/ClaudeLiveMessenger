using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class GitWorkflowServiceTests
{
    private static readonly string[] Relevant = [".cs", ".tscn", ".json", ".md"];

    [Fact]
    public void ParsesPorcelainZIncludingRenames()
    {
        const string output = " M src/A.cs\0?? new file.md\0R  src/New.cs\0src/Old.cs\0D  gone.tscn\0";
        IReadOnlyList<GitFileChange> changes = GitWorkflowService.ParsePorcelainZ(output);

        Assert.Equal(4, changes.Count);
        Assert.Equal(new GitFileChange("src/A.cs", ' ', 'M'), changes[0]);
        Assert.True(changes[1].IsUntracked);
        Assert.Equal("new file.md", changes[1].Path);
        Assert.Equal("src/Old.cs", changes[2].OriginalPath);
        Assert.True(changes[3].IsDeleted);
    }

    [Fact]
    public void ReviewSeparatesRelevantCompanionOrphanAndOther()
    {
        using var project = new TempProject();
        project.Write("src/Player.cs", "class P {}");
        GitFileChange[] changes =
        [
            new("src/Player.cs", '?', '?'),
            new("src/Player.cs.uid", '?', '?'),
            new("src/Gone.cs.uid", '?', '?'),
            new("icon.png.import", ' ', 'M'),
            new("old/Removed.cs", 'D', ' '),
            new("old/Removed.cs.uid", 'D', ' '),
        ];

        GitChangeReview review = GitWorkflowService.Review(changes, project.Root, Relevant);

        Assert.Equal(["src/Player.cs", "old/Removed.cs"], review.Relevant.Select(c => c.Path));
        Assert.Equal(["src/Player.cs.uid", "old/Removed.cs.uid"], review.CompanionUids.Select(c => c.Path));
        Assert.Equal(["src/Gone.cs.uid"], review.OrphanUids.Select(c => c.Path));
        Assert.Equal(["icon.png.import"], review.Other.Select(c => c.Path));
        Assert.Equal(4, review.Suggested.Count());
    }

    [Fact]
    public async Task StagesAndCommitsOnlySelectedFilesInARealRepository()
    {
        using var project = new TempProject();
        using var processes = new ProcessTreeManager();
        var git = new GitWorkflowService(processes, new GitSettings());
        CancellationToken ct = TestContext.Current.CancellationToken;

        ProcessResult init;
        try
        {
            init = await processes.RunAsync(new ProcessRequest("git", ["init", "-q", "-b", "main"], project.Root, TimeSpan.FromSeconds(30)), ct);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("git no está instalado.");
            return;
        }

        Assert.True(init.Succeeded, init.StandardError);
        await processes.RunAsync(new ProcessRequest("git", ["config", "user.email", "test@example.com"], project.Root, TimeSpan.FromSeconds(30)), ct);
        await processes.RunAsync(new ProcessRequest("git", ["config", "user.name", "Test"], project.Root, TimeSpan.FromSeconds(30)), ct);

        project.Write("a.cs", "class A {}");
        project.Write("b.cs", "class B {}");
        Assert.True(await git.IsRepositoryAsync(project.Root, ct));

        IReadOnlyList<GitFileChange> status = await git.GetStatusAsync(project.Root, ct);
        Assert.Equal(2, status.Count);

        Assert.True((await git.StageAsync(project.Root, ["a.cs"], ct)).Succeeded);
        ProcessResult commit = await git.CommitAsync(project.Root, "feat: añade A; con \"comillas\" && símbolos", ct);
        Assert.True(commit.Succeeded, commit.StandardError);

        IReadOnlyList<GitFileChange> after = await git.GetStatusAsync(project.Root, ct);
        Assert.Equal(["b.cs"], after.Select(c => c.Path));
        Assert.Equal("main", await git.GetCurrentBranchAsync(project.Root, ct));

        Assert.True((await git.CreateBranchAsync(project.Root, "clm/test-branch", ct)).Succeeded);
        Assert.Equal("clm/test-branch", await git.GetCurrentBranchAsync(project.Root, ct));

        ProcessResult log = await processes.RunAsync(new ProcessRequest("git", ["log", "-1", "--format=%s"], project.Root, TimeSpan.FromSeconds(30)), ct);
        Assert.Equal("feat: añade A; con \"comillas\" && símbolos", log.StandardOutput.Trim());
    }

    [Fact]
    public async Task RejectsPathsOutsideRepositoryAndInvalidBranches()
    {
        using var project = new TempProject();
        using var processes = new ProcessTreeManager();
        var git = new GitWorkflowService(processes, new GitSettings());

        await Assert.ThrowsAsync<ArgumentException>(() => git.StageAsync(project.Root, ["../outside.cs"], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => git.CreateBranchAsync(project.Root, "--force", TestContext.Current.CancellationToken));
    }
}
