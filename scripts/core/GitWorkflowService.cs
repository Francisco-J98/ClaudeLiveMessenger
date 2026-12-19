using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>Un cambio de <c>git status</c>.</summary>
public sealed record GitFileChange(string Path, char IndexStatus, char WorkTreeStatus, string? OriginalPath = null)
{
    public bool IsUntracked => IndexStatus == '?';

    public bool IsDeleted => IndexStatus == 'D' || WorkTreeStatus == 'D';

    public string StatusLabel => IsUntracked ? "??" : $"{IndexStatus}{WorkTreeStatus}".Replace(' ', '·');
}

/// <summary>Clasificación de los cambios antes de un commit (higiene Git para Godot 4).</summary>
public sealed record GitChangeReview(
    IReadOnlyList<GitFileChange> Relevant,
    IReadOnlyList<GitFileChange> CompanionUids,
    IReadOnlyList<GitFileChange> OrphanUids,
    IReadOnlyList<GitFileChange> Other)
{
    /// <summary>Lo que se propone confirmar por defecto: archivos relevantes y los .uid de sus scripts/escenas.</summary>
    public IEnumerable<GitFileChange> Suggested => Relevant.Concat(CompanionUids);
}

/// <summary>
/// Operaciones Git locales mediante <see cref="ProcessTreeManager"/> (siempre <c>ArgumentList</c>, nunca una shell).
/// <para>
/// Higiene para Godot 4.4+: los <c>.uid</c> se versionan junto a su archivo, pero un <c>.uid</c> cuyo archivo ya no existe
/// (huérfano) se excluye; y metadatos generados (<c>.import</c>, <c>.translation</c>…) no se proponen por defecto.
/// </para>
/// </summary>
public sealed class GitWorkflowService(ProcessTreeManager processes, GitSettings settings, AuditLogger? audit = null)
{
    private TimeSpan Timeout => TimeSpan.FromSeconds(Math.Max(10, settings.TimeoutSeconds));

    public async Task<bool> IsRepositoryAsync(string root, CancellationToken cancellationToken = default)
    {
        ProcessResult result = await RunAsync(root, ["rev-parse", "--is-inside-work-tree"], cancellationToken).ConfigureAwait(false);
        return result.Succeeded && result.StandardOutput.Trim() == "true";
    }

    public async Task<string?> GetCurrentBranchAsync(string root, CancellationToken cancellationToken = default)
    {
        ProcessResult result = await RunAsync(root, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken).ConfigureAwait(false);
        string branch = result.StandardOutput.Trim();
        return result.Succeeded && branch.Length > 0 && branch != "HEAD" ? branch : null;
    }

    public async Task<string?> GetRemoteUrlAsync(string root, string remote = "origin", CancellationToken cancellationToken = default)
    {
        ProcessResult result = await RunAsync(root, ["remote", "get-url", remote], cancellationToken).ConfigureAwait(false);
        return result.Succeeded ? result.StandardOutput.Trim() : null;
    }

    public async Task<IReadOnlyList<GitFileChange>> GetStatusAsync(string root, CancellationToken cancellationToken = default)
    {
        ProcessResult result = await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(FirstLine(result.StandardError, "git status falló."));
        }

        return ParsePorcelainZ(result.StandardOutput);
    }

    /// <summary>Crea la rama y cambia a ella (<c>git switch -c</c>).</summary>
    public Task<ProcessResult> CreateBranchAsync(string root, string branch, CancellationToken cancellationToken = default)
    {
        if (!GitHubBridgeClient.IsValidBranchName(branch))
        {
            throw new ArgumentException($"Nombre de rama inválido: '{branch}'.", nameof(branch));
        }

        return RunAsync(root, ["switch", "-c", branch], cancellationToken);
    }

    /// <summary>Prepara exactamente las rutas indicadas (incluidos borrados). Las rutas van tras <c>--</c>.</summary>
    public Task<ProcessResult> StageAsync(string root, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        string normalizedRoot = PathGuard.NormalizeRoot(root);
        var arguments = new List<string>(paths.Count + 3) { "add", "-A", "--" };
        foreach (string path in paths)
        {
            // Un borrado ya no existe en disco, pero su ruta debe seguir dentro del repositorio.
            if (!PathGuard.TryResolveInsideRoot(normalizedRoot, path, out _, out PathRejection reason) && reason != PathRejection.None)
            {
                throw new ArgumentException($"Ruta fuera del repositorio: '{path}' ({reason}).", nameof(paths));
            }

            arguments.Add(path);
        }

        return RunAsync(root, arguments, cancellationToken);
    }

    public Task<ProcessResult> CommitAsync(string root, string message, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return RunAsync(root, ["commit", "-m", message.Trim()], cancellationToken);
    }

    /// <summary>
    /// Parsea <c>git status --porcelain=v1 -z</c>: entradas <c>XY ruta\0</c>; en renombrados/copias sigue <c>origen\0</c>.
    /// </summary>
    public static IReadOnlyList<GitFileChange> ParsePorcelainZ(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var changes = new List<GitFileChange>();
        string[] parts = output.Split('\0');
        for (int i = 0; i < parts.Length; i++)
        {
            string entry = parts[i];
            if (entry.Length < 4)
            {
                continue;
            }

            char x = entry[0];
            char y = entry[1];
            string path = entry[3..];
            string? original = null;
            if ((x is 'R' or 'C') && i + 1 < parts.Length)
            {
                original = parts[++i];
            }

            changes.Add(new GitFileChange(path, x, y, original));
        }

        return changes;
    }

    /// <summary>Clasifica los cambios según extensiones relevantes y detecta <c>.uid</c> huérfanos.</summary>
    public static GitChangeReview Review(IReadOnlyList<GitFileChange> changes, string root, IReadOnlyCollection<string> relevantExtensions, bool excludeOrphanUid = true)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var relevantSet = new HashSet<string>(relevantExtensions, StringComparer.OrdinalIgnoreCase);
        string normalizedRoot = PathGuard.NormalizeRoot(root);
        var deleted = new HashSet<string>(changes.Where(c => c.IsDeleted).Select(c => c.Path), StringComparer.Ordinal);

        var relevant = new List<GitFileChange>();
        var companions = new List<GitFileChange>();
        var orphans = new List<GitFileChange>();
        var other = new List<GitFileChange>();

        foreach (GitFileChange change in changes)
        {
            if (change.Path.EndsWith(".uid", StringComparison.OrdinalIgnoreCase))
            {
                string source = change.Path[..^4];
                bool sourceExists = !deleted.Contains(source)
                    && PathGuard.TryResolveInsideRoot(normalizedRoot, source, out string full, out _)
                    && File.Exists(full);

                // Borrar el .uid de un archivo borrado también es higiene correcta: va con su archivo.
                if (sourceExists || (change.IsDeleted && deleted.Contains(source)))
                {
                    companions.Add(change);
                }
                else if (excludeOrphanUid)
                {
                    orphans.Add(change);
                }
                else
                {
                    other.Add(change);
                }

                continue;
            }

            if (relevantSet.Contains(Path.GetExtension(change.Path)))
            {
                relevant.Add(change);
            }
            else
            {
                other.Add(change);
            }
        }

        return new GitChangeReview(relevant, companions, orphans, other);
    }

    private async Task<ProcessResult> RunAsync(string root, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ProcessResult result = await processes.RunAsync(new ProcessRequest(settings.GitExecutable, arguments, root, Timeout), cancellationToken).ConfigureAwait(false);
        if (arguments.Count > 0 && arguments[0] is "commit" or "switch" or "add")
        {
            audit?.Write(result.Succeeded ? AuditLevel.Info : AuditLevel.Warning, AuditCategory.Git, arguments[0], root, result.Succeeded ? "ok" : "failed", FirstLine(result.StandardError, string.Empty));
        }

        return result;
    }

    internal static string FirstLine(string text, string fallback)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return fallback;
        }

        int newline = trimmed.IndexOf('\n');
        return newline < 0 ? trimmed : trimmed[..newline].Trim();
    }
}
