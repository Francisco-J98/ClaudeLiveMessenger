using System.Security.Cryptography;
using System.Text.Json;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>Nombres de secretos conocidos.</summary>
public static class SecretKeys
{
    public const string GitHubToken = "github_pat";

    /// <summary>Clave de la API de Anthropic (modo API opcional).</summary>
    public const string AnthropicApiKey = "anthropic_api_key";
}

/// <summary>
/// Almacén local cifrado de credenciales (p. ej. el PAT de GitHub) en <c>credentials.secret.json</c>.
/// <para>
/// Formato: AES-256-GCM sobre un JSON de pares clave/valor. La clave maestra (32 bytes aleatorios) se guarda
/// en <c>master.key</c>: en Windows envuelta con DPAPI (ámbito usuario actual); en Linux en claro con permisos
/// <c>0600</c>, como las claves de <c>~/.ssh</c>. Protege frente a commits accidentales y lectura por otros
/// usuarios, no frente a malware que ya se ejecute con tu propio usuario.
/// </para>
/// <para>
/// El directorio lo decide la capa Godot (<c>ProjectSettings.GlobalizePath("user://")</c>), que está fuera
/// de cualquier repositorio del usuario.
/// </para>
/// </summary>
public sealed class LocalSecretStore
{
    public const string CredentialsFileName = "credentials.secret.json";
    public const string MasterKeyFileName = "master.key";

    private const byte FormatVersion = 1;
    private const int KeySize = 32;
    private const int NonceSize = 12; // AesGcm.NonceByteSizes.MaxSize
    private const int TagSize = 16;   // AesGcm.TagByteSizes.MaxSize

    private static readonly byte[] DpapiEntropy = "ClaudeLiveMessenger.v1"u8.ToArray();

    private readonly Lock _gate = new();
    private readonly string _credentialsPath;
    private readonly string _masterKeyPath;

    public LocalSecretStore(string storageDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageDirectory);
        string directory = Path.GetFullPath(storageDirectory);
        Directory.CreateDirectory(directory);
        _credentialsPath = Path.Combine(directory, CredentialsFileName);
        _masterKeyPath = Path.Combine(directory, MasterKeyFileName);
    }

    /// <summary>Ruta del archivo cifrado (para diagnóstico, nunca su contenido).</summary>
    public string CredentialsPath => _credentialsPath;

    /// <summary>
    /// Como <see cref="TryGet"/>, pero un almacén ilegible (dañado o cifrado con otra clave) cuenta como "sin secreto"
    /// en lugar de lanzar. Para la interfaz, donde un archivo corrupto no debe dejar un botón sin respuesta.
    /// </summary>
    public bool TryGetOrDefault(string key, out string value)
    {
        try
        {
            return TryGet(key, out value);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or JsonException)
        {
            value = string.Empty;
            return false;
        }
    }

    public bool TryGet(string key, out string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            Dictionary<string, string> all = LoadAll();
            if (all.TryGetValue(key, out string? found))
            {
                value = found;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    public void Set(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            Dictionary<string, string> all;
            try
            {
                all = LoadAll();
            }
            catch (CryptographicException)
            {
                // Almacén ilegible (archivo dañado, o clave maestra perdida o de otro usuario): sus secretos ya
                // no se pueden recuperar. Sin esto, guardar un token nuevo fallaría para siempre.
                File.Delete(_credentialsPath);
                File.Delete(_masterKeyPath);
                all = new Dictionary<string, string>(StringComparer.Ordinal);
            }

            all[key] = value;
            SaveAll(all);
        }
    }

    public bool Remove(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            Dictionary<string, string> all = LoadAll();
            if (!all.Remove(key))
            {
                return false;
            }

            SaveAll(all);
            return true;
        }
    }

    /// <summary>Borra credenciales y clave maestra (acción "Cerrar sesión de GitHub").</summary>
    public void Clear()
    {
        lock (_gate)
        {
            File.Delete(_credentialsPath);
            File.Delete(_masterKeyPath);
        }
    }

    private Dictionary<string, string> LoadAll()
    {
        if (!File.Exists(_credentialsPath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] blob = File.ReadAllBytes(_credentialsPath);
        // [versión:1][nonce:12][tag:16][cifrado:n]
        if (blob.Length < 1 + NonceSize + TagSize || blob[0] != FormatVersion)
        {
            throw new CryptographicException("Formato de credenciales no reconocido.");
        }

        byte[] key = LoadOrCreateMasterKey();
        ReadOnlySpan<byte> nonce = blob.AsSpan(1, NonceSize);
        ReadOnlySpan<byte> tag = blob.AsSpan(1 + NonceSize, TagSize);
        ReadOnlySpan<byte> cipher = blob.AsSpan(1 + NonceSize + TagSize);
        byte[] plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, AssociatedData());
            return JsonSerializer.Deserialize(plain, MessengerJsonContext.Default.DictionaryStringString)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private void SaveAll(Dictionary<string, string> all)
    {
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(all, MessengerJsonContext.Default.DictionaryStringString);
        byte[] key = LoadOrCreateMasterKey();
        byte[] blob = new byte[1 + NonceSize + TagSize + plain.Length];
        try
        {
            blob[0] = FormatVersion;
            Span<byte> nonce = blob.AsSpan(1, NonceSize);
            Span<byte> tag = blob.AsSpan(1 + NonceSize, TagSize);
            Span<byte> cipher = blob.AsSpan(1 + NonceSize + TagSize);
            RandomNumberGenerator.Fill(nonce);

            using (var aes = new AesGcm(key, TagSize))
            {
                aes.Encrypt(nonce, plain, cipher, tag, AssociatedData());
            }

            WriteRestricted(_credentialsPath, blob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private byte[] LoadOrCreateMasterKey()
    {
        if (File.Exists(_masterKeyPath))
        {
            byte[] stored = File.ReadAllBytes(_masterKeyPath);
            byte[] key = OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(stored, DpapiEntropy, DataProtectionScope.CurrentUser)
                : stored;
            if (key.Length != KeySize)
            {
                throw new CryptographicException("Clave maestra inválida.");
            }

            return key;
        }

        byte[] fresh = RandomNumberGenerator.GetBytes(KeySize);
        byte[] toStore = OperatingSystem.IsWindows()
            ? ProtectedData.Protect(fresh, DpapiEntropy, DataProtectionScope.CurrentUser)
            : fresh;
        WriteRestricted(_masterKeyPath, toStore);
        return fresh;
    }

    /// <summary>Datos asociados: vinculan el cifrado a esta aplicación y versión de formato.</summary>
    private static ReadOnlySpan<byte> AssociatedData() => "CLM-CREDENTIALS-V1"u8;

    /// <summary>Escritura atómica; en Unix el archivo nace con permisos 0600.</summary>
    private static void WriteRestricted(string path, byte[] content)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".clmtmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
