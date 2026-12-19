using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class ProcessTreeManagerTests
{
    [Theory]
    [InlineData("bash")]
    [InlineData("cmd")]
    [InlineData("./git")]
    [InlineData("../dotnet")]
    [InlineData("git; rm -rf /")]
    public async Task RejectsExecutablesOutsideAllowList(string executable)
    {
        using var manager = new ProcessTreeManager();
        var request = new ProcessRequest(executable, [], Environment.CurrentDirectory, TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => manager.RunAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(0, manager.RunningCount);
    }

    [Fact]
    public async Task RunsDotnetAndCapturesOutput()
    {
        using var manager = new ProcessTreeManager();
        string? version = await manager.TryGetToolVersionAsync("dotnet", TestContext.Current.CancellationToken);

        Assert.NotNull(version);
        Assert.Matches(@"^\d+\.\d+\.\d+", version);
        Assert.Equal(0, manager.RunningCount);
    }

    [Fact]
    public async Task ArgumentsAreNotInterpretedByAShell()
    {
        using var manager = new ProcessTreeManager();
        // Si hubiera shell, "; echo pwned" ejecutaría echo. Con ArgumentList es un único argumento literal para git.
        var request = new ProcessRequest("git", ["--version; echo pwned"], Environment.CurrentDirectory, TimeSpan.FromSeconds(15));

        ProcessResult result;
        try
        {
            result = await manager.RunAsync(request, TestContext.Current.CancellationToken);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("git no está instalado.");
            return;
        }

        Assert.False(result.Succeeded);
        Assert.DoesNotContain("pwned", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TimeoutKillsProcessTree()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Usa 'sleep' de Unix.");
        }

        using var manager = new ProcessTreeManager(["sleep"]);
        var request = new ProcessRequest("sleep", ["30"], Environment.CurrentDirectory, TimeSpan.FromMilliseconds(300));

        ProcessResult result = await manager.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.False(result.Canceled);
        Assert.False(result.Succeeded);
        Assert.True(result.Duration < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CancellationIsReportedSeparatelyFromTimeout()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Usa 'sleep' de Unix.");
        }

        using var manager = new ProcessTreeManager(["sleep"]);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var request = new ProcessRequest("sleep", ["30"], Environment.CurrentDirectory, TimeSpan.FromMinutes(1));

        ProcessResult result = await manager.RunAsync(request, cts.Token);

        Assert.True(result.Canceled);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task MissingToolReturnsNullVersion()
    {
        using var manager = new ProcessTreeManager(["clm-tool-that-does-not-exist"]);
        Assert.Null(await manager.TryGetToolVersionAsync("clm-tool-that-does-not-exist", TestContext.Current.CancellationToken));
    }
}
