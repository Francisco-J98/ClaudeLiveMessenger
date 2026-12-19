using System.Diagnostics;
using System.Text;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>Resultado de un proceso externo.</summary>
public sealed record ProcessResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    TimeSpan Duration,
    bool TimedOut,
    bool Canceled,
    bool OutputTruncated)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut && !Canceled;
}

/// <summary>Petición de ejecución. Los argumentos se pasan uno a uno mediante <see cref="ProcessStartInfo.ArgumentList"/>.</summary>
public sealed record ProcessRequest(
    string Executable,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Timeout)
{
    /// <summary>Variables de entorno adicionales (p. ej. configuración de git por entorno, nunca por argv).</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>Máximo de caracteres capturados por flujo (stdout / stderr) para acotar memoria.</summary>
    public int MaxCapturedChars { get; init; } = 1 << 20;
}

/// <summary>
/// Ejecución segura y cancelable de herramientas externas (<c>git</c>, <c>dotnet</c>):
/// <list type="bullet">
/// <item><c>UseShellExecute = false</c> siempre; jamás se concatena una línea de comandos.</item>
/// <item>Lista blanca de ejecutables: solo nombres simples (resueltos por PATH) o rutas absolutas cuyo nombre esté permitido.</item>
/// <item>Cancelación y timeout matan el árbol completo de procesos.</item>
/// </list>
/// </summary>
public sealed class ProcessTreeManager : IDisposable
{
    /// <summary>Ejecutables permitidos por defecto.</summary>
    public static readonly IReadOnlyList<string> DefaultAllowedExecutables = ["git", "dotnet"];

    private readonly Lock _gate = new();
    private readonly HashSet<Process> _running = [];
    private readonly HashSet<string> _allowed;
    private bool _disposed;

    public ProcessTreeManager()
        : this(DefaultAllowedExecutables)
    {
    }

    public ProcessTreeManager(IEnumerable<string> allowedExecutables)
    {
        ArgumentNullException.ThrowIfNull(allowedExecutables);
        _allowed = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (string name in allowedExecutables)
        {
            _allowed.Add(name);
        }
    }

    /// <summary>Número de procesos vivos lanzados por esta instancia.</summary>
    public int RunningCount
    {
        get
        {
            lock (_gate)
            {
                return _running.Count;
            }
        }
    }

    /// <summary>
    /// Comprueba si una herramienta está instalada ejecutando <c>&lt;exe&gt; --version</c>.
    /// Devuelve la primera línea de la versión o <c>null</c> si no está disponible.
    /// </summary>
    public async Task<string?> TryGetToolVersionAsync(string executable, CancellationToken cancellationToken = default)
    {
        try
        {
            ProcessResult result = await RunAsync(
                new ProcessRequest(executable, ["--version"], System.Environment.CurrentDirectory, TimeSpan.FromSeconds(15)),
                cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                return null;
            }

            ReadOnlySpan<char> output = result.StandardOutput.AsSpan().Trim();
            int newline = output.IndexOfAny('\r', '\n');
            return (newline >= 0 ? output[..newline] : output).ToString();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Ejecuta un proceso y captura su salida.</summary>
    /// <exception cref="UnauthorizedAccessException">El ejecutable no está en la lista blanca.</exception>
    /// <exception cref="DirectoryNotFoundException">El directorio de trabajo no existe.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">El ejecutable no se encuentra en el sistema.</exception>
    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateExecutable(request.Executable);

        if (!Directory.Exists(request.WorkingDirectory))
        {
            throw new DirectoryNotFoundException(request.WorkingDirectory);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = request.Executable,
            WorkingDirectory = request.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (string argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // Nunca esperar entrada interactiva (credenciales, editores) ni enviar telemetría.
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_EDITOR"] = "true";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        if (request.Environment is not null)
        {
            foreach ((string key, string value) in request.Environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        long started = Stopwatch.GetTimestamp();

        process.Start();
        process.StandardInput.Close();
        Track(process, add: true);

        using var timeoutCts = new CancellationTokenSource(request.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        Task<(string Text, bool Truncated)> stdoutTask = ReadBoundedAsync(process.StandardOutput, request.MaxCapturedChars);
        Task<(string Text, bool Truncated)> stderrTask = ReadBoundedAsync(process.StandardError, request.MaxCapturedChars);

        bool timedOut = false;
        bool canceled = false;
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
            canceled = !timedOut;
            KillTree(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Track(process, add: false);
        }

        (string stdout, bool outTruncated) = await stdoutTask.ConfigureAwait(false);
        (string stderr, bool errTruncated) = await stderrTask.ConfigureAwait(false);

        return new ProcessResult(
            process.ExitCode,
            stdout,
            stderr,
            Stopwatch.GetElapsedTime(started),
            timedOut,
            canceled,
            outTruncated || errTruncated);
    }

    /// <summary>Mata todos los árboles de procesos en curso (p. ej. al cerrar la aplicación).</summary>
    public void KillAll()
    {
        Process[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _running];
        }

        foreach (Process process in snapshot)
        {
            KillTree(process);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        KillAll();
    }

    private void ValidateExecutable(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);

        string name = Path.GetFileNameWithoutExtension(executable);
        bool isSimpleName = executable.IndexOfAny(['/', '\\']) < 0;
        bool isAbsolute = Path.IsPathFullyQualified(executable);

        if ((!isSimpleName && !isAbsolute) || !_allowed.Contains(name))
        {
            throw new UnauthorizedAccessException($"Ejecutable no permitido: '{executable}'.");
        }

        if (OperatingSystem.IsWindows() && isSimpleName)
        {
            string extension = Path.GetExtension(executable);
            if (extension.Length > 0 && !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException($"Solo se permiten ejecutables .exe: '{executable}'.");
            }
        }
    }

    private void Track(Process process, bool add)
    {
        lock (_gate)
        {
            if (add)
            {
                _running.Add(process);
            }
            else
            {
                _running.Remove(process);
            }
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // El proceso terminó entre la comprobación y el Kill.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Sin permisos sobre algún hijo: no hay más que hacer.
        }
    }

    private static async Task<(string Text, bool Truncated)> ReadBoundedAsync(StreamReader reader, int maxChars)
    {
        var builder = new StringBuilder();
        char[] buffer = System.Buffers.ArrayPool<char>.Shared.Rent(4096);
        bool truncated = false;
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0)
            {
                int room = maxChars - builder.Length;
                if (room > 0)
                {
                    builder.Append(buffer, 0, Math.Min(room, read));
                }

                if (read > room)
                {
                    // Se sigue drenando el flujo para que el proceso no se bloquee con la tubería llena.
                    truncated = true;
                }
            }
        }
        finally
        {
            System.Buffers.ArrayPool<char>.Shared.Return(buffer);
        }

        return (builder.ToString(), truncated);
    }
}
