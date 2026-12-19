using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class DotnetBuildRunnerTests
{
    [Fact]
    public void PrefersSingleCsprojOverGodotGeneratedSln()
    {
        using var project = new TempProject();
        project.Write("Game.csproj", "<Project />");
        project.Write("Game.sln", "");
        Assert.Equal("Game.csproj", DotnetBuildRunner.SelectBuildTarget(project.Root));
    }

    [Fact]
    public void FallsBackToSolutionOrNothing()
    {
        using var project = new TempProject();
        project.Write("A.csproj", "<Project />");
        project.Write("B.csproj", "<Project />");
        Assert.Null(DotnetBuildRunner.SelectBuildTarget(project.Root));

        project.Write("All.slnx", "<Solution />");
        Assert.Equal("All.slnx", DotnetBuildRunner.SelectBuildTarget(project.Root));
    }

    [Fact]
    public void SummaryKeepsUniqueCompilerErrors()
    {
        var result = new ProcessResult(
            1,
            "a.cs(1,1): error CS0103: x [p.csproj]\na.cs(1,1): error CS0103: x [p.csproj]\nBuild FAILED.\n",
            "",
            TimeSpan.Zero,
            false,
            false,
            false);

        Assert.Equal("a.cs(1,1): error CS0103: x [p.csproj]", DotnetBuildRunner.Summarize(result));
    }
}
