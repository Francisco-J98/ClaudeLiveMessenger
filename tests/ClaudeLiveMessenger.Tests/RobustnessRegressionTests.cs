using System.Security.Cryptography;
using System.Text;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

/// <summary>
/// Regresiones de la auditoría 0.3.0: errores silenciosos, cuellos de botella y fugas corregidos.
/// Cada test reproduce el fallo original.
/// </summary>
public sealed class RobustnessRegressionTests : IDisposable
{
    private static readonly PackerSettings Settings = new()
    {
        IgnoredDirectories = [".godot", ".git", "bin", "obj"],
        IgnoredExtensions = [".uid", ".import"],
        SignatureMapExtensions = [".cs"],
        MaxFileBytes = 1024 * 1024,
    };

    private static readonly TokenThresholdSettings Thresholds = new();

    private readonly string _scratch = Directory.CreateTempSubdirectory("clm-reg-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_scratch, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private AtomicDiffPatcher CreatePatcher() => new() { BackupRoot = Path.Combine(_scratch, "backups") };

    // ───────────── Parcheador ─────────────

    [Fact]
    public void TruncatedReplaceBlockIsRejectedInsteadOfApplied()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A\n{\n    int x = 1;\n}\n");

        // Respuesta cortada por max_tokens: el REPLACE no llega a cerrarse.
        PatchParseResult parsed = PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\n    int x = 1;\n=======\n    int x = Compute(");

        FilePatch patch = Assert.Single(parsed.Files);
        Assert.NotNull(patch.ParseError);
        Assert.Empty(patch.Hunks);

        PatchPlan plan = CreatePatcher().Prepare(project.Root, parsed);
        Assert.False(plan.IsValid);
        Assert.Contains("cortada", plan.Previews[0].Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosedBlocksStillParseNextToATruncatedOne()
    {
        PatchParseResult parsed = PatchParser.Parse("""
            FILE: a.cs
            <<<<<<< SEARCH
            one
            =======
            two
            >>>>>>> REPLACE
            FILE: b.cs
            <<<<<<< SEARCH
            three
            =======
            fo
            """);

        Assert.Equal(2, parsed.Files.Count);
        Assert.Null(parsed.Files[0].ParseError);
        Assert.Single(parsed.Files[0].Hunks);
        Assert.NotNull(parsed.Files[1].ParseError);
    }

    [Fact]
    public async Task NonUtf8FileIsNotPatchedNorCorrupted()
    {
        using var project = new TempProject();
        // Windows-1252: "// año" con 0xF1, que no es UTF-8 válido.
        byte[] original = [.. "// a"u8, 0xF1, .. "o\nclass A { int x = 1; }\n"u8];
        project.WriteBytes("legacy.cs", original);

        PatchParseResult parsed = PatchParser.Parse("FILE: legacy.cs\n<<<<<<< SEARCH\nint x = 1;\n=======\nint x = 2;\n>>>>>>> REPLACE\n");
        AtomicDiffPatcher patcher = CreatePatcher();
        PatchPlan plan = patcher.Prepare(project.Root, parsed);

        Assert.False(plan.IsValid);
        Assert.Contains("UTF-8", plan.Previews[0].Error, StringComparison.Ordinal);
        PatchApplyResult result = await patcher.ApplyAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Equal(original, project.ReadBytes("legacy.cs"));
    }

    [Theory]
    [InlineData(new byte[] { 0x63, 0x6C, 0x61, 0x73, 0x73 }, true)]
    [InlineData(new byte[] { 0xC3, 0xB1 }, true)]
    [InlineData(new byte[] { 0xF1, 0x6F }, false)]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x61, 0x00 }, false)]
    public void DetectsPatchableText(byte[] bytes, bool expected) =>
        Assert.Equal(expected, AtomicDiffPatcher.IsPatchableText(bytes));

    [Fact]
    public async Task FailedBuildRollsBackAndTheSamePlanCanBeRetried()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A { int x = 1; }\n");
        PatchParseResult parsed = PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nint x = 1;\n=======\nint x = 2;\n>>>>>>> REPLACE\n");
        AtomicDiffPatcher patcher = CreatePatcher();
        PatchPlan plan = patcher.Prepare(project.Root, parsed);

        PatchApplyResult failed = await patcher.ApplyAsync(
            plan,
            _ => Task.FromResult(new BuildVerification(false, "a.cs(1,1): error CS0103", TimeSpan.Zero)),
            TestContext.Current.CancellationToken);

        Assert.False(failed.Success);
        Assert.True(failed.CanRetry);
        Assert.Equal("class A { int x = 1; }\n", project.Read("a.cs"));

        PatchApplyResult retried = await patcher.ApplyAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(retried.Success);
        Assert.Equal("class A { int x = 2; }\n", project.Read("a.cs"));
        retried.Transaction!.Dispose();
    }

    [Fact]
    public async Task VerificationThatThrowsStillRollsBack()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A { int x = 1; }\n");
        PatchParseResult parsed = PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nint x = 1;\n=======\nint x = 2;\n>>>>>>> REPLACE\n");
        AtomicDiffPatcher patcher = CreatePatcher();

        PatchApplyResult result = await patcher.ApplyAsync(
            patcher.Prepare(project.Root, parsed),
            _ => throw new InvalidOperationException("dotnet no encontrado"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal("class A { int x = 1; }\n", project.Read("a.cs"));
    }

    [Fact]
    public async Task ReleasedPlanAndDisposedTransactionDropTheirContent()
    {
        using var project = new TempProject();
        project.Write("a.cs", "class A { int x = 1; }\n");
        PatchParseResult parsed = PatchParser.Parse("FILE: a.cs\n<<<<<<< SEARCH\nint x = 1;\n=======\nint x = 2;\n>>>>>>> REPLACE\n");
        AtomicDiffPatcher patcher = CreatePatcher();
        PatchPlan plan = patcher.Prepare(project.Root, parsed);

        PatchApplyResult applied = await patcher.ApplyAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        PatchTransaction transaction = applied.Transaction!;
        Assert.True(Directory.Exists(transaction.BackupDirectory));

        transaction.Dispose();
        plan.Release();

        Assert.False(Directory.Exists(transaction.BackupDirectory));
        Assert.False(plan.IsValid);
        Assert.Single(plan.Previews); // la vista previa sigue disponible para pintarla
        Assert.False(transaction.Undo(out string? error));
        Assert.NotNull(error);
        Assert.Equal("class A { int x = 2; }\n", project.Read("a.cs"));
        PatchApplyResult again = await patcher.ApplyAsync(plan, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(again.Success);
    }

    [Fact]
    public void PurgesOnlyStaleBackupFolders()
    {
        AtomicDiffPatcher patcher = CreatePatcher();
        string old = Path.Combine(patcher.BackupRoot, "20200101-000000-aaaaaaaa");
        string fresh = Path.Combine(patcher.BackupRoot, "20991231-000000-bbbbbbbb");
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(fresh);
        File.WriteAllText(Path.Combine(old, "a.cs.bak"), "x");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));

        int removed = patcher.PurgeStaleBackups(TimeSpan.FromDays(7));

        Assert.Equal(1, removed);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));
    }

    [Fact]
    public void PurgeWithoutBackupFolderDoesNothing() =>
        Assert.Equal(0, new AtomicDiffPatcher { BackupRoot = Path.Combine(_scratch, "missing") }.PurgeStaleBackups(TimeSpan.Zero));

    // ───────────── Empaquetador: caché de firmas ─────────────

    [Fact]
    public void SignatureCacheServesUnchangedFilesAndMatchesAColdPacker()
    {
        using var project = new TempProject();
        project.Write("scripts/core/Player.cs", CSharpSignatureExtractorTests.Sample);
        project.Write("scripts/ui/Hud.cs", "namespace Demo.Ui;\npublic sealed class Hud\n{\n    public void Show(string text) { }\n}\n");
        project.Write("scripts/ui/Private.cs", "namespace Demo.Ui;\nclass Hidden\n{\n    private void Nothing() { }\n}\n");
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        var request = new ContextPackRequest("Demo", "Eres el arquitecto.", "Protocolo diff.", "Petición.", []);

        using var packer = new ContextPackerZeroAlloc(Settings);
        string first = packer.Pack(index, request, Thresholds).Text!;
        Assert.Equal(0, packer.LastSignatureCacheHits);

        string second = packer.Pack(index, request, Thresholds).Text!;
        Assert.Equal(3, packer.LastSignatureCacheHits);
        Assert.Equal(first, second);

        using var cold = new ContextPackerZeroAlloc(Settings);
        Assert.Equal(cold.Pack(index, request, Thresholds).Text, second);
        Assert.Equal(cold.ComputeMapFingerprint(index), packer.ComputeMapFingerprint(index));
    }

    [Fact]
    public void SignatureCacheNoticesEditedAndDeletedFiles()
    {
        using var project = new TempProject();
        string hud = project.Write("Hud.cs", "public sealed class Hud\n{\n    public void Show(string text) { }\n}\n");
        project.Write("Other.cs", "public sealed class Other\n{\n    public int Count() => 0;\n}\n");
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);
        string before = packer.ComputeMapFingerprint(index);

        // Mismo tamaño no basta para engañar a la caché: cambia la fecha de modificación.
        File.WriteAllText(hud, "public sealed class Hud\n{\n    public void Hide(string text) { }\n}\n");
        File.SetLastWriteTimeUtc(hud, DateTime.UtcNow.AddSeconds(5));
        string edited = packer.ComputeMapFingerprint(index);
        Assert.NotEqual(before, edited);
        Assert.Equal(1, packer.LastSignatureCacheHits);

        SignatureMapExport export = packer.ExportSignatureMap(index, "Demo");
        Assert.Contains("Hide(string text)", export.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Show(string text)", export.Text, StringComparison.Ordinal);

        // Archivo borrado sin reindexar: se omite, no se sirve una firma caducada.
        File.Delete(hud);
        var skipped = packer.Pack(index, new ContextPackRequest("Demo", "p", "d", "r", []), Thresholds);
        Assert.DoesNotContain("class Hud", skipped.Text, StringComparison.Ordinal);
        Assert.Contains(skipped.Skipped, s => s.RelativePath == "Hud.cs");
    }

    [Fact]
    public void CachedFileReplacedBySymlinkOutsideTheProjectIsNotRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Crear enlaces simbólicos en Windows requiere privilegios.");
        using var project = new TempProject();
        string inside = project.Write("Inside.cs", "public sealed class Inside\n{\n    public void Ok() { }\n}\n");
        string outside = Path.Combine(_scratch, "Secret.cs");
        File.WriteAllText(outside, "public sealed class Secret\n{\n    public void Leak() { }\n}\n");
        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        using var packer = new ContextPackerZeroAlloc(Settings);
        Assert.Contains("Inside", packer.ExportSignatureMap(index, "Demo").Text, StringComparison.Ordinal);

        // La ruta ya está en caché como válida; ahora pasa a apuntar fuera de la raíz.
        File.Delete(inside);
        File.CreateSymbolicLink(inside, outside);

        string map = packer.ExportSignatureMap(index, "Demo").Text;
        Assert.DoesNotContain("Leak", map, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret", map, StringComparison.Ordinal);
    }

    [Fact]
    public void WarmMeasureIsMuchCheaperThanReparsing()
    {
        using var project = new TempProject();
        var source = new StringBuilder("namespace Big;\npublic class Big\n{\n");
        for (int i = 0; i < 400; i++)
        {
            source.Append("    public int Method").Append(i).Append("(int a, int b)\n    {\n        return a + b + ").Append(i).Append(";\n    }\n\n");
        }

        source.Append("}\n");
        for (int i = 0; i < 40; i++)
        {
            project.Write($"src/Big{i}.cs", source.ToString());
        }

        ProjectIndex index = new ProjectIndexer(Settings).Index(project.Root, TestContext.Current.CancellationToken);
        var request = new ContextPackRequest("Big", "p", "d", "r", []);
        using var packer = new ContextPackerZeroAlloc(Settings);
        packer.Measure(index, request, Thresholds);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            packer.Measure(index, request, Thresholds);
        }

        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 20;
        Assert.Equal(40, packer.LastSignatureCacheHits);
        // 40 archivos servidos de caché: solo rutas y handles, muy por debajo del contenido (~1 MB de fuente).
        Assert.True(perCall < 64 * 1024, $"{perCall} bytes por medición");
    }

    // ───────────── Historial ─────────────

    [Fact]
    public void DeferredHistoryIsWrittenOnFlushAndOnDispose()
    {
        string dir = Path.Combine(_scratch, "history");
        string file = Path.Combine(dir, "opus.json");
        var store = new ChatHistoryStore(dir, writeDelay: TimeSpan.FromMinutes(10));
        store.Append("opus", ChatAuthor.User, ChatEntryKind.Text, "hola");

        Assert.False(File.Exists(file)); // aún no se ha tocado el disco
        Assert.Single(store.Get("opus")); // pero la conversación ya lo tiene

        store.Flush();
        Assert.Contains("hola", File.ReadAllText(file), StringComparison.Ordinal);

        store.Append("opus", ChatAuthor.Contact, ChatEntryKind.Text, "respuesta");
        store.Dispose();
        Assert.Equal(["hola", "respuesta"], new ChatHistoryStore(dir).Get("opus").Select(e => e.Text));
    }

    [Fact]
    public async Task DeferredHistoryIsWrittenInTheBackground()
    {
        string dir = Path.Combine(_scratch, "history-bg");
        using var store = new ChatHistoryStore(dir, writeDelay: TimeSpan.FromMilliseconds(30));
        store.Append("opus", ChatAuthor.User, ChatEntryKind.Text, "uno");
        store.Append("opus", ChatAuthor.User, ChatEntryKind.Text, "dos");

        string file = Path.Combine(dir, "opus.json");
        for (int i = 0; i < 100 && !File.Exists(file); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(File.Exists(file));
        Assert.Contains("dos", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public void CorruptHistoryIsPreservedBeforeBeingReplaced()
    {
        string dir = Path.Combine(_scratch, "history-corrupt");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "opus.json");
        File.WriteAllText(file, "{ \"entries\": [ { \"text\": \"cortado");

        var store = new ChatHistoryStore(dir);
        Assert.Empty(store.Get("opus"));
        store.Append("opus", ChatAuthor.User, ChatEntryKind.Text, "nuevo");

        Assert.Contains("cortado", File.ReadAllText(file + ".corrupt"), StringComparison.Ordinal);
        Assert.Contains("nuevo", File.ReadAllText(file), StringComparison.Ordinal);
    }

    // ───────────── Auditoría, credenciales, formato ─────────────

    [Fact]
    public void AuditWriteAfterDisposeIsIgnored()
    {
        var logger = new AuditLogger(Path.Combine(_scratch, "logs"));
        logger.Info(AuditCategory.App, "start", "-", "ok");
        logger.Dispose();

        logger.Info(AuditCategory.Build, "dotnet-build", "late", "ok"); // una compilación que acaba tras cerrar
        Assert.DoesNotContain("late", File.ReadAllText(logger.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void AuditWriteFailureDoesNotBreakTheCaller()
    {
        string dir = Path.Combine(_scratch, "logs-locked");
        var logger = new AuditLogger(dir);
        // Un directorio donde debería estar el archivo hace fallar la apertura.
        Directory.CreateDirectory(logger.FilePath);

        logger.Info(AuditCategory.Patch, "write", "a.cs", "ok");

        Assert.Equal(1, logger.FailedWrites);
        logger.Dispose();
    }

    [Fact]
    public void UnreadableSecretStoreCanBeOverwrittenWithANewSecret()
    {
        string dir = Path.Combine(_scratch, "secrets");
        var store = new LocalSecretStore(dir);
        store.Set(SecretKeys.GitHubToken, "ghp_old");
        byte[] raw = File.ReadAllBytes(store.CredentialsPath);
        raw[^1] ^= 0xFF;
        File.WriteAllBytes(store.CredentialsPath, raw);

        Assert.ThrowsAny<CryptographicException>(() => store.TryGet(SecretKeys.GitHubToken, out _));
        Assert.False(store.TryGetOrDefault(SecretKeys.GitHubToken, out string missing));
        Assert.Equal(string.Empty, missing);

        store.Set(SecretKeys.GitHubToken, "ghp_new"); // antes lanzaba para siempre: no se podía volver a iniciar sesión
        Assert.True(new LocalSecretStore(dir).TryGet(SecretKeys.GitHubToken, out string value));
        Assert.Equal("ghp_new", value);
    }

    [Theory]
    [InlineData(999_949, "~999.9k")]
    [InlineData(999_950, "~1M")]
    [InlineData(999_999, "~1M")]
    [InlineData(1_250_000, "~1.3M")]
    public void TokenFormatNeverShowsOneThousandK(long tokens, string expected)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        Assert.True(FormatHelperZeroAlloc.TryFormatTokens(tokens, buffer, out int written));
        Assert.Equal(expected, buffer[..written].ToString());
    }

    // ───────────── Procesos ─────────────

    [Fact]
    public async Task ProcessWhoseChildKeepsThePipeOpenDoesNotHang()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "El alias de git usa /bin/sh.");
        using var manager = new ProcessTreeManager();
        Assert.SkipWhen(await manager.TryGetToolVersionAsync("git", TestContext.Current.CancellationToken) is null, "git no está instalado.");

        // git termina enseguida, pero deja un nieto en segundo plano con stdout heredado (como hacen los nodos de
        // MSBuild o un credential helper). Antes la lectura de la salida esperaba a ese nieto indefinidamente.
        var request = new ProcessRequest("git", ["-c", "alias.linger=!echo listo; sleep 25 &", "linger"], _scratch, TimeSpan.FromSeconds(60));
        ProcessResult result = await manager.RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("listo", result.StandardOutput, StringComparison.Ordinal);
        Assert.True(result.Duration < TimeSpan.FromSeconds(15), $"Tardó {result.Duration.TotalSeconds:0.0} s");
        Assert.Equal(0, manager.RunningCount);
    }
}
