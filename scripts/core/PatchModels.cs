namespace ClaudeLiveMessenger.Core;

public enum PatchOperation : byte
{
    Modify,
    Create,
    Delete,
}

/// <summary>Un cambio SEARCH → REPLACE. Ambos textos usan '\n' como salto de línea.</summary>
public sealed record PatchHunk(string Search, string Replace);

/// <summary>Cambios propuestos para un archivo.</summary>
public sealed class FilePatch(string relativePath, PatchOperation operation)
{
    public string RelativePath { get; } = relativePath;
    public PatchOperation Operation { get; set; } = operation;
    public List<PatchHunk> Hunks { get; } = [];

    /// <summary>
    /// Error detectado al leer la respuesta (p. ej. un bloque cortado). Si no es <c>null</c>, el archivo no se
    /// puede parchear y, por la regla "Todo o Nada", tampoco el resto del plan.
    /// </summary>
    public string? ParseError { get; set; }
}

/// <summary>Resultado de leer la respuesta de Claude.</summary>
public sealed record PatchParseResult(IReadOnlyList<FilePatch> Files, IReadOnlyList<string> Warnings)
{
    public bool IsEmpty => Files.Count == 0;
}

public enum DiffLineKind : byte
{
    Context,
    Removed,
    Added,
    Separator,
}

/// <summary>Línea de la vista previa rojo/verde.</summary>
public readonly record struct DiffLine(DiffLineKind Kind, string Text);

/// <summary>Vista previa de un archivo.</summary>
public sealed record FilePatchPreview(
    string RelativePath,
    PatchOperation Operation,
    IReadOnlyList<DiffLine> Lines,
    int Added,
    int Removed,
    string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>Archivo listo para escribirse (contenido final calculado en memoria).</summary>
internal sealed record PreparedFile(
    string RelativePath,
    string FullPath,
    PatchOperation Operation,
    byte[]? OriginalBytes,
    byte[]? NewBytes);

/// <summary>
/// Plan de parcheo validado. Solo se puede aplicar si <see cref="IsValid"/>: si un único bloque falla,
/// no se escribe nada ("Todo o Nada").
/// </summary>
public sealed class PatchPlan
{
    internal PatchPlan(string root, IReadOnlyList<FilePatchPreview> previews, IReadOnlyList<PreparedFile> prepared)
    {
        Root = root;
        Previews = previews;
        Prepared = prepared;
    }

    public string Root { get; }

    public IReadOnlyList<FilePatchPreview> Previews { get; }

    internal IReadOnlyList<PreparedFile> Prepared { get; private set; }

    /// <summary><c>true</c> tras <see cref="Release"/>: el plan solo conserva la vista previa.</summary>
    public bool IsReleased { get; private set; }

    public bool IsValid => !IsReleased && Previews.Count > 0 && Previews.All(p => p.IsValid);

    /// <summary>
    /// Suelta el contenido de los archivos (original y parcheado) cuando el plan ya no se va a aplicar
    /// (descartado, deshecho o fuera del hilo). La vista previa se conserva para seguir mostrándola.
    /// </summary>
    public void Release()
    {
        IsReleased = true;
        Prepared = [];
    }

    public int TotalAdded => Previews.Sum(p => p.Added);

    public int TotalRemoved => Previews.Sum(p => p.Removed);
}

public enum PatchFailureStage : byte
{
    None,
    Validation,
    StaleFile,
    Write,
    Build,
}

/// <summary>Resultado de la verificación (normalmente <c>dotnet build</c>).</summary>
public sealed record BuildVerification(bool Success, string Summary, TimeSpan Duration);

/// <summary>Resultado de aplicar un plan.</summary>
public sealed record PatchApplyResult(
    bool Success,
    PatchFailureStage FailureStage,
    string Message,
    BuildVerification? Build,
    PatchTransaction? Transaction)
{
    /// <summary>
    /// <c>true</c> si el fallo dejó el disco como estaba y el mismo plan puede volver a intentarse
    /// (compilación fallida con rollback completo u otro parche en curso).
    /// </summary>
    public bool CanRetry { get; init; }
}
