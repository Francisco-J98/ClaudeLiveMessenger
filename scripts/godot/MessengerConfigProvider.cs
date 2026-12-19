using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.GodotAdapters;

/// <summary>
/// Carga la configuración: primero <c>user://</c> (ajustes del usuario) y, si no existe o es inválida,
/// los valores por defecto empaquetados en <c>res://config/</c>.
/// </summary>
public static class MessengerConfigProvider
{
    public const string SettingsFileName = "messenger_settings.json";
    public const string PromptsFileName = "system_prompts.json";

    public static ConfigLoadResult<MessengerSettings> LoadSettings()
    {
        ConfigLoadResult<MessengerSettings> user = JsonConfigLoader.LoadFile(
            GodotPaths.UserFile(SettingsFileName), MessengerJsonContext.Default.MessengerSettings, static () => new MessengerSettings());
        if (!user.UsedFallback)
        {
            return user;
        }

        return JsonConfigLoader.Deserialize(
            GodotPaths.ReadResourceBytes("res://config/" + SettingsFileName),
            MessengerJsonContext.Default.MessengerSettings,
            static () => new MessengerSettings());
    }

    public static void SaveSettings(MessengerSettings settings) =>
        JsonConfigLoader.SaveFileAtomic(GodotPaths.UserFile(SettingsFileName), settings, MessengerJsonContext.Default.MessengerSettings);

    public static ConfigLoadResult<SystemPromptCatalog> LoadPrompts()
    {
        ConfigLoadResult<SystemPromptCatalog> user = JsonConfigLoader.LoadFile(
            GodotPaths.UserFile(PromptsFileName), MessengerJsonContext.Default.SystemPromptCatalog, static () => new SystemPromptCatalog());
        if (!user.UsedFallback)
        {
            return user;
        }

        return JsonConfigLoader.Deserialize(
            GodotPaths.ReadResourceBytes("res://config/" + PromptsFileName),
            MessengerJsonContext.Default.SystemPromptCatalog,
            static () => new SystemPromptCatalog());
    }
}
