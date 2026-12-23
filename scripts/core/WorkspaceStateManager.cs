using System.Text.Json.Serialization;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>Estado del espacio de trabajo que se restaura al abrir la app (<c>user://workspace_state.json</c>).</summary>
public sealed class WorkspaceState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string? LastProjectPath { get; set; }
    public string? LastGitHubRepository { get; set; }
    public string? LastBranch { get; set; }
    public List<string> CheckedFiles { get; set; } = [];
    public List<string> IncludedFolders { get; set; } = [];
    public string ActiveContactId { get; set; } = "opus-architect";
    public string Theme { get; set; } = WorkspaceStateManager.DefaultTheme;
    public string Locale { get; set; } = WorkspaceStateManager.DefaultLocale;
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>Estado del usuario en la cabecera: online, coding, away.</summary>
    public string UserStatus { get; set; } = "online";

    /// <summary>Proyectos activos de claude.ai registrados por el usuario.</summary>
    public List<ClaudeProjectLink> ClaudeProjects { get; set; } = [];

    /// <summary>Compilar con dotnet build tras aplicar un parche (rollback automático si falla).</summary>
    public bool BuildAfterPatch { get; set; } = true;

    /// <summary>Usar el mapa subido al Proyecto de claude.ai en lugar de incluirlo en cada paquete.</summary>
    public bool UseProjectKnowledgeMap { get; set; }

    /// <summary>Huella del <c>project_map.md</c> subido por última vez (para avisar cuando hay que resubirlo).</summary>
    public string? UploadedMapFingerprint { get; set; }

    /// <summary>Resumen heredado de la sesión anterior (se incluye en el siguiente paquete).</summary>
    public string? InheritedSummary { get; set; }
}

/// <summary>
/// Un Proyecto de claude.ai registrado por el usuario (la app no puede leer la cuenta: nombre y URL los aporta él).
/// Si <see cref="LocalProjectPath"/> está informado, "Copiar paquete" abre este Proyecto al trabajar en esa carpeta.
/// </summary>
public sealed class ClaudeProjectLink
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string? LocalProjectPath { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(WorkspaceState))]
public sealed partial class WorkspaceJsonContext : JsonSerializerContext;

/// <summary>
/// Guarda y restaura el espacio de trabajo: último proyecto, archivos marcados, carpetas del mapa, contacto activo,
/// tema, idioma, modo de mapa y resumen heredado. Valida todo lo que lee (Zero-Trust): un JSON manipulado no puede
/// marcar archivos fuera del proyecto ni fijar temas o idiomas inexistentes.
/// </summary>
public sealed class WorkspaceStateManager(string stateFilePath)
{
    public const string FileName = "workspace_state.json";
    public const string DefaultTheme = "light";
    public const string DefaultLocale = "es_ES";
    public const int MaxRecentProjects = 10;

    public static readonly IReadOnlyList<string> SupportedThemes = ["light", "dark", "night", "xp"];
    public static readonly IReadOnlyList<string> SupportedLocales = ["es_ES", "en", "fr"];
    public static readonly IReadOnlyList<string> SupportedUserStatuses = ["online", "coding", "away"];

    private readonly Lock _gate = new();

    public string StateFilePath { get; } = Path.GetFullPath(stateFilePath);

    public WorkspaceState Load()
    {
        lock (_gate)
        {
            ConfigLoadResult<WorkspaceState> result = JsonConfigLoader.LoadFile(
                StateFilePath, WorkspaceJsonContext.Default.WorkspaceState, static () => new WorkspaceState());
            return Sanitize(result.Value);
        }
    }

    public void Save(WorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            JsonConfigLoader.SaveFileAtomic(StateFilePath, Sanitize(state), WorkspaceJsonContext.Default.WorkspaceState);
        }
    }

    /// <summary>Registra un proyecto abierto al principio de la lista de recientes.</summary>
    public static void TouchProject(WorkspaceState state, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(state);
        string full = PathGuard.NormalizeRoot(projectPath);
        if (state.LastProjectPath is not null && !ProjectIndexer.PathComparer.Equals(state.LastProjectPath, full))
        {
            // Otro proyecto: las selecciones, el mapa subido y el resumen eran del anterior.
            state.CheckedFiles.Clear();
            state.IncludedFolders.Clear();
            state.UploadedMapFingerprint = null;
            state.InheritedSummary = null;
        }

        state.LastProjectPath = full;
        state.RecentProjects.RemoveAll(p => ProjectIndexer.PathComparer.Equals(p, full));
        state.RecentProjects.Insert(0, full);
        if (state.RecentProjects.Count > MaxRecentProjects)
        {
            state.RecentProjects.RemoveRange(MaxRecentProjects, state.RecentProjects.Count - MaxRecentProjects);
        }
    }

    /// <summary>
    /// Quita un proyecto de la lista de recientes. Solo modifica el estado guardado: nunca toca la carpeta ni sus
    /// archivos en disco. Si era el último proyecto abierto, deja de reabrirse al iniciar y se descartan sus
    /// selecciones, mapa subido y resumen heredado.
    /// </summary>
    /// <returns><see langword="true"/> si la ruta estaba en la lista.</returns>
    public static bool RemoveRecentProject(WorkspaceState state, string projectPath)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(projectPath) || !Path.IsPathFullyQualified(projectPath))
        {
            return false;
        }

        string full = PathGuard.NormalizeRoot(projectPath);
        bool removed = state.RecentProjects.RemoveAll(p => ProjectIndexer.PathComparer.Equals(PathGuard.NormalizeRoot(p), full)) > 0;
        if (state.LastProjectPath is not null && ProjectIndexer.PathComparer.Equals(PathGuard.NormalizeRoot(state.LastProjectPath), full))
        {
            state.LastProjectPath = null;
            state.CheckedFiles.Clear();
            state.IncludedFolders.Clear();
            state.UploadedMapFingerprint = null;
            state.InheritedSummary = null;
        }

        return removed;
    }

    /// <summary>Deja solo los archivos marcados que siguen indexados en el proyecto.</summary>
    public static void RetainIndexedSelections(WorkspaceState state, ProjectIndex index)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(index);
        state.CheckedFiles.RemoveAll(path => !index.TryGet(path, out _));
    }

    public static WorkspaceState Sanitize(WorkspaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.SchemaVersion = WorkspaceState.CurrentSchemaVersion;
        state.CheckedFiles = CleanRelativeList(state.CheckedFiles);
        state.IncludedFolders = CleanRelativeList(state.IncludedFolders);
        state.RecentProjects = [.. (state.RecentProjects ?? []).Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
                                                        .Distinct(ProjectIndexer.PathComparer)
                                                        .Take(MaxRecentProjects)];

        if (state.LastProjectPath is not null && !Path.IsPathFullyQualified(state.LastProjectPath))
        {
            state.LastProjectPath = null;
        }

        if (!SupportedThemes.Contains(state.Theme))
        {
            state.Theme = DefaultTheme;
        }

        if (!SupportedLocales.Contains(state.Locale))
        {
            state.Locale = DefaultLocale;
        }

        state.ClaudeProjects = [.. (state.ClaudeProjects ?? [])
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name) && IsClaudeUrl(p.Url))
            .Select(p =>
            {
                p.Name = p.Name.Trim();
                p.LocalProjectPath = p.LocalProjectPath is not null && Path.IsPathFullyQualified(p.LocalProjectPath) ? p.LocalProjectPath : null;
                return p;
            })
            .Take(50)];

        if (!SupportedUserStatuses.Contains(state.UserStatus))
        {
            state.UserStatus = "online";
        }

        if (string.IsNullOrWhiteSpace(state.ActiveContactId))
        {
            state.ActiveContactId = "opus-architect";
        }

        return state;
    }

    /// <summary>Solo se aceptan URL HTTPS de claude.ai (nunca rutas locales ni otros dominios).</summary>
    public static bool IsClaudeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("claude.ai", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".claude.ai", StringComparison.OrdinalIgnoreCase));

    /// <summary>Proyecto de claude.ai vinculado a la carpeta local indicada, si lo hay.</summary>
    public static ClaudeProjectLink? LinkedClaudeProject(WorkspaceState state, string? localRoot)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (localRoot is null)
        {
            return null;
        }

        return state.ClaudeProjects.FirstOrDefault(p => p.LocalProjectPath is not null && ProjectIndexer.PathComparer.Equals(p.LocalProjectPath, localRoot));
    }

    /// <summary>Registra o actualiza un Proyecto de claude.ai. Vincularlo a una carpeta desvincula el anterior de esa carpeta.</summary>
    public static bool AddClaudeProject(WorkspaceState state, string name, string url, string? linkToLocalRoot)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(name) || !IsClaudeUrl(url))
        {
            return false;
        }

        if (linkToLocalRoot is not null)
        {
            foreach (ClaudeProjectLink other in state.ClaudeProjects.Where(p => p.LocalProjectPath is not null && ProjectIndexer.PathComparer.Equals(p.LocalProjectPath, linkToLocalRoot)))
            {
                other.LocalProjectPath = null;
            }
        }

        ClaudeProjectLink? existing = state.ClaudeProjects.FirstOrDefault(p => string.Equals(p.Url, url.Trim(), StringComparison.Ordinal));
        if (existing is null)
        {
            existing = new ClaudeProjectLink();
            state.ClaudeProjects.Add(existing);
        }

        existing.Name = name.Trim();
        existing.Url = url.Trim();
        existing.LocalProjectPath = linkToLocalRoot ?? existing.LocalProjectPath;
        return true;
    }

    private static List<string> CleanRelativeList(List<string>? paths)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(ProjectIndexer.PathComparer);
        foreach (string raw in paths ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string path = ProjectIndexer.NormalizeRelative(raw).TrimEnd('/');
            bool unsafePath = path.Length == 0
                || Path.IsPathRooted(path)
                || (path.Length >= 2 && path[1] == ':')
                || path.Split('/').Any(segment => segment == "..");
            if (!unsafePath && seen.Add(path))
            {
                result.Add(path);
            }
        }

        return result;
    }
}
