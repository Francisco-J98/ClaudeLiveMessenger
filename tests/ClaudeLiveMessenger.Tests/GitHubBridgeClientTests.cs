using System.Net;
using System.Text;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class GitHubBridgeClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task SendsRequiredGitHubHeaders()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """{"id":1,"login":"octocat","html_url":"https://github.com/octocat"}"""));
        var client = new GitHubBridgeClient(new GitHubSettings(), () => "ghp_test", handler);

        GitHubUser user = await client.GetAuthenticatedUserAsync(TestContext.Current.CancellationToken);

        Assert.Equal("octocat", user.Login);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/user", request.RequestUri!.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("ghp_test", request.Headers.Authorization.Parameter);
        Assert.Equal("2022-11-28", Assert.Single(request.Headers.GetValues("X-GitHub-Api-Version")));
        Assert.Contains("application/vnd.github+json", request.Headers.Accept.ToString(), StringComparison.Ordinal);
        Assert.NotEmpty(request.Headers.UserAgent);
    }

    [Fact]
    public async Task CreatePullRequestPostsSnakeCaseBody()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.Created, """{"number":7,"html_url":"https://github.com/o/r/pull/7","state":"open","draft":false}"""));
        var client = new GitHubBridgeClient(new GitHubSettings(), () => "t", handler);

        GitHubPullRequest pr = await client.CreatePullRequestAsync("o", "r", "Título", "feature/x", "main", null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(7, pr.Number);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Equal("https://api.github.com/repos/o/r/pulls", handler.Requests[0].RequestUri!.ToString());
        string body = handler.Bodies[0]!;
        Assert.Contains("\"head\":\"feature/x\"", body, StringComparison.Ordinal);
        Assert.Contains("\"base\":\"main\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"body\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApiErrorsSurfaceGitHubMessage()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.UnprocessableEntity, """{"message":"Validation Failed"}"""));
        var client = new GitHubBridgeClient(new GitHubSettings(), () => "t", handler);

        GitHubApiException ex = await Assert.ThrowsAsync<GitHubApiException>(
            () => client.CreatePullRequestAsync("o", "r", "t", "a", "main", null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, ex.StatusCode);
        Assert.Contains("Validation Failed", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingTokenFailsBeforeAnyRequest()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var client = new GitHubBridgeClient(new GitHubSettings(), () => null, handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAuthenticatedUserAsync(TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("..", "r")]
    [InlineData("o", "..")]
    [InlineData("o/../x", "r")]
    [InlineData("-bad", "r")]
    public async Task RejectsInjectedOwnerOrRepo(string owner, string repo)
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var client = new GitHubBridgeClient(new GitHubSettings(), () => "t", handler);

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetRepositoryAsync(owner, repo, TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void RejectsNonHttpsApiBase() =>
        Assert.Throws<ArgumentException>(() => new GitHubBridgeClient(new GitHubSettings { ApiBaseUrl = "http://api.github.com" }, () => "t"));

    [Theory]
    [InlineData("main", true)]
    [InlineData("feature/clm-patch-1", true)]
    [InlineData("-delete", false)]
    [InlineData("a..b", false)]
    [InlineData("ends/", false)]
    [InlineData("x.lock", false)]
    [InlineData("has space", false)]
    [InlineData("", false)]
    public void ValidatesBranchNames(string branch, bool expected) =>
        Assert.Equal(expected, GitHubBridgeClient.IsValidBranchName(branch));

    [Theory]
    [InlineData("https://github.com/octo/repo.git", true, "octo", "repo")]
    [InlineData("https://github.com/octo/repo", true, "octo", "repo")]
    [InlineData("http://github.com/octo/repo", false, "", "")]
    [InlineData("https://evil.com/octo/repo", false, "", "")]
    [InlineData("https://github.com/octo/repo/extra", false, "", "")]
    public void ParsesRepositoryUrls(string url, bool ok, string owner, string repo)
    {
        Assert.Equal(ok, GitHubBridgeClient.TryParseRepositoryUrl(url, out string o, out string r));
        Assert.Equal(owner, o);
        Assert.Equal(repo, r);
    }
}
