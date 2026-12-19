using System.Text;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class AtomicDiffPatcherTests : IDisposable
{
    private readonly string _backups = Directory.CreateTempSubdirectory("clm-bak-").FullName;

    public void Dispose() => Directory.Delete(_backups, recursive: true);

    private AtomicDiffPatcher CreatePatcher(AuditLogger? audit = null) => new(audit) { BackupRoot = _backups };

    private static Task<BuildVerification> Ok(CancellationToken _) =>
        Task.FromResult(new BuildVerification(true, "ok", TimeSpan.Zero));

    private static Task<BuildVerification> Broken(CancellationToken _) =>
        Task.FromResult(new BuildVerification(false, "a.cs(1,1): error CS0103", TimeSpan.Zero));

    [Fact]
    public async Task AppliesMultiFilePatchAndBuildsPreview()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A\n{\n    int x = 1;\n}\n");
        project.Write("b.cs", "class B { }\n");

        PatchParseResult parsed = PatchParser.Parse("""
            FILE: a.cs
            <<<<<<< SEARCH
                int x = 1;
            =======
                int x = 2;
                int y = 3;
            >>>>>>> REPLACE
            FILE: b.cs
            <<<<<<< SEARCH
            class B { }
            =======
            class B { void M() { } }
            >>>>>>> REPLACE
            FILE: dir/c.cs
            <<<<<<< SEARCH
            =======
            class C { }
            >>>>>>> REPLACE
            """);

        AtomicDiffPatcher patcher = CreatePatcher();
        PatchPlan plan = patcher.Prepare(project.Root, parsed);

        Assert.True(plan.IsValid);
        FilePatchPreview a = plan.Previews[0];
        Assert.Equal([new DiffLine(DiffLineKind.Removed, "    int x = 1;"), new DiffLine(DiffLineKind.Added, "    int x = 2;"), new DiffLine(DiffLineKind.Added, "    int y = 3;")], a.Lines);
        Assert.Equal(4, plan.TotalAdded); // 2 en a.cs, 1 en b.cs y 1 en c.cs
        Assert.Equal(2, plan.TotalRemoved);

        // La vista previa no toca el disco.
        Assert.Equal("class B { }\n", project.Read("b.cs"));

        PatchApplyResult result = await patcher.ApplyAsync(plan, Ok, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("class A\n{\n    int x = 2;\n    int y = 3;\n}\n", project.Read("a.cs"));
        Assert.Equal("class B { void M() { } }\n", project.Read("b.cs"));
        Assert.Equal("class C { }\n", project.Read("dir/c.cs"));
        result.Transaction!.Dispose();
    }

    [Fact]
    public async Task FailedBuildRestoresEveryFileAndRemovesCreatedOnes()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A { }\n");
        project.Write("b.cs", "class B { }\n");

        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("""
            FILE: a.cs
            <<<<<<< SEARCH
            class A { }
            =======
            class A { broken
            >>>>>>> REPLACE
            DELETE: b.cs
            FILE: nested/deep/New.cs
            <<<<<<< SEARCH
            =======
            class New { }
            >>>>>>> REPLACE
            """));
        Assert.True(plan.IsValid);

        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, Broken, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(PatchFailureStage.Build, result.FailureStage);
        Assert.Contains("CS0103", result.Build!.Summary, StringComparison.Ordinal);
        Assert.Equal("class A { }\n", project.Read("a.cs"));
        Assert.Equal("class B { }\n", project.Read("b.cs"));
        Assert.False(project.Exists("nested/deep/New.cs"));
        Assert.False(Directory.Exists(Path.Combine(project.Root, "nested")));
    }

    [Fact]
    public async Task VerifierExceptionAlsoRollsBack()
    {
        using var project = new TempProject();
        project.Write("a.cs", "old\n");
        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n"));

        PatchApplyResult result = await CreatePatcher().ApplyAsync(
            plan, _ => throw new System.ComponentModel.Win32Exception("dotnet no encontrado"), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal("old\n", project.Read("a.cs"));
    }

    [Fact]
    public async Task InvalidHunkMeansNothingIsWritten()
    {
        using var project = new TempProject();
        project.Write("a.cs", "one\n");
        project.Write("b.cs", "dup\ndup\n");

        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("""
            FILE: a.cs
            <<<<<<< SEARCH
            one
            =======
            uno
            >>>>>>> REPLACE
            FILE: b.cs
            <<<<<<< SEARCH
            dup
            =======
            x
            >>>>>>> REPLACE
            FILE: c.cs
            <<<<<<< SEARCH
            missing
            =======
            x
            >>>>>>> REPLACE
            """));

        Assert.False(plan.IsValid);
        Assert.Null(plan.Previews[0].Error);
        Assert.Contains("más de una vez", plan.Previews[1].Error, StringComparison.Ordinal);
        Assert.Contains("no existe", plan.Previews[2].Error, StringComparison.Ordinal);

        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, Ok, TestContext.Current.CancellationToken);
        Assert.Equal(PatchFailureStage.Validation, result.FailureStage);
        Assert.Equal("one\n", project.Read("a.cs"));
    }

    [Theory]
    [InlineData("../escape.cs")]
    [InlineData("/etc/passwd")]
    [InlineData("sub/../../escape.cs")]
    public async Task PathTraversalIsBlockedAndAudited(string path)
    {
        using var project = new TempProject();
        using var logDir = new TempProject("clm-audit-");
        using var audit = new AuditLogger(logDir.Root);

        PatchPlan plan = CreatePatcher(audit).Prepare(project.Root, PatchParser.Parse($"FILE: {path}\n<<<<<<< SEARCH\n=======\npwned\n>>>>>>> REPLACE\n"));

        Assert.False(plan.IsValid);
        Assert.StartsWith("Ruta rechazada", plan.Previews[0].Error, StringComparison.Ordinal);
        Assert.False((await CreatePatcher().ApplyAsync(plan, Ok, TestContext.Current.CancellationToken)).Success);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(project.Root)!, "escape.cs")));
        audit.Dispose();
        Assert.Contains("path-rejected", File.ReadAllText(Path.Combine(logDir.Root, AuditLogger.FileName)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetectsFilesChangedAfterPreview()
    {
        using var project = new TempProject();
        project.Write("a.cs", "old\n");
        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n"));

        project.Write("a.cs", "old\n// editado en el IDE\n");
        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, Ok, TestContext.Current.CancellationToken);

        Assert.Equal(PatchFailureStage.StaleFile, result.FailureStage);
        Assert.Equal("old\n// editado en el IDE\n", project.Read("a.cs"));
    }

    [Fact]
    public async Task PreservesCrlfAndBomAndToleratesTrailingWhitespace()
    {
        using var project = new TempProject();
        byte[] original = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("class A\r\n{\r\n    int x = 1;   \r\n}\r\n")];
        project.WriteBytes("a.cs", original);

        // El paquete recortó los espacios finales: SEARCH (dos líneas) no los tiene, así que entra la comparación tolerante.
        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\n    int x = 1;\n}\n=======\n    int x = 2;\n}\n>>>>>>> REPLACE\n"));
        Assert.True(plan.IsValid, plan.Previews[0].Error);

        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, null, TestContext.Current.CancellationToken);
        Assert.True(result.Success);

        byte[] expected = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("class A\r\n{\r\n    int x = 2;\r\n}\r\n")];
        Assert.Equal(expected, project.ReadBytes("a.cs"));
    }

    [Fact]
    public async Task UndoRestoresOriginalStateOnlyIfUntouched()
    {
        using var project = new TempProject();
        project.Write("a.cs", "old\n");
        project.Write("b.cs", "bye\n");
        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("""
            FILE: a.cs
            <<<<<<< SEARCH
            old
            =======
            new
            >>>>>>> REPLACE
            DELETE: b.cs
            FILE: c.cs
            <<<<<<< SEARCH
            =======
            created
            >>>>>>> REPLACE
            """));

        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, Ok, TestContext.Current.CancellationToken);
        using PatchTransaction transaction = result.Transaction!;
        Assert.False(project.Exists("b.cs"));

        Assert.True(transaction.Undo(out string? error), error);
        Assert.Equal("old\n", project.Read("a.cs"));
        Assert.Equal("bye\n", project.Read("b.cs"));
        Assert.False(project.Exists("c.cs"));
        Assert.False(transaction.Undo(out _));
    }

    [Fact]
    public async Task UndoRefusesWhenUserEditedAfterwards()
    {
        using var project = new TempProject();
        project.Write("a.cs", "old\n");
        PatchPlan plan = CreatePatcher().Prepare(project.Root, PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n"));
        PatchApplyResult result = await CreatePatcher().ApplyAsync(plan, Ok, TestContext.Current.CancellationToken);
        using PatchTransaction transaction = result.Transaction!;

        project.Write("a.cs", "new\n// a mano\n");
        Assert.False(transaction.Undo(out string? error));
        Assert.Contains("a.cs", error, StringComparison.Ordinal);
        Assert.Equal("new\n// a mano\n", project.Read("a.cs"));
    }

    [Fact]
    public async Task RealDotnetBuildFailureTriggersRollback()
    {
        using var project = new TempProject();
        project.Write("Demo.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);
        const string original = "public static class Calc\n{\n    public static int Add(int a, int b) => a + b;\n}\n";
        project.Write("Calc.cs", original);

        using var processes = new ProcessTreeManager();
        var runner = new DotnetBuildRunner(processes, new BuildSettings { BuildArguments = ["build", "--nologo", "-v", "q"], TimeoutSeconds = 240 });

        BuildVerification baseline;
        try
        {
            baseline = await runner.BuildAsync(project.Root, TestContext.Current.CancellationToken);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Skip("dotnet no está disponible.");
            return;
        }

        Assert.True(baseline.Success, baseline.Summary);

        AtomicDiffPatcher patcher = CreatePatcher();
        PatchPlan plan = patcher.Prepare(project.Root, PatchParser.Parse("""
            FILE: Calc.cs
            <<<<<<< SEARCH
                public static int Add(int a, int b) => a + b;
            =======
                public static int Add(int a, int b) => a + undefinedVariable;
            >>>>>>> REPLACE
            """));

        PatchApplyResult result = await patcher.ApplyAsync(plan, ct => runner.BuildAsync(project.Root, ct), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(PatchFailureStage.Build, result.FailureStage);
        Assert.Contains("CS0103", result.Build!.Summary, StringComparison.Ordinal);
        Assert.Equal(original, project.Read("Calc.cs"));
    }
}
