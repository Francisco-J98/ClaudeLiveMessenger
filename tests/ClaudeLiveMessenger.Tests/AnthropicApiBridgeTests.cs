using System.Net;
using System.Text;
using System.Text.Json;
using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class AnthropicApiBridgeTests
{
    private const string Key = "sk-ant-test-0000";

    /// <summary>Servidor falso: guarda cada petición y devuelve las respuestas en orden. Nunca sale a la red.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new();

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public FakeApi Reply(string body, HttpStatusCode status = HttpStatusCode.OK)
        {
            _responses.Enqueue((status, body));
            return this;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            (HttpStatusCode status, string json) = _responses.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static string Message(string text, string stop = "end_turn", string model = "claude-opus-5-5", string iterations = "") => $$$"""
        {"id":"msg_1","type":"message","role":"assistant","model":"{{{model}}}",
         "content":[{"type":"thinking","thinking":"","signature":"sig"},{"type":"text","text":{{{JsonSerializer.Serialize(text)}}}}],
         "stop_reason":"{{{stop}}}","stop_sequence":null,
         "usage":{"input_tokens":100,"cache_creation_input_tokens":4000,"cache_read_input_tokens":0,"output_tokens":500{{{iterations}}}}}
        """;

    private static (AnthropicApiBridge Bridge, FakeApi Api) Create(AnthropicApiSettings? settings = null, string? key = Key)
    {
        var api = new FakeApi();
        var bridge = new AnthropicApiBridge(settings ?? new AnthropicApiSettings(), () => key, new HttpClient(api));
        return (bridge, api);
    }

    private static ApiConversation Conversation()
    {
        var conversation = new ApiConversation();
        conversation.Prepare("claude-opus-5-5", "Eres el arquitecto.\nProtocolo diff.", "## Mapa de firmas\n### a.cs\npublic class A", maxTurns: 12);
        return conversation;
    }

    [Fact]
    public void ApiModeIsDisabledByDefault()
    {
        var settings = new MessengerSettings();
        Assert.False(settings.AnthropicApi.Enabled);
        Assert.False(settings.AnthropicApi.CostWarningDismissed);
        Assert.Equal("https://api.anthropic.com", settings.AnthropicApi.BaseUrl);
    }

    [Fact]
    public async Task RequestCachesTheSignatureMapAndSendsOnlyTheTurn()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create();
        using AnthropicApiBridge owned = bridge;
        api.Reply(Message("FILE: a.cs"));

        ApiReply reply = await bridge.SendAsync(Conversation(), "## Petición\nAñade salto doble.", TestContext.Current.CancellationToken);

        Assert.Equal(ApiReplyStatus.Completed, reply.Status);
        (HttpRequestMessage request, string body) = Assert.Single(api.Requests);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.RequestUri!.ToString());
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement root = json.RootElement;
        Assert.Equal("claude-opus-5-5", root.GetProperty("model").GetString());
        Assert.Equal("medium", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("ephemeral", root.GetProperty("cache_control").GetProperty("type").GetString());

        JsonElement system = root.GetProperty("system");
        Assert.Equal(2, system.GetArrayLength());
        Assert.False(system[0].TryGetProperty("cache_control", out _));
        Assert.StartsWith("## Mapa de firmas", system[1].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("ephemeral", system[1].GetProperty("cache_control").GetProperty("type").GetString());

        JsonElement messages = root.GetProperty("messages");
        Assert.Equal(1, messages.GetArrayLength());
        Assert.Equal("## Petición\nAñade salto doble.", messages[0].GetProperty("content").GetString());
        Assert.DoesNotContain("Mapa de firmas", messages[0].GetRawText(), StringComparison.Ordinal);

        Assert.Equal("default", root.GetProperty("fallbacks").GetString());
        Assert.Contains(AnthropicApiBridge.FallbackBeta, request.Headers.GetValues("anthropic-beta"));
    }

    [Fact]
    public async Task ReplyTextCostAndConversationAreReturned()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create();
        using AnthropicApiBridge owned = bridge;
        api.Reply(Message("FILE: a.cs\n<<<<<<< SEARCH")).Reply(Message("segunda"));
        ApiConversation conversation = Conversation();

        ApiReply first = await bridge.SendAsync(conversation, "uno", TestContext.Current.CancellationToken);
        ApiReply second = await bridge.SendAsync(conversation, "dos", TestContext.Current.CancellationToken);

        Assert.Equal("FILE: a.cs\n<<<<<<< SEARCH", first.Text);
        Assert.Equal(100, first.Cost.InputTokens);
        Assert.Equal(4000, first.Cost.CacheWriteTokens);
        Assert.Equal(500, first.Cost.OutputTokens);
        // 100×4 + 4000×5 + 500×20 = 30 400 USD por millón → 0,0304 USD
        Assert.Equal(0.0304m, first.Cost.Usd);
        Assert.Equal(2, conversation.Turns);

        // El segundo turno reenvía el primero tal cual, con su bloque de razonamiento.
        using JsonDocument json = JsonDocument.Parse(api.Requests[1].Body);
        JsonElement messages = json.RootElement.GetProperty("messages");
        Assert.Equal(3, messages.GetArrayLength());
        Assert.Equal("assistant", messages[1].GetProperty("role").GetString());
        Assert.Equal("thinking", messages[1].GetProperty("content")[0].GetProperty("type").GetString());
        Assert.Equal("dos", messages[2].GetProperty("content").GetString());
        Assert.Equal("segunda", second.Text);
    }

    [Fact]
    public async Task RefusalIsReportedAndNotAddedToTheConversation()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create();
        using AnthropicApiBridge owned = bridge;
        api.Reply("""
            {"id":"msg_2","type":"message","role":"assistant","model":"claude-opus-5-5","content":[],
             "stop_reason":"refusal","stop_sequence":null,"stop_details":{"type":"refusal","category":"cyber","explanation":null},
             "usage":{"input_tokens":50,"output_tokens":0}}
            """);
        ApiConversation conversation = Conversation();

        ApiReply reply = await bridge.SendAsync(conversation, "petición", TestContext.Current.CancellationToken);

        Assert.Equal(ApiReplyStatus.Refused, reply.Status);
        Assert.Equal("cyber", reply.RefusalCategory);
        Assert.Equal(0, conversation.Turns);
    }

    [Fact]
    public async Task FallbackIterationsAreBilledAtEachModelsPrice()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create();
        using AnthropicApiBridge owned = bridge;
        const string iterations = """
            ,"iterations":[
              {"type":"message","model":"claude-opus-5-5","input_tokens":1000,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":0},
              {"type":"fallback_message","model":"claude-opus-4-8","input_tokens":1000,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1000}]
            """;
        api.Reply(Message("ok", model: "claude-opus-4-8", iterations: iterations));

        ApiReply reply = await bridge.SendAsync(Conversation(), "petición", TestContext.Current.CancellationToken);

        Assert.True(reply.FellBack);
        Assert.Equal(2000, reply.Cost.InputTokens);
        // 1000×4 (Opus 5.5) + 1000×5 + 1000×25 (Opus 4.8) = 34 000 por millón → 0,034 USD
        Assert.Equal(0.034m, reply.Cost.Usd);
    }

    [Fact]
    public async Task MissingKeyNeverCallsTheApi()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create(key: null);
        using AnthropicApiBridge owned = bridge;

        ApiReply reply = await bridge.SendAsync(Conversation(), "petición", TestContext.Current.CancellationToken);

        Assert.Equal(ApiReplyStatus.MissingKey, reply.Status);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task UnauthorizedIsAFailureWithoutLeakingTheKey()
    {
        var settings = new AnthropicApiSettings { RefusalFallback = false };
        (AnthropicApiBridge bridge, FakeApi api) = Create(settings);
        using AnthropicApiBridge owned = bridge;
        api.Reply("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""", HttpStatusCode.Unauthorized);

        ApiReply reply = await bridge.SendAsync(Conversation(), "petición", TestContext.Current.CancellationToken);

        Assert.Equal(ApiReplyStatus.Failed, reply.Status);
        Assert.Equal(ApiErrorKind.Unauthorized, reply.ErrorKind);
        Assert.DoesNotContain(Key, reply.ErrorDetail ?? string.Empty, StringComparison.Ordinal);
        using JsonDocument json = JsonDocument.Parse(api.Requests[0].Body);
        Assert.False(json.RootElement.TryGetProperty("fallbacks", out _));
    }

    [Fact]
    public void ConversationRestartsWhenContextModelOrTurnLimitChanges()
    {
        var conversation = new ApiConversation();
        Assert.False(conversation.Prepare("claude-opus-5-5", "i", "mapa", 2));
        Assert.False(conversation.Prepare("claude-opus-5-5", "i", "mapa", 2)); // sin turnos: nada que reiniciar
        Assert.Equal("mapa", conversation.StableContext);
        Assert.False(conversation.Prepare("claude-sonnet-5-5", "i", "mapa 2", 2));
        Assert.Equal("claude-sonnet-5-5", conversation.Model);
        Assert.Equal("mapa 2", conversation.StableContext);
    }

    [Theory]
    [InlineData("https://api.anthropic.com", true)]
    [InlineData("http://127.0.0.1:8765", true)]
    [InlineData("http://localhost:8765", true)]
    [InlineData("http://api.anthropic.com", false)]
    [InlineData("https://user:pass@api.anthropic.com", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("", false)]
    public void OnlyHttpsOrLoopbackEndpointsReceiveTheKey(string baseUrl, bool allowed) =>
        Assert.Equal(allowed, AnthropicApiBridge.IsAllowedBaseUrl(baseUrl));

    [Fact]
    public async Task InsecureEndpointNeverReceivesTheKey()
    {
        (AnthropicApiBridge bridge, FakeApi api) = Create(new AnthropicApiSettings { BaseUrl = "http://example.com" });
        using AnthropicApiBridge owned = bridge;

        ApiReply reply = await bridge.SendAsync(Conversation(), "petición", TestContext.Current.CancellationToken);

        Assert.Equal(ApiErrorKind.InsecureEndpoint, reply.ErrorKind);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void ContactModelFallsBackToTheDefault()
    {
        var settings = new AnthropicApiSettings();
        Assert.Equal("claude-opus-5-5", AnthropicApiBridge.ResolveModel(new AiContactDefinition(), settings));
        Assert.Equal("claude-sonnet-5-5", AnthropicApiBridge.ResolveModel(new AiContactDefinition { ApiModel = "claude-sonnet-5-5" }, settings));
    }
}
