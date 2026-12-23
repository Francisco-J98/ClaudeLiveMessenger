using System.Text.Json.Serialization;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

public enum ChatAuthor : byte
{
    User,
    Contact,
    System,
}

public enum ChatEntryKind : byte
{
    /// <summary>Texto normal (petición del usuario o respuesta pegada).</summary>
    Text,

    /// <summary>Aviso de paquete copiado al portapapeles.</summary>
    Package,

    /// <summary>Resultado de aplicar un parche.</summary>
    Patch,

    /// <summary>Resultado de <c>dotnet build</c>.</summary>
    Build,

    /// <summary>Zumbido.</summary>
    Nudge,
}

/// <summary>Una línea del historial de conversación.</summary>
public sealed class ChatEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public ChatAuthor Author { get; set; }
    public ChatEntryKind Kind { get; set; }
    public string Text { get; set; } = string.Empty;
}

/// <summary>Historial de un contacto IA.</summary>
public sealed class ChatHistory
{
    public int SchemaVersion { get; set; } = 1;
    public string ContactId { get; set; } = string.Empty;
    public List<ChatEntry> Entries { get; set; } = [];
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = false,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ChatHistory))]
public sealed partial class ChatHistoryJsonContext : JsonSerializerContext;

/// <summary>
/// Historial persistente por contacto en <c>user://history/&lt;contacto&gt;.json</c>.
/// Solo guarda lo que se ve en la ventana: el contenido del proyecto nunca se copia aquí.
/// <para>
/// Con <c>writeDelay</c>, las escrituras se agrupan y se hacen en segundo plano: añadir un mensaje no reescribe el
/// JSON completo (hasta 500 entradas) en el hilo de la interfaz. <see cref="Flush"/> y <see cref="Dispose"/> vuelcan
/// lo pendiente. Sin <c>writeDelay</c> cada cambio se escribe al momento.
/// </para>
/// </summary>
public sealed class ChatHistoryStore : IDisposable
{
    public const int MaxEntries = 500;
    public const int MaxEntryChars = 64 * 1024;

    private readonly Lock _gate = new();
    private readonly Lock _ioGate = new();
    private readonly string _directory;
    private readonly Dictionary<string, ChatHistory> _cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dirty = new(StringComparer.Ordinal);
    private readonly TimeSpan? _writeDelay;
    private readonly Timer? _timer;
    private bool _disposed;

    /// <param name="directory">Carpeta de los JSON de historial.</param>
    /// <param name="writeDelay">Retraso para agrupar escrituras en segundo plano; <c>null</c> = escritura inmediata.</param>
    public ChatHistoryStore(string directory, TimeSpan? writeDelay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        if (writeDelay is { } delay && delay > TimeSpan.Zero)
        {
            _writeDelay = delay;
            _timer = new Timer(static state => ((ChatHistoryStore)state!).FlushFromTimer(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Último error de escritura en segundo plano (<c>null</c> si la última escritura fue bien).</summary>
    public string? LastWriteError { get; private set; }

    public IReadOnlyList<ChatEntry> Get(string contactId)
    {
        lock (_gate)
        {
            return [.. Load(contactId).Entries];
        }
    }

    public ChatEntry Append(string contactId, ChatAuthor author, ChatEntryKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var entry = new ChatEntry
        {
            Author = author,
            Kind = kind,
            Text = text.Length > MaxEntryChars ? text[..MaxEntryChars] + "\n…" : text,
        };

        lock (_gate)
        {
            ChatHistory history = Load(contactId);
            history.Entries.Add(entry);
            if (history.Entries.Count > MaxEntries)
            {
                history.Entries.RemoveRange(0, history.Entries.Count - MaxEntries);
            }

            MarkDirty(history);
        }

        FlushIfImmediate();
        return entry;
    }

    /// <summary>Vacía el historial (Reiniciar Chat). El resumen heredado lo guarda <see cref="WorkspaceStateManager"/>.</summary>
    public void Clear(string contactId)
    {
        lock (_gate)
        {
            ChatHistory history = Load(contactId);
            history.Entries.Clear();
            MarkDirty(history);
        }

        FlushIfImmediate();
    }

    /// <summary>Escribe ahora todo lo pendiente. Lanza si el disco falla.</summary>
    public void Flush()
    {
        lock (_ioGate)
        {
            List<(string Id, byte[] Json)> pending = [];
            lock (_gate)
            {
                foreach (string id in _dirty)
                {
                    if (_cache.TryGetValue(id, out ChatHistory? history))
                    {
                        pending.Add((id, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(history, ChatHistoryJsonContext.Default.ChatHistory)));
                    }
                }

                _dirty.Clear();
            }

            for (int i = 0; i < pending.Count; i++)
            {
                try
                {
                    JsonConfigLoader.SaveBytesAtomic(PathFor(pending[i].Id), pending[i].Json);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Lo que no se pudo escribir sigue pendiente para el próximo intento.
                    lock (_gate)
                    {
                        for (int k = i; k < pending.Count; k++)
                        {
                            _dirty.Add(pending[k].Id);
                        }
                    }

                    LastWriteError = ex.Message;
                    throw;
                }
            }

            LastWriteError = null;
        }
    }

    /// <summary>Vuelca lo pendiente y detiene las escrituras en segundo plano.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _timer?.Dispose();
        try
        {
            Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Al cerrar no hay a quién avisar; LastWriteError conserva el motivo.
        }
    }

    private void MarkDirty(ChatHistory history)
    {
        _dirty.Add(history.ContactId);
        if (_timer is not null && _writeDelay is { } delay && !_disposed)
        {
            _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void FlushIfImmediate()
    {
        if (_timer is null)
        {
            Flush();
        }
    }

    private void FlushFromTimer()
    {
        try
        {
            Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Se reintenta con el siguiente cambio o al cerrar.
        }
    }

    private ChatHistory Load(string contactId)
    {
        string id = SafeId(contactId);
        if (_cache.TryGetValue(id, out ChatHistory? cached))
        {
            return cached;
        }

        string path = PathFor(id);
        ConfigLoadResult<ChatHistory> result = JsonConfigLoader.LoadFile(
            path, ChatHistoryJsonContext.Default.ChatHistory, () => new ChatHistory { ContactId = id });
        if (result.UsedFallback && result.Error is not "not-found")
        {
            PreserveUnreadable(path);
        }

        ChatHistory history = result.Value;
        history.ContactId = id;
        history.Entries ??= [];
        _cache[id] = history;
        return history;
    }

    /// <summary>
    /// Un historial ilegible (JSON dañado) se conserva como <c>.corrupt</c> antes de que el siguiente guardado lo
    /// sobrescriba con uno vacío.
    /// </summary>
    private static void PreserveUnreadable(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Copy(path, path + ".corrupt", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Mejor esfuerzo.
        }
    }

    private string PathFor(string safeId) => Path.Combine(_directory, safeId + ".json");

    /// <summary>El id de contacto se usa como nombre de archivo: solo [a-z0-9-_].</summary>
    internal static string SafeId(string contactId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contactId);
        Span<char> buffer = stackalloc char[Math.Min(contactId.Length, 64)];
        for (int i = 0; i < buffer.Length; i++)
        {
            char c = char.ToLowerInvariant(contactId[i]);
            buffer[i] = char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_';
        }

        return new string(buffer);
    }
}
