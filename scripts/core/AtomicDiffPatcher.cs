using System.Text;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Motor de parches atómicos multi-archivo ("Todo o Nada"):
/// <list type="number">
/// <item><see cref="Prepare"/>: valida rutas con <see cref="PathGuard"/>, localiza cada SEARCH (exacto o tolerante a espacios finales)
/// y calcula en memoria el contenido final y la vista previa rojo/verde. No toca el disco.</item>
/// <item><see cref="ApplyAsync"/>: comprueba que nada cambió desde la vista previa, guarda copias <c>.bak</c>, escribe todos los archivos
/// de forma atómica, ejecuta la verificación (p. ej. <c>dotnet build</c>) y, si algo falla, restaura todo al instante.</item>
/// <item><see cref="PatchTransaction.Undo"/>: botón "Deshacer" tras un parche correcto.</item>
/// </list>
/// Conserva la codificación (BOM UTF-8) y el estilo de salto de línea (LF/CRLF) de cada archivo.
/// </summary>
public sealed class AtomicDiffPatcher(AuditLogger? audit = null)
{
    private const int MaxPreviewContext = 3;
    private const int MaxPreviewLinesPerFile = 400;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UTF8Encoding Utf8Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Las copias de seguridad de sesiones anteriores se borran pasado este tiempo.</summary>
    public static readonly TimeSpan DefaultBackupRetention = TimeSpan.FromDays(7);

    private readonly Lock _gate = new();
    private int _busy;

    /// <summary>Directorio base de las copias de seguridad.</summary>
    public string BackupRoot { get; init; } = Path.Combine(Path.GetTempPath(), "clm-backups");

    public PatchPlan Prepare(string projectRoot, PatchParseResult parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        string root = PathGuard.NormalizeRoot(projectRoot);
        var previews = new List<FilePatchPreview>(parsed.Files.Count);
        var prepared = new List<PreparedFile>(parsed.Files.Count);

        foreach (FilePatch patch in parsed.Files)
        {
            (FilePatchPreview preview, PreparedFile? file) = PrepareFile(root, patch);
            previews.Add(preview);
            if (file is not null)
            {
                prepared.Add(file);
            }
        }

        return new PatchPlan(root, previews, prepared);
    }

    /// <summary>
    /// Aplica el plan. <paramref name="verify"/> se ejecuta con los archivos ya escritos; si devuelve fallo
    /// (o lanza), se revierte todo.
    /// </summary>
    public async Task<PatchApplyResult> ApplyAsync(
        PatchPlan plan,
        Func<CancellationToken, Task<BuildVerification>>? verify = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.IsValid)
        {
            return Fail(PatchFailureStage.Validation, "El parche contiene errores: revisa la vista previa.", null);
        }

        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return Fail(PatchFailureStage.Validation, "Ya hay un parche aplicándose.", null) with { CanRetry = true };
        }

        try
        {
            PatchTransaction transaction;
            lock (_gate)
            {
                string? stale = FindStaleFile(plan.Prepared);
                if (stale is not null)
                {
                    return Fail(PatchFailureStage.StaleFile, $"'{stale}' cambió desde la vista previa. Vuelve a generar la vista previa.", null);
                }

                string backupDirectory = Path.Combine(BackupRoot, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
                transaction = new PatchTransaction(plan.Root, plan.Prepared, backupDirectory);

                try
                {
                    transaction.WriteBackups();
                    transaction.WriteAll();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Cualquier fallo a mitad de escritura (E/S, permisos, ruta no admitida…) deshace lo ya escrito.
                    IReadOnlyList<string> unrestored = transaction.Rollback();
                    if (unrestored.Count == 0)
                    {
                        transaction.Dispose();
                    }

                    return Fail(PatchFailureStage.Write, "Error al escribir: " + ex.Message + RestoreWarning(unrestored, transaction), null);
                }
            }

            Log(AuditLevel.Info, "write", plan, "ok", $"+{plan.TotalAdded} -{plan.TotalRemoved}");

            if (verify is not null)
            {
                BuildVerification build;
                try
                {
                    build = await verify(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    build = new BuildVerification(false, "La verificación no pudo ejecutarse: " + ex.Message, TimeSpan.Zero);
                }

                if (!build.Success)
                {
                    IReadOnlyList<string> unrestored;
                    lock (_gate)
                    {
                        unrestored = transaction.Rollback();
                        if (unrestored.Count == 0)
                        {
                            transaction.Dispose();
                        }
                    }

                    if (unrestored.Count > 0)
                    {
                        // Un archivo bloqueado (antivirus, compilador aún cerrándose) impidió restaurarlo: se dice
                        // con claridad y se conservan las copias .bak en lugar de afirmar que todo se restauró.
                        Log(AuditLevel.Error, "build", plan, "rollback-incomplete", string.Join(',', unrestored));
                        return Fail(PatchFailureStage.Build, "La compilación falló." + RestoreWarning(unrestored, transaction), build);
                    }

                    Log(AuditLevel.Error, "build", plan, "rolled-back", build.Summary);
                    return Fail(PatchFailureStage.Build, "La compilación falló: se restauraron todos los archivos.", build) with { CanRetry = true };
                }

                Log(AuditLevel.Info, "build", plan, "ok", null);
                return new PatchApplyResult(true, PatchFailureStage.None, "Parche aplicado y compilado.", build, transaction);
            }

            return new PatchApplyResult(true, PatchFailureStage.None, "Parche aplicado.", null, transaction);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }

        PatchApplyResult Fail(PatchFailureStage stage, string message, BuildVerification? build)
        {
            Log(AuditLevel.Warning, "apply", plan, stage.ToString(), message);
            return new PatchApplyResult(false, stage, message, build, null);
        }
    }

    /// <summary>
    /// Borra las carpetas de copias de seguridad más antiguas que <paramref name="maxAge"/> (las de sesiones
    /// anteriores, cuyo "Deshacer" ya no existe). Devuelve cuántas se borraron. Nunca lanza.
    /// </summary>
    public int PurgeStaleBackups(TimeSpan maxAge)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(BackupRoot))
            {
                return 0;
            }

            DateTime limit = DateTime.UtcNow - maxAge;
            foreach (string directory in Directory.EnumerateDirectories(BackupRoot))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(directory) < limit)
                    {
                        Directory.Delete(directory, recursive: true);
                        removed++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // En uso o sin permisos: se intentará en el próximo arranque.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin acceso al directorio temporal: no es crítico.
        }

        return removed;
    }

    private static string RestoreWarning(IReadOnlyList<string> unrestored, PatchTransaction transaction) =>
        unrestored.Count == 0
            ? string.Empty
            : $" ATENCIÓN: no se pudieron restaurar {string.Join(", ", unrestored)}. Sus copias originales están en '{transaction.BackupDirectory}'.";

    private (FilePatchPreview Preview, PreparedFile? File) PrepareFile(string root, FilePatch patch)
    {
        if (!PathGuard.TryResolveInsideRoot(root, patch.RelativePath, out string fullPath, out PathRejection rejection))
        {
            Log(AuditLevel.Warning, "path-rejected", patch.RelativePath, rejection.ToString());
            return (Error($"Ruta rechazada ({rejection})."), null);
        }

        if (patch.ParseError is not null)
        {
            return (Error(patch.ParseError), null);
        }

        byte[]? originalBytes;
        try
        {
            originalBytes = File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (Error("No se pudo leer el archivo: " + ex.Message), null);
        }

        if (originalBytes is not null && patch.Operation != PatchOperation.Delete && !IsPatchableText(originalBytes))
        {
            // Decodificar como UTF-8 un archivo binario, UTF-16 o ANSI y volver a escribirlo destruiría todos
            // sus caracteres no ASCII sin avisar.
            return (Error("El archivo no es texto UTF-8 (binario u otra codificación): no se puede parchear sin dañarlo."), null);
        }

        switch (patch.Operation)
        {
            case PatchOperation.Delete:
            {
                if (originalBytes is null)
                {
                    return (Error("El archivo a borrar no existe."), null);
                }

                string[] lines = Decode(originalBytes, out _, out _).Split('\n');
                var diff = new List<DiffLine>();
                foreach (string line in lines.Take(MaxPreviewLinesPerFile))
                {
                    diff.Add(new DiffLine(DiffLineKind.Removed, line));
                }

                return (new FilePatchPreview(patch.RelativePath, patch.Operation, diff, 0, lines.Length, null),
                        new PreparedFile(patch.RelativePath, fullPath, PatchOperation.Delete, originalBytes, null));
            }

            case PatchOperation.Create when originalBytes is not null:
                return (Error("El archivo ya existe: usa un bloque SEARCH con el texto a reemplazar."), null);

            case PatchOperation.Create:
            {
                string content = string.Join('\n', patch.Hunks.Select(h => h.Replace));
                if (!content.EndsWith('\n'))
                {
                    content += "\n";
                }

                var diff = new List<DiffLine>();
                string[] lines = content[..^1].Split('\n');
                foreach (string line in lines.Take(MaxPreviewLinesPerFile))
                {
                    diff.Add(new DiffLine(DiffLineKind.Added, line));
                }

                byte[] bytes = Utf8NoBom.GetBytes(content);
                return (new FilePatchPreview(patch.RelativePath, patch.Operation, diff, lines.Length, 0, null),
                        new PreparedFile(patch.RelativePath, fullPath, PatchOperation.Create, null, bytes));
            }

            default:
            {
                if (originalBytes is null)
                {
                    return (Error("El archivo no existe."), null);
                }

                string text = Decode(originalBytes, out bool hasBom, out string newline);
                var diff = new List<DiffLine>();
                int added = 0;
                int removed = 0;

                for (int h = 0; h < patch.Hunks.Count; h++)
                {
                    PatchHunk hunk = patch.Hunks[h];
                    if (hunk.Search.Length == 0)
                    {
                        return (Error($"Bloque {h + 1}: SEARCH vacío en un archivo existente."), null);
                    }

                    string search = hunk.Search.Replace("\r", string.Empty, StringComparison.Ordinal);
                    string replace = hunk.Replace.Replace("\r", string.Empty, StringComparison.Ordinal);
                    if (!TryApplyHunk(text, search, replace, out string updated, out string? error))
                    {
                        return (Error($"Bloque {h + 1}: {error}"), null);
                    }

                    text = updated;
                    if (h > 0)
                    {
                        diff.Add(new DiffLine(DiffLineKind.Separator, string.Empty));
                    }

                    AppendHunkPreview(diff, search, replace, ref added, ref removed);
                }

                string final = newline == "\n" ? text : text.Replace("\n", newline, StringComparison.Ordinal);
                byte[] encoded = Utf8NoBom.GetBytes(final);
                byte[] newBytes = hasBom ? [0xEF, 0xBB, 0xBF, .. encoded] : encoded;

                return (new FilePatchPreview(patch.RelativePath, patch.Operation, diff, added, removed, null),
                        new PreparedFile(patch.RelativePath, fullPath, PatchOperation.Modify, originalBytes, newBytes));
            }
        }

        FilePatchPreview Error(string message) =>
            new(patch.RelativePath, patch.Operation, [], 0, 0, message);
    }

    /// <summary>
    /// Sustituye la única aparición de <paramref name="search"/>. Si no hay coincidencia exacta, prueba línea a línea
    /// ignorando espacios al final (el paquete puede haberlos recortado).
    /// </summary>
    internal static bool TryApplyHunk(string text, string search, string replace, out string result, out string? error)
    {
        int index = text.IndexOf(search, StringComparison.Ordinal);
        if (index >= 0)
        {
            if (text.IndexOf(search, index + 1, StringComparison.Ordinal) >= 0)
            {
                result = text;
                error = "SEARCH aparece más de una vez; añade contexto para que sea único.";
                return false;
            }

            result = string.Concat(text.AsSpan(0, index), replace, text.AsSpan(index + search.Length));
            error = null;
            return true;
        }

        string[] lines = text.Split('\n');
        string[] wanted = search.Split('\n');
        int match = -1;
        for (int start = 0; start + wanted.Length <= lines.Length; start++)
        {
            bool equal = true;
            for (int k = 0; k < wanted.Length; k++)
            {
                if (!lines[start + k].AsSpan().TrimEnd().SequenceEqual(wanted[k].AsSpan().TrimEnd()))
                {
                    equal = false;
                    break;
                }
            }

            if (!equal)
            {
                continue;
            }

            if (match >= 0)
            {
                result = text;
                error = "SEARCH aparece más de una vez; añade contexto para que sea único.";
                return false;
            }

            match = start;
        }

        if (match < 0)
        {
            string firstLine = wanted.FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? string.Empty;
            result = text;
            error = $"no se encontró el texto SEARCH (empieza por: '{Truncate(firstLine, 80)}').";
            return false;
        }

        IEnumerable<string> rebuilt = lines.Take(match)
            .Concat(replace.Split('\n'))
            .Concat(lines.Skip(match + wanted.Length));
        result = string.Join('\n', rebuilt);
        error = null;
        return true;
    }

    private static void AppendHunkPreview(List<DiffLine> diff, string search, string replace, ref int added, ref int removed)
    {
        string[] before = search.Split('\n');
        string[] after = replace.Length == 0 ? [] : replace.Split('\n');

        int prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix
               && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix])
        {
            suffix++;
        }

        for (int i = Math.Max(0, prefix - MaxPreviewContext); i < prefix; i++)
        {
            diff.Add(new DiffLine(DiffLineKind.Context, before[i]));
        }

        for (int i = prefix; i < before.Length - suffix; i++)
        {
            diff.Add(new DiffLine(DiffLineKind.Removed, before[i]));
            removed++;
        }

        for (int i = prefix; i < after.Length - suffix; i++)
        {
            diff.Add(new DiffLine(DiffLineKind.Added, after[i]));
            added++;
        }

        for (int i = before.Length - suffix; i < Math.Min(before.Length, before.Length - suffix + MaxPreviewContext); i++)
        {
            diff.Add(new DiffLine(DiffLineKind.Context, before[i]));
        }
    }

    private static string Decode(byte[] bytes, out bool hasBom, out string newline)
    {
        ReadOnlySpan<byte> span = bytes;
        hasBom = span.StartsWith("\xEF\xBB\xBF"u8);
        string text = Utf8NoBom.GetString(hasBom ? span[3..] : span);
        newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return text.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>Texto UTF-8 válido y sin bytes nulos (los nulos delatan binarios y UTF-16).</summary>
    internal static bool IsPatchableText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Contains((byte)0))
        {
            return false;
        }

        try
        {
            Utf8Strict.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string? FindStaleFile(IReadOnlyList<PreparedFile> prepared)
    {
        foreach (PreparedFile file in prepared)
        {
            bool exists = File.Exists(file.FullPath);
            if (file.OriginalBytes is null)
            {
                if (exists)
                {
                    return file.RelativePath;
                }

                continue;
            }

            if (!exists || !File.ReadAllBytes(file.FullPath).AsSpan().SequenceEqual(file.OriginalBytes))
            {
                return file.RelativePath;
            }
        }

        return null;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private void Log(AuditLevel level, string action, PatchPlan plan, string outcome, string? details) =>
        audit?.Write(level, AuditCategory.Patch, action, string.Join(',', plan.Previews.Select(p => p.RelativePath)), outcome, details);

    private void Log(AuditLevel level, string action, string target, string outcome) =>
        audit?.Write(level, AuditCategory.Security, action, target, outcome);
}

/// <summary>
/// Cambios ya escritos en disco, con sus copias de seguridad. Permite "Deshacer".
/// <see cref="Dispose"/> elimina las copias <c>.bak</c>.
/// </summary>
public sealed class PatchTransaction : IDisposable
{
    private readonly string _root;
    private IReadOnlyList<PreparedFile> _files;
    private readonly List<string> _createdDirectories = [];
    private bool _disposed;
    private readonly List<PreparedFile> _written = [];
    private bool _undone;

    internal PatchTransaction(string root, IReadOnlyList<PreparedFile> files, string backupDirectory)
    {
        _root = root;
        _files = files;
        BackupDirectory = backupDirectory;
    }

    public string BackupDirectory { get; }

    public IEnumerable<string> Files => _files.Select(f => f.RelativePath);

    /// <summary>Restaura el estado previo al parche. Falla sin tocar nada si algún archivo se editó después.</summary>
    public bool Undo(out string? error)
    {
        if (_undone)
        {
            error = "El parche ya se deshizo.";
            return false;
        }

        if (_disposed)
        {
            error = "Las copias de seguridad de este parche ya no están disponibles.";
            return false;
        }

        foreach (PreparedFile file in _files)
        {
            bool exists = File.Exists(file.FullPath);
            bool unchanged = file.NewBytes is null
                ? !exists
                : exists && File.ReadAllBytes(file.FullPath).AsSpan().SequenceEqual(file.NewBytes);
            if (!unchanged)
            {
                error = $"'{file.RelativePath}' se modificó después del parche; no se deshace nada.";
                return false;
            }
        }

        _written.Clear();
        _written.AddRange(_files);
        IReadOnlyList<string> unrestored = Rollback();
        if (unrestored.Count > 0)
        {
            error = $"No se pudieron restaurar: {string.Join(", ", unrestored)}. Las copias originales siguen en '{BackupDirectory}'.";
            return false;
        }

        _undone = true;
        error = null;
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _files = []; // suelta el contenido original y parcheado de cada archivo
        _written.Clear();
        try
        {
            if (Directory.Exists(BackupDirectory))
            {
                Directory.Delete(BackupDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Las copias quedan en el directorio temporal (se purgan en un arranque posterior); no es crítico.
        }
    }

    internal void WriteBackups()
    {
        foreach (PreparedFile file in _files)
        {
            if (file.OriginalBytes is null)
            {
                continue;
            }

            string backup = Path.Combine(BackupDirectory, file.RelativePath.Replace('/', Path.DirectorySeparatorChar) + ".bak");
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            File.WriteAllBytes(backup, file.OriginalBytes);
        }
    }

    internal void WriteAll()
    {
        foreach (PreparedFile file in _files)
        {
            if (file.NewBytes is null)
            {
                File.Delete(file.FullPath);
            }
            else
            {
                EnsureDirectory(Path.GetDirectoryName(file.FullPath)!);
                WriteAtomic(file.FullPath, file.NewBytes);
            }

            _written.Add(file);
        }
    }

    /// <summary>
    /// Devuelve cada archivo escrito a su contenido original (o lo borra si era nuevo). Es "mejor esfuerzo": un
    /// archivo que no se pueda restaurar no impide restaurar los demás. Devuelve las rutas que quedaron sin restaurar.
    /// </summary>
    internal IReadOnlyList<string> Rollback()
    {
        List<string>? failed = null;
        for (int i = _written.Count - 1; i >= 0; i--)
        {
            PreparedFile file = _written[i];
            if (!TryRestore(file))
            {
                (failed ??= []).Add(file.RelativePath);
            }
        }

        _written.Clear();

        for (int i = _createdDirectories.Count - 1; i >= 0; i--)
        {
            string directory = _createdDirectories[i];
            try
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Una carpeta vacía de más no afecta al proyecto.
            }
        }

        _createdDirectories.Clear();
        return failed ?? (IReadOnlyList<string>)[];
    }

    /// <summary>Restaura un archivo con reintentos breves (bloqueos transitorios del antivirus o del compilador).</summary>
    private bool TryRestore(PreparedFile file)
    {
        const int attempts = 4;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (file.OriginalBytes is null)
                {
                    if (File.Exists(file.FullPath))
                    {
                        File.Delete(file.FullPath);
                    }
                }
                else
                {
                    EnsureDirectory(Path.GetDirectoryName(file.FullPath)!);
                    WriteAtomic(file.FullPath, file.OriginalBytes);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == attempts)
                {
                    return false;
                }

                Thread.Sleep(60 * attempt);
            }
        }
    }

    private void EnsureDirectory(string directory)
    {
        var missing = new Stack<string>();
        string? current = directory;
        while (current is not null && current.Length > _root.Length && !Directory.Exists(current))
        {
            missing.Push(current);
            current = Path.GetDirectoryName(current);
        }

        while (missing.Count > 0)
        {
            string next = missing.Pop();
            Directory.CreateDirectory(next);
            _createdDirectories.Add(next);
        }
    }

    private static void WriteAtomic(string path, byte[] content)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".clmtmp";
        try
        {
            File.WriteAllBytes(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
