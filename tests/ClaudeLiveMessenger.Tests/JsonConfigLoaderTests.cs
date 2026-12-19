using System.Text;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class JsonConfigLoaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clm-config-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string RepoFile(string relative)
    {
        // Sube desde bin/ hasta encontrar project.godot (raíz del repositorio).
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, relative);
    }

    [Fact]
    public void ShippedSettingsFileParsesWithSnakeCaseKeys()
    {
        ConfigLoadResult<MessengerSettings> result = JsonConfigLoader.LoadFile(
            RepoFile("config/messenger_settings.json"), MessengerJsonContext.Default.MessengerSettings, () => new MessengerSettings());

        Assert.False(result.UsedFallback, result.Error);
        Assert.True(result.Value.AutoOpenBrowser);
        Assert.Equal(5_000, result.Value.TokenThresholds.GreenBelow);
        Assert.Equal("2022-11-28", result.Value.GitHub.ApiVersion);
        Assert.Contains(".godot", result.Value.Packer.IgnoredDirectories);
        Assert.Equal("https://claude.ai/new", result.Value.ResolveClaudeUrl());
    }

    [Fact]
    public void ShippedSystemPromptsDefineThreeContacts()
    {
        ConfigLoadResult<SystemPromptCatalog> result = JsonConfigLoader.LoadFile(
            RepoFile("config/system_prompts.json"), MessengerJsonContext.Default.SystemPromptCatalog, () => new SystemPromptCatalog());

        Assert.False(result.UsedFallback, result.Error);
        Assert.Equal(3, result.Value.Contacts.Length);
        Assert.All(result.Value.Contacts, c => Assert.False(string.IsNullOrWhiteSpace(c.SystemPrompt)));
        Assert.Contains("<<<<<<< SEARCH", result.Value.DiffProtocol, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidJsonFallsBackAndReportsError()
    {
        ConfigLoadResult<MessengerSettings> result = JsonConfigLoader.Deserialize(
            Encoding.UTF8.GetBytes("{ not json"), MessengerJsonContext.Default.MessengerSettings, () => new MessengerSettings());

        Assert.True(result.UsedFallback);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void MissingFileFallsBack()
    {
        ConfigLoadResult<MessengerSettings> result = JsonConfigLoader.LoadFile(
            Path.Combine(_dir, "missing.json"), MessengerJsonContext.Default.MessengerSettings, () => new MessengerSettings());

        Assert.True(result.UsedFallback);
        Assert.Equal("not-found", result.Error);
    }

    [Fact]
    public void SaveAtomicRoundTripsAndLeavesNoTempFiles()
    {
        string path = Path.Combine(_dir, "nested", "settings.json");
        var settings = new MessengerSettings { AutoOpenBrowser = false, DefaultTheme = "night" };

        JsonConfigLoader.SaveFileAtomic(path, settings, MessengerJsonContext.Default.MessengerSettings);
        ConfigLoadResult<MessengerSettings> loaded = JsonConfigLoader.LoadFile(
            path, MessengerJsonContext.Default.MessengerSettings, () => new MessengerSettings());

        Assert.False(loaded.UsedFallback);
        Assert.False(loaded.Value.AutoOpenBrowser);
        Assert.Equal("night", loaded.Value.DefaultTheme);
        Assert.Contains("\"auto_open_browser\": false", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.clmtmp"));
    }
}
