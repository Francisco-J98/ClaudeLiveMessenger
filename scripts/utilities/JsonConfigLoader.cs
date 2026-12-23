using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>Resultado de una carga de configuración: el valor y, si hubo, el motivo del fallback.</summary>
public readonly record struct ConfigLoadResult<T>(T Value, bool UsedFallback, string? Error) where T : class;

/// <summary>
/// Carga y guarda JSON mediante contextos de System.Text.Json generados en compilación.
/// Independiente de Godot: la capa de Godot resuelve <c>res://</c> / <c>user://</c> y entrega bytes o rutas absolutas.
/// </summary>
public static class JsonConfigLoader
{
    /// <summary>Deserializa UTF-8. Si el contenido es inválido devuelve <paramref name="fallback"/> e informa del error.</summary>
    public static ConfigLoadResult<T> Deserialize<T>(ReadOnlySpan<byte> utf8Json, JsonTypeInfo<T> typeInfo, Func<T> fallback)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        ArgumentNullException.ThrowIfNull(fallback);

        if (utf8Json.IsEmpty)
        {
            return new ConfigLoadResult<T>(fallback(), true, "empty");
        }

        try
        {
            T? value = JsonSerializer.Deserialize(utf8Json, typeInfo);
            return value is null
                ? new ConfigLoadResult<T>(fallback(), true, "null")
                : new ConfigLoadResult<T>(value, false, null);
        }
        catch (JsonException ex)
        {
            return new ConfigLoadResult<T>(fallback(), true, ex.Message);
        }
    }

    /// <summary>Lee un archivo del sistema de archivos. Si no existe o es inválido usa <paramref name="fallback"/>.</summary>
    public static ConfigLoadResult<T> LoadFile<T>(string absolutePath, JsonTypeInfo<T> typeInfo, Func<T> fallback)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);

        if (!File.Exists(absolutePath))
        {
            return new ConfigLoadResult<T>(fallback(), true, "not-found");
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(absolutePath);
            return Deserialize(bytes, typeInfo, fallback);
        }
        catch (IOException ex)
        {
            return new ConfigLoadResult<T>(fallback(), true, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return new ConfigLoadResult<T>(fallback(), true, ex.Message);
        }
    }

    /// <summary>
    /// Guarda de forma atómica: escribe en un temporal del mismo directorio y lo mueve sobre el destino,
    /// de modo que un cierre inesperado nunca deja un JSON a medias.
    /// </summary>
    public static void SaveFileAtomic<T>(string absolutePath, T value, JsonTypeInfo<T> typeInfo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);
        ArgumentNullException.ThrowIfNull(typeInfo);

        SaveBytesAtomic(absolutePath, JsonSerializer.SerializeToUtf8Bytes(value, typeInfo));
    }

    /// <summary>
    /// Escribe <paramref name="content"/> de forma atómica (temporal en el mismo directorio + <c>File.Move</c>).
    /// Permite serializar bajo un bloqueo y escribir en disco fuera de él.
    /// </summary>
    public static void SaveBytesAtomic(string absolutePath, ReadOnlySpan<byte> content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePath);

        string fullPath = Path.GetFullPath(absolutePath);
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException("La ruta no tiene directorio.", nameof(absolutePath));
        Directory.CreateDirectory(directory);

        string tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".clmtmp";
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
