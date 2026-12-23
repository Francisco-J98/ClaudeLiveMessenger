using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>Cómo terminó una petición a la API.</summary>
public enum ApiReplyStatus : byte
{
    /// <summary>Respuesta completa.</summary>
    Completed = 0,

    /// <summary>Se alcanzó <c>max_tokens</c>: la respuesta puede estar cortada.</summary>
    Truncated = 1,

    /// <summary>Un filtro de seguridad o el propio modelo rechazó la petición.</summary>
    Refused = 2,

    /// <summary>Error de red, de autenticación o del servicio. No hay respuesta.</summary>
    Failed = 3,

    /// <summary>No hay clave API guardada.</summary>
    MissingKey = 4,
}

/// <summary>Tipo de error de la API, para mostrar un mensaje traducido.</summary>
public enum ApiErrorKind : byte
{
    None = 0,
    Unauthorized,
    RateLimited,
    Overloaded,
    BadRequest,
    Server,
    Network,

    /// <summary><c>base_url</c> no es HTTPS (solo se admite HTTP hacia la propia máquina, para pruebas).</summary>
    InsecureEndpoint,
    Other,
}

/// <summary>Resultado de <see cref="AnthropicApiBridge.SendAsync"/>.</summary>
public sealed record ApiReply(
    ApiReplyStatus Status,
    string Text,
    string Model,
    ApiCostEstimate Cost,
    bool FellBack = false,
    string? RefusalCategory = null,
    ApiErrorKind ErrorKind = ApiErrorKind.None,
    string? ErrorDetail = null);

/// <summary>
/// Conversación API de un contacto y proyecto. Solo vive en memoria: el historial visible ya se guarda en
/// <see cref="ChatHistoryStore"/>. Es <i>append-only</i>: nunca se editan turnos anteriores, porque los bloques de
/// razonamiento de los modelos actuales solo son válidos en la conversación que los produjo. Si cambian el modelo,
/// las instrucciones o el mapa, o se llega al máximo de turnos, se empieza una conversación nueva.
/// </summary>
public sealed class ApiConversation
{
    private readonly List<BetaMessageParam> _messages = [];

    public string Model { get; private set; } = string.Empty;

    public string Instructions { get; private set; } = string.Empty;

    public string StableContext { get; private set; } = string.Empty;

    /// <summary>Turnos completados (petición + respuesta).</summary>
    public int Turns => _messages.Count / 2;

    internal IReadOnlyList<BetaMessageParam> Messages => _messages;

    /// <summary>
    /// Prepara el siguiente turno. Devuelve <c>true</c> si hubo que empezar de cero (y había turnos previos).
    /// </summary>
    public bool Prepare(string model, string instructions, string stableContext, int maxTurns)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(instructions);
        ArgumentNullException.ThrowIfNull(stableContext);

        bool same = string.Equals(Model, model, StringComparison.Ordinal)
            && string.Equals(Instructions, instructions, StringComparison.Ordinal)
            && string.Equals(StableContext, stableContext, StringComparison.Ordinal)
            && Turns < Math.Max(1, maxTurns);
        if (same)
        {
            return false;
        }

        bool hadTurns = _messages.Count > 0;
        _messages.Clear();
        Model = model;
        Instructions = instructions;
        StableContext = stableContext;
        return hadTurns;
    }

    public void Reset() => _messages.Clear();

    internal void Append(BetaMessageParam user, BetaMessageParam assistant)
    {
        _messages.Add(user);
        _messages.Add(assistant);
    }
}

/// <summary>
/// Modo API opcional: envía el paquete de contexto a la API de Anthropic y devuelve la respuesta al chat, sin
/// copiar y pegar. Usa el SDK oficial (<c>Anthropic</c>) y la caché de prompts:
/// <list type="bullet">
/// <item><c>system[0]</c>: instrucciones del contacto + protocolo de diff.</item>
/// <item><c>system[1]</c>: Mapa de Firmas y lista de archivos, con <c>cache_control</c> (se escribe una vez y las
/// siguientes peticiones lo leen a ~5 % del precio de entrada).</item>
/// <item><c>messages</c>: solo lo que cambia (archivos marcados y petición), con caché automática del historial.</item>
/// </list>
/// La clave se lee de <see cref="LocalSecretStore"/> en cada envío y nunca se registra.
/// </summary>
public sealed class AnthropicApiBridge : IDisposable
{
    /// <summary>Cabecera beta del reintento en servidor tras un rechazo (<c>fallbacks: "default"</c>).</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly AnthropicApiSettings _settings;
    private readonly Func<string?> _apiKeyProvider;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <param name="settings">Ajustes del modo API.</param>
    /// <param name="apiKeyProvider">Devuelve la clave guardada o <c>null</c>.</param>
    /// <param name="httpClient">Cliente HTTP reutilizable (los tests inyectan uno falso). Si es <c>null</c> se crea uno.</param>
    public AnthropicApiBridge(AnthropicApiSettings settings, Func<string?> apiKeyProvider, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(apiKeyProvider);
        _settings = settings;
        _apiKeyProvider = apiKeyProvider;
        if (httpClient is null)
        {
            // HttpClient corta por defecto a los 100 s, y una respuesta larga sin streaming tarda más: la petición
            // fallaría como "error de red" aunque Anthropic la complete (y la cobre). El límite real es
            // TimeoutSeconds, aplicado en SendAsync.
            _http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            _ownsHttp = true;
        }
        else
        {
            _http = httpClient;
        }
    }

    /// <summary>Modelo de la API para un contacto: su <c>api_model</c> o el modelo por defecto.</summary>
    public static string ResolveModel(AiContactDefinition contact, AnthropicApiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(settings);
        return string.IsNullOrWhiteSpace(contact.ApiModel) ? settings.DefaultModel : contact.ApiModel.Trim();
    }

    /// <summary>
    /// Divide un paquete de <see cref="ContextPackerZeroAlloc"/> en instrucciones, contexto estable y turno.
    /// </summary>
    public static (string Instructions, string StableContext, string Turn) SplitPackage(ContextPackResult pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        string text = pack.Text ?? throw new ArgumentException("El paquete no está materializado.", nameof(pack));
        int instructionsEnd = Math.Clamp(pack.InstructionsChars, 0, text.Length);
        int stableEnd = Math.Clamp(pack.StableContextChars, instructionsEnd, text.Length);
        return (text[..instructionsEnd].Trim(), text[instructionsEnd..stableEnd].Trim(), text[stableEnd..].Trim());
    }

    /// <summary>Construye la petición (público para poder verificarla en los tests).</summary>
    public MessageCreateParams BuildRequest(ApiConversation conversation, string turnText)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentException.ThrowIfNullOrWhiteSpace(turnText);

        var system = new List<BetaTextBlockParam> { new() { Text = conversation.Instructions } };
        if (conversation.StableContext.Length > 0)
        {
            system.Add(new BetaTextBlockParam { Text = conversation.StableContext, CacheControl = new BetaCacheControlEphemeral() });
        }

        var messages = new List<BetaMessageParam>(conversation.Messages) { new BetaUserMessageParam { Content = turnText } };
        var request = new MessageCreateParams
        {
            Model = conversation.Model,
            MaxTokens = Math.Max(1, _settings.MaxTokens),
            System = system,
            Messages = messages,
            OutputConfig = new BetaOutputConfig { Effort = ParseEffort(_settings.Effort) },

            // Caché automática: el historial de la conversación se lee de caché en el siguiente turno.
            CacheControl = new BetaCacheControlEphemeral(),
        };

        if (_settings.RefusalFallback)
        {
            request = request with { Betas = [FallbackBeta], Fallbacks = new Default() };
        }

        return request;
    }

    /// <summary>Envía un turno. Solo se añade a la conversación si la respuesta no fue rechazada ni falló.</summary>
    public async Task<ApiReply> SendAsync(ApiConversation conversation, string turnText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        string? key = _apiKeyProvider();
        if (string.IsNullOrWhiteSpace(key))
        {
            return new ApiReply(ApiReplyStatus.MissingKey, string.Empty, conversation.Model, ApiCostEstimate.Zero);
        }

        if (!IsAllowedBaseUrl(_settings.BaseUrl))
        {
            // La clave solo viaja cifrada: nunca por HTTP a otra máquina.
            return new ApiReply(ApiReplyStatus.Failed, string.Empty, conversation.Model, ApiCostEstimate.Zero, ErrorKind: ApiErrorKind.InsecureEndpoint, ErrorDetail: _settings.BaseUrl);
        }

        MessageCreateParams request = BuildRequest(conversation, turnText);
        TimeSpan timeout = TimeSpan.FromSeconds(Math.Max(30, _settings.TimeoutSeconds));
        var client = new AnthropicClient
        {
            ApiKey = key.Trim(),
            BaseUrl = _settings.BaseUrl.TrimEnd('/'),
            HttpClient = _http,
            Timeout = timeout,
        };

        // Límite total propio (además del del SDK): pase lo que pase, la espera termina.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout + TimeSpan.FromSeconds(5));

        BetaMessage response;
        try
        {
            response = await client.Beta.Messages.Create(request, deadline.Token).ConfigureAwait(false);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            return Failure(conversation, ApiErrorKind.Unauthorized, ex);
        }
        catch (AnthropicRateLimitException ex)
        {
            return Failure(conversation, ApiErrorKind.RateLimited, ex);
        }
        catch (AnthropicBadRequestException ex)
        {
            return Failure(conversation, ApiErrorKind.BadRequest, ex);
        }
        catch (AnthropicOverloadedException ex)
        {
            return Failure(conversation, ApiErrorKind.Overloaded, ex);
        }
        catch (Anthropic5xxException ex)
        {
            return Failure(conversation, ApiErrorKind.Server, ex);
        }
        catch (Anthropic4xxException ex)
        {
            return Failure(conversation, ApiErrorKind.Other, ex);
        }
        catch (HttpRequestException ex)
        {
            return Failure(conversation, ApiErrorKind.Network, ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure(conversation, ApiErrorKind.Network, ex); // tiempo de espera agotado
        }
        catch (IOException ex)
        {
            return Failure(conversation, ApiErrorKind.Network, ex); // conexión cortada a mitad de respuesta
        }
        catch (AnthropicException ex)
        {
            return Failure(conversation, ApiErrorKind.Other, ex);
        }

        return Interpret(conversation, request, response);
    }

    /// <summary>HTTPS siempre; HTTP solo hacia <c>localhost</c>/loopback (servidores de prueba locales).</summary>
    public static bool IsAllowedBaseUrl(string? baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri) || uri.UserInfo.Length > 0)
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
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
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }
    }

    private ApiReply Interpret(ApiConversation conversation, MessageCreateParams request, BetaMessage response)
    {
        string model = response.Model.ToString().Trim('"');
        var samples = new List<ApiUsageSample>();
        bool fellBack = false;
        BetaUsage usage = response.Usage;
        if (usage.Iterations is { Count: > 0 } iterations)
        {
            foreach (BetaUsageIteration iteration in iterations)
            {
                if (iteration.TryPickBetaMessageIterationUsage(out BetaMessageIterationUsage? m))
                {
                    samples.Add(new ApiUsageSample(m.Model ?? model, m.InputTokens, m.CacheCreationInputTokens, m.CacheReadInputTokens, m.OutputTokens));
                }
                else if (iteration.TryPickBetaFallbackMessageIterationUsage(out BetaFallbackMessageIterationUsage? f))
                {
                    fellBack = true;
                    samples.Add(new ApiUsageSample(f.Model ?? model, f.InputTokens, f.CacheCreationInputTokens, f.CacheReadInputTokens, f.OutputTokens));
                }
            }
        }

        if (samples.Count == 0)
        {
            samples.Add(new ApiUsageSample(model, usage.InputTokens, usage.CacheCreationInputTokens ?? 0, usage.CacheReadInputTokens ?? 0, usage.OutputTokens));
        }

        ApiCostEstimate cost = ApiCostCalculator.Estimate(samples, _settings.Prices);
        string stop = response.StopReason?.ToString().Trim('"') ?? string.Empty;
        if (stop == "refusal")
        {
            string? category = response.StopDetails?.Category?.ToString().Trim('"');
            return new ApiReply(ApiReplyStatus.Refused, string.Empty, model, cost, fellBack, category);
        }

        string text = string.Join(
            "\n",
            response.Content.Select(b => b.TryPickText(out BetaTextBlock? t) ? t.Text : null).Where(t => !string.IsNullOrEmpty(t)));

        // Los bloques vuelven tal cual (incluido el razonamiento) para que la conversación siga siendo válida.
        conversation.Append(
            request.Messages[^1],
            new BetaAssistantMessageParam { Content = response.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList() });

        return new ApiReply(stop == "max_tokens" ? ApiReplyStatus.Truncated : ApiReplyStatus.Completed, text, model, cost, fellBack);
    }

    private static ApiReply Failure(ApiConversation conversation, ApiErrorKind kind, Exception ex) =>
        new(ApiReplyStatus.Failed, string.Empty, conversation.Model, ApiCostEstimate.Zero, ErrorKind: kind, ErrorDetail: Redact(ex.Message));

    /// <summary>Nunca muestra ni registra algo que parezca una clave.</summary>
    private static string Redact(string message)
    {
        int index = message.IndexOf("sk-ant-", StringComparison.Ordinal);
        return index < 0 ? message : message[..index] + "[clave oculta]";
    }

    private static Effort ParseEffort(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "high" => Effort.High,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => Effort.Medium,
    };
}
