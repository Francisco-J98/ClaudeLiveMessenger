using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>Un archivo relevante del proyecto. <see cref="RelativePath"/> usa siempre '/' como separador.</summary>
public sealed record ProjectFileEntry(string RelativePath, long SizeBytes, DateTime LastWriteUtc, bool IsSignatureCandidate);

/// <summary>Instantánea del proyecto indexado.</summary>
public sealed class ProjectIndex
{
    private readonly Dictionary<string, ProjectFileEntry> _byPath;

    public ProjectIndex(string root, IReadOnlyList<ProjectFileEntry> entries, int skippedFiles)
    {
        Root = root;
        Entries = entries;
        SkippedFiles = skippedFiles;
        _byPath = new Dictionary<string, ProjectFileEntry>(entries.Count, ProjectIndexer.PathComparer);
        foreach (ProjectFileEntry entry in entries)
        {
            _byPath[entry.RelativePath] = entry;
        }
    }

    /// <summary>Raíz normalizada (ver <see cref="PathGuard.NormalizeRoot"/>).</summary>
    public string Root { get; }

    /// <summary>Entradas ordenadas por ruta.</summary>
    public IReadOnlyList<ProjectFileEntry> Entries { get; }

    /// <summary>Archivos descartados por extensión, tamaño o por ser enlaces simbólicos.</summary>
    public int SkippedFiles { get; }

    public long TotalBytes => Entries.Sum(e => e.SizeBytes);

    public bool TryGet(string relativePath, out ProjectFileEntry entry)
    {
        if (_byPath.TryGetValue(ProjectIndexer.NormalizeRelative(relativePath), out ProjectFileEntry? found))
        {
            entry = found;
            return true;
        }

        entry = null!;
        return false;
    }
}

/// <summary>
/// Recorre un proyecto (carpeta local o repo clonado) descartando el ruido de Godot, Git y .NET:
/// directorios ignorados (<c>.godot</c>, <c>.git</c>, <c>bin</c>, <c>obj</c>…), extensiones binarias o de metadatos
/// (<c>.uid</c>, <c>.import</c>, imágenes, audio…), archivos demasiado grandes y enlaces simbólicos.
/// </summary>
public sealed class ProjectIndexer(PackerSettings settings)
{
    internal static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly HashSet<string> _ignoredDirectories = new(settings.IgnoredDirectories, PathComparer);
    private readonly HashSet<string> _ignoredExtensions = new(settings.IgnoredExtensions, StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _signatureExtensions = new(settings.SignatureMapExtensions, StringComparer.OrdinalIgnoreCase);
    private readonly long _maxFileBytes = settings.MaxFileBytes;

    /// <summary>Convierte una ruta relativa a la forma canónica con '/' y sin "./" inicial.</summary>
    public static string NormalizeRelative(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        string normalized = relativePath.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized;
    }

    public ProjectIndex Index(string projectRoot, CancellationToken cancellationToken = default)
    {
        string root = PathGuard.NormalizeRoot(projectRoot);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(root);
        }

        var entries = new List<ProjectFileEntry>(256);
        int skipped = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Device,
            ReturnSpecialDirectories = false,
        };

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo directory = pending.Pop();

            foreach (FileSystemInfo info in directory.EnumerateFileSystemInfos("*", options))
            {
                if (info is DirectoryInfo sub)
                {
                    if (!_ignoredDirectories.Contains(sub.Name))
                    {
                        pending.Push(sub);
                    }

                    continue;
                }

                var file = (FileInfo)info;
                if (_ignoredExtensions.Contains(file.Extension) || file.Length > _maxFileBytes)
                {
                    skipped++;
                    continue;
                }

                string relative = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
                entries.Add(new ProjectFileEntry(
                    relative,
                    file.Length,
                    file.LastWriteTimeUtc,
                    _signatureExtensions.Contains(file.Extension)));
            }
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.RelativePath, b.RelativePath));
        return new ProjectIndex(root, entries, skipped);
    }
}
