using System.Security.Cryptography;
using System.Text;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class LocalSecretStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clm-secrets-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void RoundTripsSecretsAcrossInstances()
    {
        new LocalSecretStore(_dir).Set(SecretKeys.GitHubToken, "ghp_example123");

        var reopened = new LocalSecretStore(_dir);
        Assert.True(reopened.TryGet(SecretKeys.GitHubToken, out string value));
        Assert.Equal("ghp_example123", value);
    }

    [Fact]
    public void StoresCiphertextNotPlaintext()
    {
        var store = new LocalSecretStore(_dir);
        store.Set(SecretKeys.GitHubToken, "ghp_super_secret_value");

        byte[] raw = File.ReadAllBytes(store.CredentialsPath);
        Assert.DoesNotContain("ghp_super_secret_value", Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
    }

    [Fact]
    public void TamperedFileFailsAuthentication()
    {
        var store = new LocalSecretStore(_dir);
        store.Set(SecretKeys.GitHubToken, "ghp_x");

        byte[] raw = File.ReadAllBytes(store.CredentialsPath);
        raw[^1] ^= 0xFF;
        File.WriteAllBytes(store.CredentialsPath, raw);

        Assert.ThrowsAny<CryptographicException>(() => store.TryGet(SecretKeys.GitHubToken, out _));
    }

    [Fact]
    public void RemoveAndClearDeleteSecrets()
    {
        var store = new LocalSecretStore(_dir);
        store.Set("a", "1");
        store.Set("b", "2");

        Assert.True(store.Remove("a"));
        Assert.False(store.TryGet("a", out _));
        Assert.True(store.TryGet("b", out _));

        store.Clear();
        Assert.False(store.TryGet("b", out _));
        Assert.False(File.Exists(store.CredentialsPath));
    }

    [Fact]
    public void FilesAreOwnerOnlyOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows usa DPAPI y ACL del perfil de usuario.");

        var store = new LocalSecretStore(_dir);
        store.Set("k", "v");

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode expected = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(expected, File.GetUnixFileMode(store.CredentialsPath));
            Assert.Equal(expected, File.GetUnixFileMode(Path.Combine(_dir, LocalSecretStore.MasterKeyFileName)));
        }
    }
}
