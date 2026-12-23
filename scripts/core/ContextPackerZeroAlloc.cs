using System.Buffers;
using System.Text;
using ClaudeLiveMessenger.Utilities;
using Microsoft.Win32.SafeHandles;

namespace ClaudeLiveMessenger.Core;

/// <summary>Cómo viaja el Mapa de Firmas en el paquete.</summary>
public enum SignatureMapMode : byte
{
    /// <summary>El mapa va dentro del paquete (chat suelto).</summary>
    Inline = 0,

    /// <summary>
    /// El mapa ya está subido como conocimiento de un Proyecto de claude.ai: el paquete solo lo referencia.
    /// Es el modo de mayor ahorro para sesiones largas.
    /// </summary>
    ProjectKnowledgeReference = 1,
}

/// <summary>Qué se empaqueta y para quién.</summary>
public sealed record ContextPackRequest(
    string ProjectName,
    string ContactSystemPrompt,
    string DiffProtocol,
    string UserRequest,
    IReadOnlyCollection<string> CheckedFiles)
{
    /// <summary>Carpetas (relativas) a las que se limita el mapa y la lista de archivos. Vacío = todo el proyecto.</summary>
    public IReadOnlyCollection<string> IncludedFolders { get; init; } = [];

    public SignatureMapMode MapMode { get; init; } = SignatureMapMode.Inline;

    /// <summary>Resumen de la sesión anterior (flujo "Reiniciar Chat (Heredar Resumen)").</summary>
    public string? InheritedSummary { get; init; }

    /// <summary>
    /// Lista en "Otros archivos" también los marcados, para que esa sección no cambie al marcar o desmarcar archivos
    /// (modo API: así el contexto estable sigue en la caché de prompts).
    /// </summary>
    public bool StableFileList { get; init; }
}

/// <summary>Mapa de firmas exportado para subirlo como conocimiento de un Proyecto de claude.ai.</summary>
public sealed record SignatureMapExport(string Text, string Fingerprint, int SignatureFiles, int Chars);

public enum PackSkipReason : byte
{
    NotIndexed,
    OutsideRoot,
    Binary,
    ReadError,
}

public readonly record struct PackSkippedFile(string RelativePath, PackSkipReason Reason);

/// <summary>Resultado del empaquetado. <see cref="Text"/> es <c>null</c> cuando solo se mide.</summary>
public sealed record ContextPackResult(
    string? Text,
    int PackedChars,
    long EstimatedTokens,
    long ProjectBytes,
    double SavingsPercent,
    TokenTrafficLight Light,
    int SignatureFiles,
    int CheckedFilesIncluded,
    IReadOnlyList<PackSkippedFile> Skipped)
{
    /// <summary>Longitud del bloque de instrucciones (contacto + protocolo de diff) al principio de <see cref="Text"/>.</summary>
    public int InstructionsChars { get; init; }

    /// <summary>
    /// Fin del contexto estable (instrucciones + mapa de firmas + otros archivos). El resto (resumen heredado, archivos
    /// marcados y petición) cambia en cada mensaje. El modo API usa este corte para la caché de prompts.
    /// </summary>
    public int StableContextChars { get; init; }
}

/// <summary>
/// Motor de compresión quirúrgica de contexto. Genera el paquete que se pega en Claude Pro Web:
/// <list type="number">
/// <item>Instrucciones del contacto IA + protocolo de diff.</item>
/// <item>Mapa de Firmas de todos los <c>.cs</c> (sin cuerpos ni comentarios ni miembros privados).</item>
/// <item>Lista de rutas del resto de archivos (opcional).</item>
/// <item>Contenido completo solo de los archivos marcados <c>[x]</c>.</item>
/// <item>La petición del usuario.</item>
/// </list>
/// Los búferes (<see cref="PooledCharBuffer"/> y bytes de <see cref="ArrayPool{T}"/>) se reutilizan entre llamadas;
/// la única asignación grande es el <see cref="string"/> final que exige el portapapeles.
/// Los archivos marcados se envían <b>sin</b> quitar comentarios: así los bloques SEARCH que devuelva Claude
/// coinciden con el disco.
/// </summary>
public sealed class ContextPackerZeroAlloc : IDisposable
{
    private static readonly SearchValues<char> Backtick = SearchValues.Create("`");

    private readonly Lock _gate = new();
    private readonly PackerSettings _settings;
    private readonly PooledCharBuffer _output = new(64 * 1024);
    private readonly PooledCharBuffer _file = new(64 * 1024);
    private readonly PooledCharBuffer _scratch = new(1024);
    private readonly PooledCharBuffer _signature = new(4 * 1024);

    // Caché de firmas por archivo. El estimador en tiempo real y la huella del mapa recorren todos los .cs en cada
    // clic o pulsación; sin caché eso es leer, decodificar y analizar el proyecto entero cada vez. Una entrada vale
    // mientras el archivo conserve tamaño y fecha de modificación (se comprueban en disco en cada pasada).
    private readonly Dictionary<string, CachedSignature> _signatureCache = new(ProjectIndexer.PathComparer);
    private string? _signatureCacheRoot;
    private int _signatureGeneration;
    private byte[] _bytes = ArrayPool<byte>.Shared.Rent(64 * 1024);
    private bool _disposed;

    public ContextPackerZeroAlloc(PackerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>Genera el paquete completo para copiarlo al portapapeles.</summary>
    public ContextPackResult Pack(ProjectIndex index, ContextPackRequest request, TokenThresholdSettings thresholds) =>
        Run(index, request, thresholds, materialize: true);

    /// <summary>Calcula tamaño y semáforo sin materializar el texto (para el estimador en tiempo real).</summary>
    public ContextPackResult Measure(ProjectIndex index, ContextPackRequest request, TokenThresholdSettings thresholds) =>
        Run(index, request, thresholds, materialize: false);

    /// <summary>Nombre recomendado del archivo de mapa al subirlo a un Proyecto de claude.ai.</summary>
    public const string ProjectMapFileName = "project_map.md";

    /// <summary>
    /// Genera <see cref="ProjectMapFileName"/>: el mapa completo (o de las carpetas indicadas) con una huella
    /// para detectar cuándo hay que volver a subirlo.
    /// </summary>
    public SignatureMapExport ExportSignatureMap(ProjectIndex index, string projectName, IReadOnlyCollection<string>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _output.Clear();
            int files = AppendSignatureMap(index, NormalizeFolders(folders), skipped: null);
            ulong hash = Fnv1a(_output.WrittenSpan);
            string fingerprint = hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
            int mapChars = _output.Length;

            string body = _output.ToString();
            string text = $"# Mapa de firmas: {projectName}\nHuella: {fingerprint}\n\n{body}";
            return new SignatureMapExport(text, fingerprint, files, mapChars);
        }
    }

    /// <summary>
    /// Huella del mapa actual sin materializarlo. Si difiere de la del mapa subido al Proyecto, hay que volver a exportarlo.
    /// </summary>
    public string ComputeMapFingerprint(ProjectIndex index, IReadOnlyCollection<string>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _output.Clear();
            AppendSignatureMap(index, NormalizeFolders(folders), skipped: null);
            return Fnv1a(_output.WrittenSpan).ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Texto que se pega en el chat que se va a cerrar para que Claude genere el resumen a heredar.
    /// </summary>
    public static string BuildHandoffRequest(string handoffPrompt) =>
        string.IsNullOrWhiteSpace(handoffPrompt)
            ? "Resume esta sesión para continuarla en un chat nuevo: objetivo, decisiones, archivos tocados, estado y próximos pasos. Máximo 250 palabras, sin código."
            : handoffPrompt.Trim();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _output.Dispose();
            _file.Dispose();
            _scratch.Dispose();
            _signature.Dispose();
            _signatureCache.Clear();
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = [];
        }
    }

    private ContextPackResult Run(ProjectIndex index, ContextPackRequest request, TokenThresholdSettings thresholds, bool materialize)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(thresholds);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var skipped = new List<PackSkippedFile>();
            var checkedSet = new HashSet<string>(ProjectIndexer.PathComparer);
            foreach (string path in request.CheckedFiles)
            {
                checkedSet.Add(ProjectIndexer.NormalizeRelative(path));
            }

            _output.Clear();
            _output.Append("# Contexto: ");
            _output.Append(request.ProjectName);
            _output.Append("\n\n## Instrucciones\n");
            _output.Append(request.ContactSystemPrompt.AsSpan().Trim());
            _output.Append('\n');
            _output.Append(request.DiffProtocol.AsSpan().Trim());
            string[] folders = NormalizeFolders(request.IncludedFolders);
            int instructionsEnd = _output.Length;

            int signatureFiles = 0;
            if (request.MapMode == SignatureMapMode.ProjectKnowledgeReference)
            {
                _output.Append("\n\n## Mapa de firmas\nEstá en el conocimiento del Proyecto (");
                _output.Append(ProjectMapFileName);
                _output.Append("). Úsalo como referencia; pide por su ruta cualquier archivo que necesites ver completo.\n");
            }
            else
            {
                _output.Append("\n\n## Mapa de firmas\n");
                signatureFiles = AppendSignatureMap(index, folders, skipped);
            }

            if (_settings.ListOtherFiles && request.MapMode == SignatureMapMode.Inline)
            {
                _output.Append("\n## Otros archivos\n");
                foreach (ProjectFileEntry entry in index.Entries)
                {
                    if (!entry.IsSignatureCandidate && (request.StableFileList || !checkedSet.Contains(entry.RelativePath)) && InFolders(entry.RelativePath, folders))
                    {
                        _output.Append(entry.RelativePath);
                        _output.Append('\n');
                    }
                }
            }

            // Todo lo anterior (instrucciones + mapa + lista de archivos) apenas cambia entre peticiones: en modo API
            // es el prefijo que se guarda en la caché de prompts. Lo que va después cambia en cada mensaje.
            int stableEnd = _output.Length;

            if (!string.IsNullOrWhiteSpace(request.InheritedSummary))
            {
                _output.Append("\n## Resumen heredado de la sesión anterior\n");
                _output.Append(request.InheritedSummary.AsSpan().Trim());
                _output.Append('\n');
            }

            int included = 0;
            if (checkedSet.Count > 0)
            {
                _output.Append("\n## Archivos completos\n");
                foreach (string path in checkedSet.Order(StringComparer.Ordinal))
                {
                    if (!index.TryGet(path, out ProjectFileEntry entry))
                    {
                        skipped.Add(new PackSkippedFile(path, PackSkipReason.NotIndexed));
                        continue;
                    }

                    if (!TryLoad(index.Root, entry.RelativePath, out PackSkipReason reason))
                    {
                        skipped.Add(new PackSkippedFile(entry.RelativePath, reason));
                        continue;
                    }

                    AppendFullFile(entry.RelativePath);
                    included++;
                }
            }

            _output.Append("\n## Petición\n");
            _output.Append(request.UserRequest.AsSpan().Trim());
            _output.Append('\n');

            int packed = _output.Length;
            long tokens = FormatHelperZeroAlloc.EstimateTokens(packed);
            long projectBytes = index.TotalBytes;
            double savings = projectBytes <= 0 ? 0 : Math.Max(0, (1d - (double)packed / projectBytes) * 100d);

            return new ContextPackResult(
                materialize ? _output.ToString() : null,
                packed,
                tokens,
                projectBytes,
                savings,
                FormatHelperZeroAlloc.Classify(tokens, thresholds.GreenBelow, thresholds.AmberBelow),
                signatureFiles,
                included,
                skipped)
            {
                InstructionsChars = instructionsEnd,
                StableContextChars = stableEnd,
            };
        }
    }

    /// <summary>Firmas cacheadas servidas desde memoria en la última pasada (diagnóstico y tests).</summary>
    internal int LastSignatureCacheHits { get; private set; }

    /// <summary>Añade el mapa de firmas de los .cs indexados (filtrados por carpeta) a <see cref="_output"/>.</summary>
    private int AppendSignatureMap(ProjectIndex index, string[] folders, List<PackSkippedFile>? skipped)
    {
        if (!ProjectIndexer.PathComparer.Equals(_signatureCacheRoot, index.Root))
        {
            _signatureCache.Clear();
            _signatureCacheRoot = index.Root;
        }

        int generation = ++_signatureGeneration;
        int signatureFiles = 0;
        int candidates = 0;
        int hits = 0;
        foreach (ProjectFileEntry entry in index.Entries)
        {
            if (!entry.IsSignatureCandidate || !InFolders(entry.RelativePath, folders))
            {
                continue;
            }

            candidates++;
            if (!TryGetSignature(index.Root, entry.RelativePath, generation, out string signature, out bool cached, out PackSkipReason reason))
            {
                skipped?.Add(new PackSkippedFile(entry.RelativePath, reason));
                continue;
            }

            if (cached)
            {
                hits++;
            }

            if (signature.Length == 0)
            {
                continue; // sin API visible: no aporta nada
            }

            _output.Append("### ");
            _output.Append(entry.RelativePath);
            _output.Append('\n');
            _output.Append(signature);
            signatureFiles++;
        }

        LastSignatureCacheHits = hits;
        PruneSignatureCache(generation, candidates);
        return signatureFiles;
    }

    /// <summary>
    /// Firmas del archivo: de la caché si no cambió en disco (solo cuesta abrirlo y consultar tamaño y fecha) o
    /// extraídas de nuevo.
    /// </summary>
    private bool TryGetSignature(string root, string relativePath, int generation, out string signature, out bool cached, out PackSkipReason reason)
    {
        signature = string.Empty;
        cached = false;

        // Ruta ya validada en una pasada anterior: se reutiliza para no repetir Path.GetFullPath y la comprobación
        // de enlaces simbólicos (varias asignaciones y llamadas al sistema por archivo) en cada clic. Es seguro
        // porque con esa ruta solo se consultan tamaño y fecha: el contenido nunca se lee sin volver a validar.
        bool known = _signatureCache.TryGetValue(relativePath, out CachedSignature entry);
        string fullPath;
        if (known)
        {
            fullPath = entry.FullPath;
        }
        else if (!PathGuard.TryResolveInsideRoot(root, relativePath, out fullPath, out _))
        {
            reason = PackSkipReason.OutsideRoot;
            return false;
        }

        try
        {
            using SafeFileHandle handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long length = RandomAccess.GetLength(handle);
            DateTime lastWrite = File.GetLastWriteTimeUtc(handle);
            if (known && entry.Length == length && entry.LastWriteUtc == lastWrite)
            {
                if (entry.Generation != generation)
                {
                    _signatureCache[relativePath] = entry with { Generation = generation };
                }

                signature = entry.Text;
                cached = true;
                reason = default;
                return true;
            }

            if (known && !PathGuard.TryResolveInsideRoot(root, relativePath, out _, out _))
            {
                // El archivo cambió y ahora apunta fuera del proyecto (p. ej. sustituido por un enlace simbólico).
                _signatureCache.Remove(relativePath);
                reason = PackSkipReason.OutsideRoot;
                return false;
            }

            _file.Clear();
            if (!TryRead(handle, length, out reason))
            {
                _signatureCache.Remove(relativePath);
                return false;
            }

            _signature.Clear();
            CSharpSignatureExtractor.Extract(_file.WrittenSpan, _signature, _scratch);
            signature = _signature.Length == 0 ? string.Empty : _signature.ToString();
            _signatureCache[relativePath] = new CachedSignature(fullPath, length, lastWrite, signature, generation);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _signatureCache.Remove(relativePath);
            reason = PackSkipReason.ReadError;
            return false;
        }
    }

    /// <summary>Quita de la caché los archivos que ya no están en el proyecto (borrados o renombrados).</summary>
    private void PruneSignatureCache(int generation, int candidates)
    {
        // Con filtro por carpetas la pasada no toca todo el proyecto: solo se purga cuando sobran muchas entradas.
        if (_signatureCache.Count <= (candidates * 2) + 64)
        {
            return;
        }

        List<string>? stale = null;
        foreach ((string path, CachedSignature entry) in _signatureCache)
        {
            if (entry.Generation != generation)
            {
                (stale ??= []).Add(path);
            }
        }

        if (stale is not null)
        {
            foreach (string path in stale)
            {
                _signatureCache.Remove(path);
            }
        }
    }

    private readonly record struct CachedSignature(string FullPath, long Length, DateTime LastWriteUtc, string Text, int Generation);

    private static string[] NormalizeFolders(IReadOnlyCollection<string>? folders)
    {
        if (folders is null || folders.Count == 0)
        {
            return [];
        }

        var result = new List<string>(folders.Count);
        foreach (string folder in folders)
        {
            string normalized = ProjectIndexer.NormalizeRelative(folder).Trim('/');
            if (normalized.Length > 0)
            {
                result.Add(normalized + "/");
            }
        }

        return [.. result];
    }

    private static bool InFolders(string relativePath, string[] folders)
    {
        if (folders.Length == 0)
        {
            return true;
        }

        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (string folder in folders)
        {
            if (relativePath.StartsWith(folder, comparison))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>FNV-1a de 64 bits sobre los caracteres (sin asignaciones).</summary>
    private static ulong Fnv1a(ReadOnlySpan<char> text)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private void AppendFullFile(string relativePath)
    {
        ReadOnlySpan<char> content = _file.WrittenSpan;
        int fence = Math.Max(3, LongestBacktickRun(content) + 1);

        _output.Append("FILE: ");
        _output.Append(relativePath);
        _output.Append('\n');
        _output.Append('`', fence);
        _output.Append(LanguageTag(relativePath));
        _output.Append('\n');

        foreach (ReadOnlySpan<char> line in content.EnumerateLines())
        {
            _output.Append(_settings.TrimTrailingWhitespace ? line.TrimEnd() : line);
            _output.Append('\n');
        }

        // EnumerateLines produce una línea vacía final si el archivo acaba en salto de línea.
        if (content.Length > 0 && content[^1] == '\n')
        {
            _output.Truncate(_output.Length - 1);
        }

        _output.Append('`', fence);
        _output.Append("\n\n");
    }

    /// <summary>Carga el archivo en <see cref="_file"/> validando la ruta y descartando binarios.</summary>
    private bool TryLoad(string root, string relativePath, out PackSkipReason reason)
    {
        _file.Clear();
        if (!PathGuard.TryResolveInsideRoot(root, relativePath, out string fullPath, out _))
        {
            reason = PackSkipReason.OutsideRoot;
            return false;
        }

        try
        {
            using SafeFileHandle handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return TryRead(handle, RandomAccess.GetLength(handle), out reason);
        }
        catch (IOException)
        {
            reason = PackSkipReason.ReadError;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            reason = PackSkipReason.ReadError;
            return false;
        }
    }

    /// <summary>Lee y decodifica (UTF-8) el archivo abierto en <see cref="_file"/>, que debe estar vacío.</summary>
    private bool TryRead(SafeFileHandle handle, long length, out PackSkipReason reason)
    {
        if (length > _settings.MaxFileBytes)
        {
            reason = PackSkipReason.ReadError;
            return false;
        }

        int size = (int)length;
        if (_bytes.Length < size)
        {
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = ArrayPool<byte>.Shared.Rent(size);
        }

        int total = 0;
        while (total < size)
        {
            int read = RandomAccess.Read(handle, _bytes.AsSpan(total, size - total), total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        ReadOnlySpan<byte> bytes = _bytes.AsSpan(0, total);
        if (bytes.Contains((byte)0))
        {
            reason = PackSkipReason.Binary;
            return false;
        }

        if (bytes.StartsWith("\xEF\xBB\xBF"u8))
        {
            bytes = bytes[3..];
        }

        int chars = Encoding.UTF8.GetCharCount(bytes);
        int decoded = Encoding.UTF8.GetChars(bytes, _file.GetSpan(chars));
        _file.Advance(decoded);
        reason = default;
        return true;
    }

    private static int LongestBacktickRun(ReadOnlySpan<char> text)
    {
        int longest = 0;
        int index;
        while ((index = text.IndexOfAny(Backtick)) >= 0)
        {
            text = text[index..];
            int run = text.IndexOfAnyExcept('`');
            if (run < 0)
            {
                run = text.Length;
            }

            longest = Math.Max(longest, run);
            text = text[run..];
        }

        return longest;
    }

    private static ReadOnlySpan<char> LanguageTag(string relativePath) => Path.GetExtension(relativePath.AsSpan()) switch
    {
        ".cs" => "csharp",
        ".gd" => "gdscript",
        ".json" => "json",
        ".md" => "markdown",
        ".csv" => "csv",
        ".xml" or ".csproj" or ".props" or ".targets" => "xml",
        ".tscn" or ".tres" or ".godot" or ".cfg" => "ini",
        ".yml" or ".yaml" => "yaml",
        ".sh" => "bash",
        _ => "",
    };
}
