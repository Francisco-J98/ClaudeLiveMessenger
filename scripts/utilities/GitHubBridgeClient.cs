using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClaudeLiveMessenger.Utilities;

public sealed class GitHubOwner
{
    public string Login { get; set; } = string.Empty;
}

public sealed class GitHubUser
{
    public long Id { get; set; }
    public string Login { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
}

public sealed class GitHubRepository
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;

    [JsonPropertyName("private")]
    public bool IsPrivate { get; set; }

    public string DefaultBranch { get; set; } = "main";
    public string HtmlUrl { get; set; } = string.Empty;
    public string CloneUrl { get; set; } = string.Empty;
    public GitHubOwner Owner { get; set; } = new();
}

public sealed class GitHubCommitRef
{
    public string Sha { get; set; } = string.Empty;
}

public sealed class GitHubBranch
{
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("protected")]
    public bool IsProtected { get; set; }

    public GitHubCommitRef Commit { get; set; } = new();
}

public sealed class GitHubCreatePullRequest
{
    public string Title { get; set; } = string.Empty;
    public string Head { get; set; } = string.Empty;
    public string Base { get; set; } = string.Empty;
    public string? Body { get; set; }
    public bool Draft { get; set; }
}

public sealed class GitHubPullRequest
{
    public long Number { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public bool Draft { get; set; }
}

public sealed class GitHubErrorBody
{
    public string? Message { get; set; }
    public string? DocumentationUrl { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GitHubUser))]
[JsonSerializable(typeof(GitHubRepository))]
[JsonSerializable(typeof(GitHubRepository[]))]
[JsonSerializable(typeof(GitHubBranch[]))]
[JsonSerializable(typeof(GitHubCreatePullRequest))]
[JsonSerializable(typeof(GitHubPullRequest))]
[JsonSerializable(typeof(GitHubErrorBody))]
public sealed partial class GitHubJsonContext : JsonSerializerContext;

/// <summary>Error devuelto por la API REST de GitHub.</summary>
public sealed class GitHubApiException(HttpStatusCode statusCode, string message)
    : Exception($"GitHub API {(int)statusCode}: {message}")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

/// <summary>
/// Puente con GitHub sin gastar tokens de IA:
/// REST (<c>/user</c>, <c>/user/repos</c>, <c>/repos/{owner}/{repo}/branches</c>, <c>POST /repos/{owner}/{repo}/pulls</c>)
/// y <c>git push</c> autenticado sin exponer el PAT en la línea de comandos.
/// </summary>
public sealed partial class GitHubBridgeClient
{
    private const string GitHubHttpsPrefix = "https://github.com/";

    // Un único handler para toda la app: reutiliza conexiones y respeta cambios de DNS.
    private static readonly SocketsHttpHandler SharedHandler = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    };

    private readonly HttpClient _http;
    private readonly GitHubSettings _settings;
    private readonly Func<string?> _tokenProvider;

    /// <param name="settings">Sección <c>github</c> de messenger_settings.json.</param>
    /// <param name="tokenProvider">Devuelve el PAT (desde <see cref="LocalSecretStore"/>), o <c>null</c> si no hay sesión.</param>
    public GitHubBridgeClient(GitHubSettings settings, Func<string?> tokenProvider)
        : this(settings, tokenProvider, SharedHandler)
    {
    }

    /// <summary>Constructor para inyectar un handler (tests).</summary>
    public GitHubBridgeClient(GitHubSettings settings, Func<string?> tokenProvider, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        ArgumentNullException.ThrowIfNull(handler);

        var baseUri = new Uri(settings.ApiBaseUrl.EndsWith('/') ? settings.ApiBaseUrl : settings.ApiBaseUrl + "/");
        if (baseUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("La API de GitHub debe usar HTTPS.", nameof(settings));
        }

        _settings = settings;
        _tokenProvider = tokenProvider;
        _http = new HttpClient(handler, disposeHandler: false)
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(Math.Max(5, settings.TimeoutSeconds)),
        };
    }

    public Task<GitHubUser> GetAuthenticatedUserAsync(CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get, "user", null, GitHubJsonContext.Default.GitHubUser, cancellationToken);

    /// <summary>Una página de repositorios del usuario, ordenados por actualización reciente.</summary>
    public Task<GitHubRepository[]> ListRepositoriesAsync(int page = 1, int perPage = 50, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, 100);
        string path = $"user/repos?sort=updated&per_page={perPage}&page={page}";
        return SendAsync(HttpMethod.Get, path, null, GitHubJsonContext.Default.GitHubRepositoryArray, cancellationToken);
    }

    public Task<GitHubRepository> GetRepositoryAsync(string owner, string repo, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get, RepoPath(owner, repo), null, GitHubJsonContext.Default.GitHubRepository, cancellationToken);

    public Task<GitHubBranch[]> ListBranchesAsync(string owner, string repo, int page = 1, int perPage = 100, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perPage, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(perPage, 100);
        string path = $"{RepoPath(owner, repo)}/branches?per_page={perPage}&page={page}";
        return SendAsync(HttpMethod.Get, path, null, GitHubJsonContext.Default.GitHubBranchArray, cancellationToken);
    }

    /// <summary>Abre un Pull Request de <paramref name="headBranch"/> hacia <paramref name="baseBranch"/>.</summary>
    public Task<GitHubPullRequest> CreatePullRequestAsync(
        string owner,
        string repo,
        string title,
        string headBranch,
        string baseBranch,
        string? body,
        bool draft = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ValidateBranchName(headBranch);
        ValidateBranchName(baseBranch);

        var payload = new GitHubCreatePullRequest
        {
            Title = title,
            Head = headBranch,
            Base = baseBranch,
            Body = body,
            Draft = draft,
        };
        HttpContent content = JsonContent.Create(payload, GitHubJsonContext.Default.GitHubCreatePullRequest);
        return SendAsync(HttpMethod.Post, $"{RepoPath(owner, repo)}/pulls", content, GitHubJsonContext.Default.GitHubPullRequest, cancellationToken);
    }

    /// <summary>
    /// <c>git push -u &lt;remote&gt; &lt;branch&gt;</c> autenticado. El PAT viaja como cabecera HTTP inyectada mediante
    /// variables de entorno <c>GIT_CONFIG_COUNT/KEY/VALUE</c> (git ≥ 2.31), nunca en los argumentos (visibles en <c>ps</c>)
    /// ni en <c>.git/config</c>. Solo se usa con remotos HTTPS de github.com.
    /// </summary>
    public async Task<ProcessResult> PushBranchAsync(
        ProcessTreeManager processes,
        GitSettings gitSettings,
        string repositoryDirectory,
        string remoteName,
        string branch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(gitSettings);
        ValidateBranchName(branch);
        if (!RemoteNameRegex().IsMatch(remoteName))
        {
            throw new ArgumentException($"Nombre de remoto inválido: '{remoteName}'.", nameof(remoteName));
        }

        string token = _tokenProvider() ?? throw new InvalidOperationException("No hay sesión de GitHub.");
        TimeSpan timeout = TimeSpan.FromSeconds(Math.Max(10, gitSettings.TimeoutSeconds));

        ProcessResult remoteUrl = await processes.RunAsync(
            new ProcessRequest(gitSettings.GitExecutable, ["remote", "get-url", remoteName], repositoryDirectory, timeout),
            cancellationToken).ConfigureAwait(false);
        string url = remoteUrl.StandardOutput.Trim();
        if (!remoteUrl.Succeeded || !url.StartsWith(GitHubHttpsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("El remoto debe ser una URL HTTPS de github.com.");
        }

        string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "http." + GitHubHttpsPrefix + ".extraheader",
            ["GIT_CONFIG_VALUE_0"] = "AUTHORIZATION: basic " + basic,
        };

        return await processes.RunAsync(
            new ProcessRequest(gitSettings.GitExecutable, ["push", "--set-upstream", remoteName, branch], repositoryDirectory, timeout)
            {
                Environment = environment,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Extrae <c>owner</c> y <c>repo</c> de una URL HTTPS de github.com.</summary>
    public static bool TryParseRepositoryUrl(string url, out string owner, out string repo)
    {
        owner = repo = string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] parts = uri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length != 2)
        {
            return false;
        }

        string name = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (!OwnerRegex().IsMatch(parts[0]) || !RepoRegex().IsMatch(name))
        {
            return false;
        }

        owner = parts[0];
        repo = name;
        return true;
    }

    /// <summary>Subconjunto estricto de las reglas de <c>git check-ref-format</c>.</summary>
    public static bool IsValidBranchName(string? branch) =>
        !string.IsNullOrEmpty(branch)
        && branch.Length <= 200
        && BranchRegex().IsMatch(branch)
        && !branch.Contains("..", StringComparison.Ordinal)
        && !branch.Contains("//", StringComparison.Ordinal)
        && !branch.EndsWith('/')
        && !branch.EndsWith(".lock", StringComparison.Ordinal)
        && !branch.EndsWith('.');

    private static void ValidateBranchName(string branch)
    {
        if (!IsValidBranchName(branch))
        {
            throw new ArgumentException($"Nombre de rama inválido: '{branch}'.", nameof(branch));
        }
    }

    private static string RepoPath(string owner, string repo)
    {
        if (!OwnerRegex().IsMatch(owner ?? string.Empty) || !RepoRegex().IsMatch(repo ?? string.Empty))
        {
            throw new ArgumentException("Owner o repositorio inválido.");
        }

        return $"repos/{owner}/{repo}";
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string relativePath,
        HttpContent? content,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        string token = _tokenProvider() ?? throw new InvalidOperationException("No hay sesión de GitHub.");

        using var request = new HttpRequestMessage(method, relativePath) { Content = content };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.UserAgent.ParseAdd(_settings.UserAgent);
        request.Headers.Add("X-GitHub-Api-Version", _settings.ApiVersion);

        using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            string message = response.ReasonPhrase ?? "error";
            try
            {
                GitHubErrorBody? error = await response.Content
                    .ReadFromJsonAsync(GitHubJsonContext.Default.GitHubErrorBody, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(error?.Message))
                {
                    message = error.Message;
                }
            }
            catch (JsonException)
            {
                // Cuerpo no JSON: se conserva la ReasonPhrase.
            }

            throw new GitHubApiException(response.StatusCode, message);
        }

        T? result = await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken).ConfigureAwait(false);
        return result ?? throw new GitHubApiException(response.StatusCode, "Respuesta vacía.");
    }

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$")]
    private static partial Regex OwnerRegex();

    [GeneratedRegex(@"^(?!\.+$)[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RepoRegex();

    [GeneratedRegex(@"^(?!\.+$)[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RemoteNameRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._/-]*$")]
    private static partial Regex BranchRegex();
}
