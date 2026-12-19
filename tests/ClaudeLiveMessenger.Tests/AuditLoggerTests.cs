using System.Text.Json;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class AuditLoggerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clm-audit-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void WritesOneJsonObjectPerLine()
    {
        using (var logger = new AuditLogger(_dir))
        {
            logger.Info(AuditCategory.Patch, "apply", "scripts/a.cs", "ok", "+3 -1");
            logger.Error(AuditCategory.Build, "dotnet-build", ".", "failed", "CS0103");
        }

        string[] lines = File.ReadAllLines(Path.Combine(_dir, AuditLogger.FileName));
        Assert.Equal(2, lines.Length);

        using JsonDocument first = JsonDocument.Parse(lines[0]);
        Assert.Equal("info", first.RootElement.GetProperty("level").GetString());
        Assert.Equal("patch", first.RootElement.GetProperty("category").GetString());
        Assert.Equal("+3 -1", first.RootElement.GetProperty("details").GetString());

        using JsonDocument second = JsonDocument.Parse(lines[1]);
        Assert.Equal("error", second.RootElement.GetProperty("level").GetString());
    }

    [Theory]
    [InlineData("token ghp_abcDEF123 end", "token *** end")]
    [InlineData("\"github_pat_11AA_bb\"", "\"***\"")]
    [InlineData("key=sk-ant-api03-xyz", "key=***")]
    [InlineData("nothing secret here", "nothing secret here")]
    public void RedactsKnownSecretFormats(string input, string expected) =>
        Assert.Equal(expected, AuditLogger.Redact(input));

    [Fact]
    public void RotatesWhenMaxSizeExceeded()
    {
        using (var logger = new AuditLogger(_dir, maxFileBytes: 1024))
        {
            for (int i = 0; i < 40; i++)
            {
                logger.Info(AuditCategory.Git, "commit", "repo", "ok", new string('x', 40));
            }
        }

        Assert.True(File.Exists(Path.Combine(_dir, AuditLogger.RotatedFileName)));
        Assert.True(new FileInfo(Path.Combine(_dir, AuditLogger.FileName)).Length <= 1024);
    }
}
