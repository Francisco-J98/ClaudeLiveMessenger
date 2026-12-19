using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class PathGuardTests : IDisposable
{
    private readonly string _root;

    public PathGuardTests()
    {
        _root = PathGuard.NormalizeRoot(Directory.CreateTempSubdirectory("clm-pathguard-").FullName);
        Directory.CreateDirectory(Path.Combine(_root, "scripts"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("scripts/core/Foo.cs")]
    [InlineData("./scripts/../README.md")]
    [InlineData("new/folder/File.cs")]
    public void AcceptsPathsInsideRoot(string relative)
    {
        Assert.True(PathGuard.TryResolveInsideRoot(_root, relative, out string full, out PathRejection reason));
        Assert.Equal(PathRejection.None, reason);
        Assert.StartsWith(_root, full, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../outside.cs", PathRejection.OutsideRoot)]
    [InlineData("scripts/../../outside.cs", PathRejection.OutsideRoot)]
    [InlineData("/etc/passwd", PathRejection.Rooted)]
    [InlineData("C:/Windows/win.ini", PathRejection.Rooted)]
    [InlineData("", PathRejection.Empty)]
    [InlineData("   ", PathRejection.Empty)]
    [InlineData("bad\0name.cs", PathRejection.InvalidCharacters)]
    public void RejectsTraversal(string relative, PathRejection expected)
    {
        Assert.False(PathGuard.TryResolveInsideRoot(_root, relative, out _, out PathRejection reason));
        Assert.Equal(expected, reason);
    }

    [Fact]
    public void RejectsSiblingDirectoryWithSharedPrefix()
    {
        // "/tmp/root-evil" empieza por "/tmp/root" pero no está dentro.
        Assert.False(PathGuard.IsInsideRoot(_root, _root + "-evil" + Path.DirectorySeparatorChar + "x.cs"));
        Assert.True(PathGuard.IsInsideRoot(_root, _root));
    }

    [Fact]
    public void RejectsSymlinkPointingOutsideRoot()
    {
        string outside = Directory.CreateTempSubdirectory("clm-outside-").FullName;
        try
        {
            string link = Path.Combine(_root, "escape");
            try
            {
                Directory.CreateSymbolicLink(link, outside);
            }
            catch (UnauthorizedAccessException)
            {
                Assert.Skip("Crear enlaces simbólicos requiere privilegios en este sistema.");
            }
            catch (IOException)
            {
                Assert.Skip("Crear enlaces simbólicos requiere privilegios en este sistema.");
            }

            Assert.False(PathGuard.TryResolveInsideRoot(_root, "escape/payload.cs", out _, out PathRejection reason));
            Assert.Equal(PathRejection.SymlinkEscape, reason);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }
}
