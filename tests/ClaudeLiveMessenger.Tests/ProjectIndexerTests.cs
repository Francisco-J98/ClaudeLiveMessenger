using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class ProjectIndexerTests
{
    private static readonly PackerSettings Settings = new()
    {
        IgnoredDirectories = [".godot", ".git", "bin", "obj"],
        IgnoredExtensions = [".uid", ".import", ".png"],
        SignatureMapExtensions = [".cs"],
        MaxFileBytes = 1024,
    };

    [Fact]
    public void IndexesRelevantFilesAndSkipsNoise()
    {
        using var project = new TempProject();
        project.Write("scripts/Player.cs", "class P {}");
        project.Write("scripts/Player.cs.uid", "uid://abc");
        project.Write("scenes/Main.tscn", "[gd_scene]");
        project.Write("icon.png", "png");
        project.Write("icon.png.import", "[remap]");
        project.Write(".godot/cache.cfg", "x");
        project.Write(".git/HEAD", "ref");
        project.Write("bin/Debug/a.cs", "class A {}");
        project.Write("big.cs", new string('x', 2048));

        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);

        Assert.Equal(["scenes/Main.tscn", "scripts/Player.cs"], index.Entries.Select(e => e.RelativePath));
        Assert.True(index.TryGet("scripts/Player.cs", out ProjectFileEntry cs));
        Assert.True(cs.IsSignatureCandidate);
        Assert.True(index.TryGet("./scenes\\Main.tscn", out ProjectFileEntry scene));
        Assert.False(scene.IsSignatureCandidate);
        Assert.Equal(4, index.SkippedFiles); // .uid, .png, .import, big.cs
    }

    [Fact]
    public void DoesNotFollowSymlinkedDirectories()
    {
        using var project = new TempProject();
        using var outside = new TempProject("clm-outside-");
        outside.Write("Secret.cs", "class S {}");
        project.Write("a.cs", "class A {}");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(project.Root, "link"), outside.Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Crear enlaces simbólicos requiere privilegios en este sistema.");
        }

        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        Assert.Equal(["a.cs"], index.Entries.Select(e => e.RelativePath));
    }
}
