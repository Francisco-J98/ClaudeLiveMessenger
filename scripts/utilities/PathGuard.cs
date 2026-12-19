namespace ClaudeLiveMessenger.Utilities;

/// <summary>Motivo por el que una ruta fue rechazada.</summary>
public enum PathRejection : byte
{
    None = 0,
    Empty,
    InvalidCharacters,
    Rooted,
    OutsideRoot,
    SymlinkEscape,
}

/// <summary>
/// Protección contra Path Traversal (Zero-Trust): toda ruta relativa que llegue de Claude, del portapapeles
/// o de la configuración se resuelve con <see cref="Path.GetFullPath(string)"/> y se exige que quede dentro
/// de la raíz del proyecto activo, incluyendo enlaces simbólicos que apunten fuera.
/// </summary>
public static class PathGuard
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>Normaliza la raíz del proyecto (ruta absoluta, sin separador final).</summary>
    public static string NormalizeRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string full = Path.GetFullPath(root);
        return Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>
    /// Resuelve <paramref name="relativePath"/> contra <paramref name="normalizedRoot"/>.
    /// Devuelve <c>false</c> y el motivo si la ruta escapa de la raíz.
    /// </summary>
    public static bool TryResolveInsideRoot(
        string normalizedRoot,
        string? relativePath,
        out string fullPath,
        out PathRejection rejection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedRoot);
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            rejection = PathRejection.Empty;
            return false;
        }

        ReadOnlySpan<char> span = relativePath.AsSpan().Trim();
        if (span.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || span.Contains('\0'))
        {
            rejection = PathRejection.InvalidCharacters;
            return false;
        }

        // Una ruta absoluta (o con unidad, p. ej. "C:foo") nunca se acepta como "relativa".
        if (Path.IsPathRooted(span) || (span.Length >= 2 && span[1] == ':'))
        {
            rejection = PathRejection.Rooted;
            return false;
        }

        string candidate = Path.GetFullPath(Path.Join(normalizedRoot.AsSpan(), span));
        if (!IsInsideRoot(normalizedRoot, candidate))
        {
            rejection = PathRejection.OutsideRoot;
            return false;
        }

        if (EscapesThroughSymlink(normalizedRoot, candidate))
        {
            rejection = PathRejection.SymlinkEscape;
            return false;
        }

        fullPath = candidate;
        rejection = PathRejection.None;
        return true;
    }

    /// <summary>Indica si una ruta absoluta ya normalizada está dentro de la raíz (o es la raíz).</summary>
    public static bool IsInsideRoot(string normalizedRoot, string fullPath)
    {
        ReadOnlySpan<char> root = Path.TrimEndingDirectorySeparator(normalizedRoot.AsSpan());
        ReadOnlySpan<char> path = Path.TrimEndingDirectorySeparator(fullPath.AsSpan());

        if (!path.StartsWith(root, PathComparison))
        {
            return false;
        }

        if (path.Length == root.Length)
        {
            return true;
        }

        char next = path[root.Length];
        return next == Path.DirectorySeparatorChar || next == Path.AltDirectorySeparatorChar;
    }

    /// <summary>
    /// Recorre la ruta desde el objetivo hasta la raíz: si algún segmento existente es un enlace simbólico
    /// cuyo destino final queda fuera de la raíz, se rechaza.
    /// </summary>
    private static bool EscapesThroughSymlink(string normalizedRoot, string candidate)
    {
        string? current = candidate;
        while (current is not null && current.Length > normalizedRoot.Length)
        {
            FileSystemInfo? info = Directory.Exists(current)
                ? new DirectoryInfo(current)
                : File.Exists(current) ? new FileInfo(current) : null;

            if (info?.LinkTarget is not null)
            {
                FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
                if (target is null || !IsInsideRoot(normalizedRoot, Path.GetFullPath(target.FullName)))
                {
                    return true;
                }
            }

            current = Path.GetDirectoryName(current);
        }

        return false;
    }
}
