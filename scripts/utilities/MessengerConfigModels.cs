using System.Text.Json.Serialization;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>Raíz de <c>config/messenger_settings.json</c>. Las claves JSON usan snake_case.</summary>
public sealed class MessengerSettings
{
    public int SchemaVersion { get; set; } = 1;
    public string ClaudeWebUrl { get; set; } = "https://claude.ai/new";
    public string ClaudeProjectUrl { get; set; } = string.Empty;

    /// <summary>Página de ajustes de claude.ai (allí se consulta el plan y el uso).</summary>
    public string ClaudeSettingsUrl { get; set; } = "https://claude.ai/settings";

    /// <summary>Plan que el usuario declara tener (solo informativo: la app no puede leerlo de la cuenta).</summary>
    public string ClaudePlan { get; set; } = "Pro";
    public bool AutoOpenBrowser { get; set; } = true;
    public string DefaultTheme { get; set; } = "light";
    public string DefaultLocale { get; set; } = "es_ES";
    public TokenThresholdSettings TokenThresholds { get; set; } = new();
    public PackerSettings Packer { get; set; } = new();
    public BuildSettings Build { get; set; } = new();
    public GitSettings Git { get; set; } = new();
    [JsonPropertyName("github")]
    public GitHubSettings GitHub { get; set; } = new();
    public NudgeSettings Nudge { get; set; } = new();
    public AuditSettings Audit { get; set; } = new();

    /// <summary>Modo API opcional (de pago por uso, aparte de la suscripción). Desactivado por defecto.</summary>
    public AnthropicApiSettings AnthropicApi { get; set; } = new();

    /// <summary>URL que debe abrirse al copiar el paquete: el proyecto de Claude si está configurado, si no la web general.</summary>
    public string ResolveClaudeUrl() =>
        string.IsNullOrWhiteSpace(ClaudeProjectUrl) ? ClaudeWebUrl : ClaudeProjectUrl;
}

public sealed class TokenThresholdSettings
{
    public int GreenBelow { get; set; } = 5_000;
    public int AmberBelow { get; set; } = 25_000;
}

public sealed class PackerSettings
{
    public long MaxFileBytes { get; set; } = 256 * 1024;
    public string[] IgnoredDirectories { get; set; } = [".godot", ".git", "bin", "obj"];
    public string[] IgnoredExtensions { get; set; } = [".uid", ".import"];
    public string[] SignatureMapExtensions { get; set; } = [".cs"];
    /// <summary>Quita espacios al final de línea en los archivos marcados (el parcheador tolera esa diferencia).</summary>
    public bool TrimTrailingWhitespace { get; set; } = true;

    /// <summary>Lista las rutas de los archivos que no aportan firmas (escenas, JSON...).</summary>
    public bool ListOtherFiles { get; set; } = true;
}

public sealed class BuildSettings
{
    public string DotnetExecutable { get; set; } = "dotnet";
    public string[] BuildArguments { get; set; } = ["build", "--nologo"];
    public int TimeoutSeconds { get; set; } = 300;
}

public sealed class GitSettings
{
    public string GitExecutable { get; set; } = "git";
    public string DefaultBaseBranch { get; set; } = "main";
    public string[] RelevantExtensions { get; set; } = [".cs", ".tscn", ".json", ".md"];
    public bool ExcludeOrphanUid { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 120;
}

public sealed class GitHubSettings
{
    public string ApiBaseUrl { get; set; } = "https://api.github.com/";
    public string ApiVersion { get; set; } = "2022-11-28";
    public string UserAgent { get; set; } = "ClaudeLiveMessenger/0.1";
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class NudgeSettings
{
    public bool Enabled { get; set; } = true;
    public bool OnBuildFinished { get; set; } = true;
    public bool OnPatchApplied { get; set; } = true;
    public bool PlaySound { get; set; } = true;
}

public sealed class AuditSettings
{
    public bool Enabled { get; set; } = true;
    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>
/// Modo API de Anthropic. Es opcional y está <b>desactivado por defecto</b>: el flujo normal sigue siendo copiar y
/// pegar en Claude Pro Web. La clave API nunca se guarda aquí, sino cifrada en <see cref="LocalSecretStore"/>.
/// </summary>
public sealed class AnthropicApiSettings
{
    /// <summary>Si es <c>false</c>, la app nunca llama a la API.</summary>
    public bool Enabled { get; set; }

    /// <summary>El usuario eligió «OK y no volver a mostrar» en el aviso de créditos de pago.</summary>
    public bool CostWarningDismissed { get; set; }

    /// <summary>Endpoint fijo: no se toma de variables de entorno para que nadie pueda desviar la clave.</summary>
    public string BaseUrl { get; set; } = "https://api.anthropic.com";

    /// <summary>Modelo para los contactos que no indican <c>api_model</c>.</summary>
    public string DefaultModel { get; set; } = "claude-opus-5-5";

    public int MaxTokens { get; set; } = 16_000;

    /// <summary>Esfuerzo (<c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c>, <c>max</c>). Más esfuerzo, más tokens.</summary>
    public string Effort { get; set; } = "medium";

    /// <summary>
    /// Reintento automático en el modelo recomendado por Anthropic cuando un filtro de seguridad rechaza la petición
    /// (<c>fallbacks: "default"</c>). El reintento también se cobra; su coste se suma al contador.
    /// </summary>
    public bool RefusalFallback { get; set; } = true;

    /// <summary>Turnos (petición + respuesta) que se conservan antes de empezar una conversación API nueva.</summary>
    public int MaxConversationTurns { get; set; } = 12;

    public int TimeoutSeconds { get; set; } = 600;

    /// <summary>
    /// Precios en USD por millón de tokens, por modelo. Se usan solo para el contador orientativo; la factura real
    /// está en la consola de Anthropic.
    /// </summary>
    public Dictionary<string, ApiModelPrice> Prices { get; set; } = ApiModelPrice.Defaults();
}

/// <summary>Precio en USD por millón de tokens (entrada, salida, escritura de caché de 5 min y lectura de caché).</summary>
public sealed class ApiModelPrice
{
    public decimal Input { get; set; }
    public decimal Output { get; set; }
    public decimal CacheWrite { get; set; }
    public decimal CacheRead { get; set; }

    /// <summary>Tarifas públicas de la API de Anthropic a 2026-12 (pueden cambiar; edítalas en messenger_settings.json).</summary>
    public static Dictionary<string, ApiModelPrice> Defaults() => new(StringComparer.Ordinal)
    {
        ["claude-opus-5-5"] = new() { Input = 4m, Output = 20m, CacheWrite = 5m, CacheRead = 0.20m },
        ["claude-sonnet-5-5"] = new() { Input = 2m, Output = 10m, CacheWrite = 2.5m, CacheRead = 0.10m },
        ["claude-opus-5"] = new() { Input = 5m, Output = 25m, CacheWrite = 6.25m, CacheRead = 0.50m },
        ["claude-opus-4-8"] = new() { Input = 5m, Output = 25m, CacheWrite = 6.25m, CacheRead = 0.50m },
        ["claude-sonnet-5"] = new() { Input = 2m, Output = 10m, CacheWrite = 2.5m, CacheRead = 0.20m },
    };
}

/// <summary>Raíz de <c>config/system_prompts.json</c>.</summary>
public sealed class SystemPromptCatalog
{
    public int SchemaVersion { get; set; } = 1;
    public string DiffProtocol { get; set; } = string.Empty;

    /// <summary>Mensaje para pedir a Claude el resumen que hereda el siguiente chat.</summary>
    public string HandoffPrompt { get; set; } = string.Empty;

    public AiContactDefinition[] Contacts { get; set; } = [];
}

/// <summary>Un "Contacto IA" de la lista de contactos, con su System Prompt especializado.</summary>
public sealed class AiContactDefinition
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ModelHint { get; set; } = string.Empty;

    /// <summary>Modelo de la API para este contacto (solo en modo API). Vacío = <see cref="AnthropicApiSettings.DefaultModel"/>.</summary>
    public string ApiModel { get; set; } = string.Empty;
    public string StatusMessage { get; set; } = string.Empty;
    public string AvatarColor { get; set; } = "#2B7BD6";
    public string SystemPrompt { get; set; } = string.Empty;
}

/// <summary>
/// Contexto de System.Text.Json generado en compilación (sin reflexión, compatible con trimming).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MessengerSettings))]
[JsonSerializable(typeof(SystemPromptCatalog))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class MessengerJsonContext : JsonSerializerContext;
