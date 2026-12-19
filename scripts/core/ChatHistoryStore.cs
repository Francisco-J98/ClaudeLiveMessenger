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
/// </summary>
public sealed class ChatHistoryStore
{
    public const int MaxEntries = 500;
    public const int MaxEntryChars = 64 * 1024;

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly Dictionary<string, ChatHistory> _cache = new(StringComparer.Ordinal);

    public ChatHistoryStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
    }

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

            Save(history);
        }

        return entry;
    }

    /// <summary>Vacía el historial (Reiniciar Chat). El resumen heredado lo guarda <see cref="WorkspaceStateManager"/>.</summary>
    public void Clear(string contactId)
    {
        lock (_gate)
        {
            ChatHistory history = Load(contactId);
            history.Entries.Clear();
            Save(history);
        }
    }

    private ChatHistory Load(string contactId)
    {
        string id = SafeId(contactId);
        if (_cache.TryGetValue(id, out ChatHistory? cached))
        {
            return cached;
        }

        ChatHistory history = JsonConfigLoader.LoadFile(
            PathFor(id), ChatHistoryJsonContext.Default.ChatHistory, () => new ChatHistory { ContactId = id }).Value;
        history.ContactId = id;
        _cache[id] = history;
        return history;
    }

    private void Save(ChatHistory history) =>
        JsonConfigLoader.SaveFileAtomic(PathFor(history.ContactId), history, ChatHistoryJsonContext.Default.ChatHistory);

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
