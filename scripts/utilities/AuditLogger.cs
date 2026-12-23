using System.Buffers;
using System.Text.Json;

namespace ClaudeLiveMessenger.Utilities;

public enum AuditLevel : byte
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>Categorías de operaciones auditadas.</summary>
public static class AuditCategory
{
    public const string Patch = "patch";
    public const string Build = "build";
    public const string Git = "git";
    public const string GitHub = "github";
    public const string Context = "context";
    public const string Security = "security";
    public const string App = "app";
    public const string Api = "api";
}

/// <summary>
/// Registro de auditoría local en formato JSON Lines (<c>audit.jsonl</c>), una operación por línea:
/// <code>{"ts":"2026-12-18T12:00:00.000Z","level":"info","category":"patch","action":"apply","target":"scripts/a.cs","outcome":"ok","details":"+3 -1"}</code>
/// Rota a <c>audit.1.jsonl</c> al superar el tamaño máximo. Los tokens con formato conocido se ocultan antes de escribir.
/// </summary>
public sealed class AuditLogger : IDisposable
{
    public const string FileName = "audit.jsonl";
    public const string RotatedFileName = "audit.1.jsonl";

    private static readonly SearchValues<string> SecretPrefixes = SearchValues.Create(
        ["ghp_", "gho_", "ghu_", "ghs_", "ghr_", "github_pat_", "sk-ant-"],
        StringComparison.Ordinal);

    private static readonly SearchValues<char> SecretTerminators = SearchValues.Create(" \t\r\n\"'`,;)]}>");

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly string _rotatedPath;
    private readonly long _maxBytes;
    private readonly ArrayBufferWriter<byte> _buffer = new(512);
    private readonly Utf8JsonWriter _writer;
    private FileStream? _stream;
    private bool _disposed;

    public AuditLogger(string directory, long maxFileBytes = 5 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, 1024);

        string full = Path.GetFullPath(directory);
        Directory.CreateDirectory(full);
        _path = Path.Combine(full, FileName);
        _rotatedPath = Path.Combine(full, RotatedFileName);
        _maxBytes = maxFileBytes;
        _writer = new Utf8JsonWriter(_buffer, new JsonWriterOptions { Indented = false, SkipValidation = false });
    }

    public string FilePath => _path;

    /// <summary>Entradas que no pudieron escribirse por errores de E/S (diagnóstico).</summary>
    public int FailedWrites { get; private set; }

    public void Info(string category, string action, string target, string outcome, string? details = null) =>
        Write(AuditLevel.Info, category, action, target, outcome, details);

    public void Warning(string category, string action, string target, string outcome, string? details = null) =>
        Write(AuditLevel.Warning, category, action, target, outcome, details);

    public void Error(string category, string action, string target, string outcome, string? details = null) =>
        Write(AuditLevel.Error, category, action, target, outcome, details);

    public void Write(AuditLevel level, string category, string action, string target, string outcome, string? details = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        lock (_gate)
        {
            if (_disposed)
            {
                // Una operación en segundo plano puede terminar después de cerrar la app: se ignora.
                return;
            }

            try
            {
                _buffer.ResetWrittenCount();
                _writer.Reset(_buffer);
                _writer.WriteStartObject();
                _writer.WriteString("ts"u8, DateTimeOffset.UtcNow);
                _writer.WriteString("level"u8, LevelName(level));
                _writer.WriteString("category"u8, category);
                _writer.WriteString("action"u8, action);
                _writer.WriteString("target"u8, Redact(target ?? string.Empty));
                _writer.WriteString("outcome"u8, outcome ?? string.Empty);
                if (details is not null)
                {
                    _writer.WriteString("details"u8, Redact(details));
                }

                _writer.WriteEndObject();
                _writer.Flush();

                FileStream stream = EnsureStream();
                if (stream.Length + _buffer.WrittenCount + 1 > _maxBytes && stream.Length > 0)
                {
                    Rotate();
                    stream = EnsureStream();
                }

                stream.Write(_buffer.WrittenSpan);
                stream.WriteByte((byte)'\n');
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // El registro nunca debe interrumpir la operación auditada (disco lleno, archivo bloqueado…):
                // un fallo aquí, entre escribir un parche y compilarlo, dejaría los archivos sin rollback.
                FailedWrites++;
                _stream?.Dispose();
                _stream = null;
            }
        }
    }

    /// <summary>Oculta secretos con prefijos conocidos (GitHub, Anthropic). Solo asigna si encuentra alguno.</summary>
    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int first = text.AsSpan().IndexOfAny(SecretPrefixes);
        if (first < 0)
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        ReadOnlySpan<char> remaining = text.AsSpan();
        int index = first;
        while (index >= 0)
        {
            builder.Append(remaining[..index]).Append("***");
            remaining = remaining[index..];
            int end = remaining.IndexOfAny(SecretTerminators);
            remaining = end < 0 ? [] : remaining[end..];
            index = remaining.IndexOfAny(SecretPrefixes);
        }

        builder.Append(remaining);
        return builder.ToString();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stream?.Dispose();
            _stream = null;
            _writer.Dispose();
        }
    }

    private static string LevelName(AuditLevel level) => level switch
    {
        AuditLevel.Warning => "warning",
        AuditLevel.Error => "error",
        _ => "info",
    };

    private FileStream EnsureStream() =>
        _stream ??= new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 4096);

    private void Rotate()
    {
        _stream?.Dispose();
        _stream = null;
        File.Move(_path, _rotatedPath, overwrite: true);
    }
}
