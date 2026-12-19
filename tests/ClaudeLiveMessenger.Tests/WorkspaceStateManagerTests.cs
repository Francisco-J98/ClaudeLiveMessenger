using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class WorkspaceStateManagerTests
{
    [Fact]
    public void RoundTripsState()
    {
        using var dir = new TempProject("clm-state-");
        var manager = new WorkspaceStateManager(Path.Combine(dir.Root, WorkspaceStateManager.FileName));
        string projectPath = Path.Combine(dir.Root, "game");

        WorkspaceState state = manager.Load();
        WorkspaceStateManager.TouchProject(state, projectPath);
        state.CheckedFiles.Add("scripts/Player.cs");
        state.IncludedFolders.Add("scripts/");
        state.Theme = "night";
        state.Locale = "fr";
        state.UseProjectKnowledgeMap = true;
        state.UploadedMapFingerprint = "abc";
        state.InheritedSummary = "- estado";
        manager.Save(state);

        WorkspaceState loaded = manager.Load();
        Assert.Equal(PathGuard.NormalizeRoot(projectPath), loaded.LastProjectPath);
        Assert.Equal(["scripts/Player.cs"], loaded.CheckedFiles);
        Assert.Equal(["scripts"], loaded.IncludedFolders);
        Assert.Equal("night", loaded.Theme);
        Assert.Equal("fr", loaded.Locale);
        Assert.True(loaded.UseProjectKnowledgeMap);
        Assert.Equal("abc", loaded.UploadedMapFingerprint);
        Assert.Contains("\"checked_files\"", File.ReadAllText(manager.StateFilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizesTamperedState()
    {
        using var dir = new TempProject("clm-state-");
        string path = Path.Combine(dir.Root, WorkspaceStateManager.FileName);
        File.WriteAllText(path, """
            {
              "theme": "hacker",
              "locale": "xx",
              "last_project_path": "relative/path",
              "checked_files": ["../secret.txt", "/etc/passwd", "C:/win.ini", "ok.cs", "ok.cs", "a/../../b.cs"],
              "recent_projects": ["relative", ""]
            }
            """);

        WorkspaceState state = new WorkspaceStateManager(path).Load();

        Assert.Equal(WorkspaceStateManager.DefaultTheme, state.Theme);
        Assert.Equal(WorkspaceStateManager.DefaultLocale, state.Locale);
        Assert.Null(state.LastProjectPath);
        Assert.Equal(["ok.cs"], state.CheckedFiles);
        Assert.Empty(state.RecentProjects);
    }

    [Fact]
    public void CorruptFileFallsBackToDefaults()
    {
        using var dir = new TempProject("clm-state-");
        string path = Path.Combine(dir.Root, WorkspaceStateManager.FileName);
        File.WriteAllText(path, "{ roto");

        WorkspaceState state = new WorkspaceStateManager(path).Load();
        Assert.Equal("light", state.Theme);
    }

    [Fact]
    public void SwitchingProjectClearsProjectSpecificData()
    {
        using var dir = new TempProject("clm-state-");
        var state = new WorkspaceState();
        WorkspaceStateManager.TouchProject(state, Path.Combine(dir.Root, "one"));
        state.CheckedFiles.Add("a.cs");
        state.InheritedSummary = "x";
        state.UploadedMapFingerprint = "f";

        WorkspaceStateManager.TouchProject(state, Path.Combine(dir.Root, "two"));

        Assert.Empty(state.CheckedFiles);
        Assert.Null(state.InheritedSummary);
        Assert.Null(state.UploadedMapFingerprint);
        Assert.Equal(2, state.RecentProjects.Count);
        Assert.EndsWith("two", state.RecentProjects[0], StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveRecentProjectOnlyEditsStateAndNeverTouchesDisk()
    {
        using var dir = new TempProject("clm-state-");
        dir.Write("one/keep.cs", "class Keep {}");
        string one = Path.Combine(dir.Root, "one");
        string two = Path.Combine(dir.Root, "two");
        var state = new WorkspaceState();
        WorkspaceStateManager.TouchProject(state, one);
        WorkspaceStateManager.TouchProject(state, two);

        Assert.True(WorkspaceStateManager.RemoveRecentProject(state, one + Path.DirectorySeparatorChar));

        Assert.Equal([PathGuard.NormalizeRoot(two)], state.RecentProjects);
        Assert.Equal(PathGuard.NormalizeRoot(two), state.LastProjectPath);
        Assert.True(File.Exists(Path.Combine(one, "keep.cs")));
        Assert.False(WorkspaceStateManager.RemoveRecentProject(state, one));
        Assert.False(WorkspaceStateManager.RemoveRecentProject(state, "relative/path"));
    }

    [Fact]
    public void RemovingTheLastProjectStopsItFromReopeningAndDropsItsSelections()
    {
        using var dir = new TempProject("clm-state-");
        string one = Path.Combine(dir.Root, "one");
        var state = new WorkspaceState();
        WorkspaceStateManager.TouchProject(state, one);
        state.CheckedFiles.Add("a.cs");
        state.IncludedFolders.Add("src");
        state.InheritedSummary = "x";
        state.UploadedMapFingerprint = "f";

        Assert.True(WorkspaceStateManager.RemoveRecentProject(state, one));

        Assert.Empty(state.RecentProjects);
        Assert.Null(state.LastProjectPath);
        Assert.Empty(state.CheckedFiles);
        Assert.Empty(state.IncludedFolders);
        Assert.Null(state.InheritedSummary);
        Assert.Null(state.UploadedMapFingerprint);
    }

    [Fact]
    public void RemovedRecentProjectStaysRemovedAfterSaveAndLoad()
    {
        using var dir = new TempProject("clm-state-");
        var manager = new WorkspaceStateManager(Path.Combine(dir.Root, WorkspaceStateManager.FileName));
        var state = new WorkspaceState();
        WorkspaceStateManager.TouchProject(state, Path.Combine(dir.Root, "one"));
        WorkspaceStateManager.TouchProject(state, Path.Combine(dir.Root, "two"));
        WorkspaceStateManager.RemoveRecentProject(state, Path.Combine(dir.Root, "one"));
        manager.Save(state);

        WorkspaceState loaded = manager.Load();
        Assert.Single(loaded.RecentProjects);
        Assert.EndsWith("two", loaded.RecentProjects[0], StringComparison.Ordinal);
    }

    [Fact]
    public void RetainIndexedSelectionsDropsMissingFiles()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A {}");
        ProjectIndex index = new ProjectIndexer(new PackerSettings()).Index(project.Root, TestContext.Current.CancellationToken);
        var state = new WorkspaceState { CheckedFiles = ["a.cs", "deleted.cs"] };

        WorkspaceStateManager.RetainIndexedSelections(state, index);
        Assert.Equal(["a.cs"], state.CheckedFiles);
    }
}

public sealed class ClaudeProjectLinkTests
{
    [Theory]
    [InlineData("https://claude.ai/project/0198abcd", true)]
    [InlineData("https://claude.ai/new", true)]
    [InlineData("http://claude.ai/project/x", false)]
    [InlineData("https://evil-claude.ai/project/x", false)]
    [InlineData("https://claude.ai.evil.com/x", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("", false)]
    public void OnlyHttpsClaudeUrlsAreAccepted(string url, bool expected) =>
        Assert.Equal(expected, WorkspaceStateManager.IsClaudeUrl(url));

    [Fact]
    public void LinkingAProjectToAFolderReplacesThePreviousLink()
    {
        var state = new WorkspaceState();
        string folder = Path.Combine(Path.GetTempPath(), "game");

        Assert.True(WorkspaceStateManager.AddClaudeProject(state, "Juego v1", "https://claude.ai/project/one", folder));
        Assert.True(WorkspaceStateManager.AddClaudeProject(state, "Juego v2", "https://claude.ai/project/two", folder));
        Assert.False(WorkspaceStateManager.AddClaudeProject(state, "Malo", "https://example.com", null));

        Assert.Equal(2, state.ClaudeProjects.Count);
        Assert.Equal("Juego v2", WorkspaceStateManager.LinkedClaudeProject(state, folder)!.Name);
        Assert.Null(state.ClaudeProjects[0].LocalProjectPath);
    }

    [Fact]
    public void SanitizeDropsInvalidProjects()
    {
        var state = new WorkspaceState
        {
            ClaudeProjects =
            [
                new ClaudeProjectLink { Name = "ok", Url = "https://claude.ai/project/x", LocalProjectPath = "relative" },
                new ClaudeProjectLink { Name = "bad", Url = "javascript:alert(1)" },
                new ClaudeProjectLink { Name = "", Url = "https://claude.ai/project/y" },
            ],
        };

        WorkspaceStateManager.Sanitize(state);

        ClaudeProjectLink kept = Assert.Single(state.ClaudeProjects);
        Assert.Equal("ok", kept.Name);
        Assert.Null(kept.LocalProjectPath);
    }
}
