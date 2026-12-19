using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Ejecuta <c>dotnet build</c> sobre el proyecto activo mediante <see cref="ProcessTreeManager"/> y resume los errores.
/// Si en la raíz hay un único <c>.csproj</c> (caso típico de Godot, que además genera un <c>.sln</c>) se compila ese
/// archivo explícitamente para evitar el error MSB1011 de "más de un proyecto".
/// </summary>
public sealed class DotnetBuildRunner(ProcessTreeManager processes, BuildSettings settings)
{
    private const int MaxReportedErrors = 30;

    public async Task<BuildVerification> BuildAsync(string projectRoot, CancellationToken cancellationToken = default)
    {
        string root = PathGuard.NormalizeRoot(projectRoot);
        var arguments = new List<string>(settings.BuildArguments);
        string? target = SelectBuildTarget(root);
        if (target is not null && arguments.Count > 0 && arguments[0] == "build")
        {
            arguments.Insert(1, target);
        }

        ProcessResult result = await processes.RunAsync(
            new ProcessRequest(settings.DotnetExecutable, arguments, root, TimeSpan.FromSeconds(Math.Max(10, settings.TimeoutSeconds))),
            cancellationToken).ConfigureAwait(false);

        if (result.TimedOut)
        {
            return new BuildVerification(false, "dotnet build superó el tiempo máximo.", result.Duration);
        }

        if (result.Canceled)
        {
            return new BuildVerification(false, "Compilación cancelada.", result.Duration);
        }

        return new BuildVerification(result.ExitCode == 0, Summarize(result), result.Duration);
    }

    /// <summary>Elige el archivo a compilar: el único .csproj de la raíz, o el único .sln/.slnx, o ninguno.</summary>
    public static string? SelectBuildTarget(string root)
    {
        string[] projects = Directory.GetFiles(root, "*.csproj", SearchOption.TopDirectoryOnly);
        if (projects.Length == 1)
        {
            return Path.GetFileName(projects[0]);
        }

        string[] solutions = [.. Directory.GetFiles(root, "*.sln", SearchOption.TopDirectoryOnly),
                              .. Directory.GetFiles(root, "*.slnx", SearchOption.TopDirectoryOnly)];
        return solutions.Length == 1 ? Path.GetFileName(solutions[0]) : null;
    }

    /// <summary>Errores únicos del compilador (líneas "error XXnnnn") o, si no hay, el final de la salida.</summary>
    public static string Summarize(ProcessResult result)
    {
        string combined = result.StandardOutput + "\n" + result.StandardError;
        string[] lines = combined.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines)
        {
            if ((line.Contains(": error ", StringComparison.Ordinal) || line.StartsWith("error ", StringComparison.Ordinal))
                && seen.Add(line))
            {
                errors.Add(line);
                if (errors.Count == MaxReportedErrors)
                {
                    break;
                }
            }
        }

        if (errors.Count > 0)
        {
            return string.Join('\n', errors);
        }

        return result.ExitCode == 0
            ? "Compilación correcta."
            : string.Join('\n', lines.TakeLast(MaxReportedErrors));
    }
}
