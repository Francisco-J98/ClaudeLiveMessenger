using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class ContextPackerZeroAllocTests
{
    private static readonly PackerSettings Settings = new()
    {
        IgnoredDirectories = [".godot", ".git", "bin", "obj"],
        IgnoredExtensions = [".uid", ".import"],
        SignatureMapExtensions = [".cs"],
        MaxFileBytes = 1024 * 1024,
    };

    private static readonly TokenThresholdSettings Thresholds = new();

    private static TempProject CreateProject()
    {
        var project = new TempProject();
        project.Write("scripts/core/Player.cs", CSharpSignatureExtractorTests.Sample);
        project.Write("scripts/ui/Hud.cs", """
            namespace Demo.Ui;
            public sealed class Hud
            {
                public void Show(string text) { System.Console.WriteLine(text); }
                private void Hidden() { }
            }
            """);
        project.Write("scenes/Main.tscn", "[gd_scene format=3]\n");
        project.Write("README.md", "Uso: ```dotnet build```\n```\nbloque\n```   \n");
        return project;
    }

    private static ContextPackRequest Request(params string[] checkedFiles) =>
        new("Demo", "Eres el arquitecto.", "Protocolo diff.", "Añade salto doble.", checkedFiles);

    [Fact]
    public void PackContainsInstructionsMapListAndRequest()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request(), Thresholds);

        string text = Assert.IsType<string>(result.Text);
        Assert.Contains("Eres el arquitecto.", text, StringComparison.Ordinal);
        Assert.Contains("### scripts/core/Player.cs", text, StringComparison.Ordinal);
        Assert.Contains("public void Show(string text);", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Console.WriteLine", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Hidden", text, StringComparison.Ordinal);
        Assert.Contains("## Otros archivos\nREADME.md\nscenes/Main.tscn\n", text, StringComparison.Ordinal);
        Assert.EndsWith("## Petición\nAñade salto doble.\n", text, StringComparison.Ordinal);
        Assert.Equal(2, result.SignatureFiles);
        Assert.Equal(TokenTrafficLight.Green, result.Light);
        Assert.Equal(text.Length, result.PackedChars);
        Assert.Equal((text.Length + 3) / 4, result.EstimatedTokens);
    }

    [Fact]
    public void CheckedFilesAreIncludedVerbatimWithSafeFence()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request("README.md", "scripts/ui/Hud.cs"), Thresholds);
        string text = result.Text!;

        Assert.Equal(2, result.CheckedFilesIncluded);
        // README contiene ``` → la valla debe ser más larga (````) y los espacios finales se recortan.
        Assert.Contains("FILE: README.md\n````markdown\nUso: ```dotnet build```\n```\nbloque\n```\n````\n", text, StringComparison.Ordinal);
        // Los archivos marcados conservan cuerpos y miembros privados.
        Assert.Contains("FILE: scripts/ui/Hud.cs\n```csharp\n", text, StringComparison.Ordinal);
        Assert.Contains("private void Hidden() { }", text, StringComparison.Ordinal);
        // Un archivo marcado no se repite en "Otros archivos".
        Assert.DoesNotContain("## Otros archivos\nREADME.md", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsCheckedFilesOutsideIndexOrRoot()
    {
        using TempProject project = CreateProject();
        project.Write(".godot/editor.cfg", "secret");
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request("../../etc/passwd", ".godot/editor.cfg"), Thresholds);

        Assert.Equal(0, result.CheckedFilesIncluded);
        Assert.All(result.Skipped, s => Assert.Equal(PackSkipReason.NotIndexed, s.Reason));
        Assert.DoesNotContain("secret", result.Text!, StringComparison.Ordinal);
    }

    [Fact]
    public void FolderFilterLimitsMapAndFileList()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request() with { IncludedFolders = ["scripts/ui"] }, Thresholds);

        Assert.Equal(1, result.SignatureFiles);
        Assert.Contains("### scripts/ui/Hud.cs", result.Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("Player", result.Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("README.md", result.Text!, StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectKnowledgeModeReferencesMapInsteadOfInliningIt()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult inline = packer.Pack(index, Request(), Thresholds);
        ContextPackResult reference = packer.Pack(index, Request() with { MapMode = SignatureMapMode.ProjectKnowledgeReference }, Thresholds);

        Assert.Contains(ContextPackerZeroAlloc.ProjectMapFileName, reference.Text!, StringComparison.Ordinal);
        Assert.DoesNotContain("### scripts", reference.Text!, StringComparison.Ordinal);
        Assert.True(reference.PackedChars < inline.PackedChars);
    }

    [Fact]
    public void ExportedMapHasStableFingerprintThatChangesWithApi()
    {
        using TempProject project = CreateProject();
        var indexer = new ProjectIndexer(Settings);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ProjectIndex index = indexer.Index(project.Root, TestContext.Current.CancellationToken);
        SignatureMapExport export = packer.ExportSignatureMap(index, "Demo");
        Assert.StartsWith("# Mapa de firmas: Demo\nHuella: " + export.Fingerprint, export.Text, StringComparison.Ordinal);
        Assert.Equal(export.Fingerprint, packer.ComputeMapFingerprint(index));

        // Cambiar un cuerpo no cambia el mapa; cambiar una firma pública sí.
        project.Write("scripts/ui/Hud.cs", File.ReadAllText(Path.Combine(project.Root, "scripts/ui/Hud.cs")).Replace("WriteLine(text)", "Write(text)", StringComparison.Ordinal));
        Assert.Equal(export.Fingerprint, packer.ComputeMapFingerprint(indexer.Index(project.Root, TestContext.Current.CancellationToken)));

        project.Write("scripts/ui/Hud.cs", "namespace Demo.Ui;\npublic sealed class Hud { public void Show(string text, int ms) { } }\n");
        Assert.NotEqual(export.Fingerprint, packer.ComputeMapFingerprint(indexer.Index(project.Root, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void InheritedSummaryIsIncluded()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request() with { InheritedSummary = "- Objetivo: salto doble\n- Estado: compila" }, Thresholds);

        Assert.Contains("## Resumen heredado de la sesión anterior\n- Objetivo: salto doble", result.Text!, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(ContextPackerZeroAlloc.BuildHandoffRequest("")));
    }

    [Fact]
    public void ApiSplitKeepsTheMapStableAndOnlyTheTurnVolatile()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult first = packer.Pack(index, Request("scenes/Main.tscn") with { InheritedSummary = "- Estado: compila", StableFileList = true }, Thresholds);
        ContextPackResult second = packer.Pack(index, new ContextPackRequest("Demo", "Eres el arquitecto.", "Protocolo diff.", "Otra cosa.", []) { StableFileList = true }, Thresholds);
        (string instructions, string stable, string turn) = AnthropicApiBridge.SplitPackage(first);
        (string instructions2, string stable2, string turn2) = AnthropicApiBridge.SplitPackage(second);

        Assert.Contains("Eres el arquitecto.", instructions, StringComparison.Ordinal);
        Assert.Contains("Protocolo diff.", instructions, StringComparison.Ordinal);
        Assert.StartsWith("## Mapa de firmas", stable, StringComparison.Ordinal);
        Assert.Contains("public sealed class Hud", stable, StringComparison.Ordinal);
        Assert.Contains("## Resumen heredado", turn, StringComparison.Ordinal);
        Assert.Contains("## Archivos completos", turn, StringComparison.Ordinal);
        Assert.EndsWith("Añade salto doble.", turn, StringComparison.Ordinal);

        // Mismo mapa en peticiones distintas: el prefijo en caché no cambia.
        Assert.Equal(instructions, instructions2);
        Assert.Equal(stable, stable2);
        Assert.EndsWith("Otra cosa.", turn2, StringComparison.Ordinal);
    }

    [Fact]
    public void SkipsBinaryFilesWithoutCrashing()
    {
        using TempProject project = CreateProject();
        project.WriteBytes("scripts/Blob.cs", [0x63, 0x00, 0x61]);
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);

        ContextPackResult result = packer.Pack(index, Request(), Thresholds);
        Assert.Contains(result.Skipped, s => s.RelativePath == "scripts/Blob.cs" && s.Reason == PackSkipReason.Binary);
    }

    [Fact]
    public void SignatureMapSavesMostOfALargeProject()
    {
        using var project = new TempProject();
        for (int i = 0; i < 20; i++)
        {
            project.Write($"scripts/Gen{i}.cs", CSharpSignatureExtractorTests.Sample.Replace("Player", $"Player{i}", StringComparison.Ordinal));
        }

        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);
        ContextPackResult result = packer.Measure(index, Request(), Thresholds);

        Assert.Null(result.Text);
        Assert.True(result.SavingsPercent > 40, $"Ahorro: {result.SavingsPercent:0.0}%");
    }

    [Fact]
    public void RepeatedMeasureKeepsAllocationsBounded()
    {
        using TempProject project = CreateProject();
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);
        ContextPackRequest request = Request("scripts/ui/Hud.cs");
        packer.Measure(index, request, Thresholds);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            packer.Measure(index, request, Thresholds);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        // Solo objetos pequeños (handles de archivo, resultado, conjunto de marcados): nunca el contenido del paquete.
        Assert.True(perCall < 8 * 1024, $"{perCall} bytes por medición");
    }
}
