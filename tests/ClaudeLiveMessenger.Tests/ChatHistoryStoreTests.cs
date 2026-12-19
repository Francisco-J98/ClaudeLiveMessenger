using ClaudeLiveMessenger.Core;

namespace ClaudeLiveMessenger.Tests;

public sealed class ChatHistoryStoreTests
{
    [Fact]
    public void PersistsEntriesPerContact()
    {
        using var dir = new TempProject("clm-history-");
        var store = new ChatHistoryStore(dir.Root);
        store.Append("opus-architect", ChatAuthor.User, ChatEntryKind.Text, "hola");
        store.Append("opus-architect", ChatAuthor.Contact, ChatEntryKind.Text, "respuesta");
        store.Append("sonnet-tests", ChatAuthor.System, ChatEntryKind.Build, "ok");

        var reopened = new ChatHistoryStore(dir.Root);
        IReadOnlyList<ChatEntry> architect = reopened.Get("opus-architect");
        Assert.Equal(["hola", "respuesta"], architect.Select(e => e.Text));
        Assert.Equal(ChatAuthor.Contact, architect[1].Author);
        Assert.Single(reopened.Get("sonnet-tests"));
        Assert.Contains("\"author\":\"Contact\"", File.ReadAllText(Path.Combine(dir.Root, "opus-architect.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void ClearEmptiesHistory()
    {
        using var dir = new TempProject("clm-history-");
        var store = new ChatHistoryStore(dir.Root);
        store.Append("a", ChatAuthor.User, ChatEntryKind.Text, "x");
        store.Clear("a");
        Assert.Empty(new ChatHistoryStore(dir.Root).Get("a"));
    }

    [Fact]
    public void CapsEntriesAndLength()
    {
        using var dir = new TempProject("clm-history-");
        var store = new ChatHistoryStore(dir.Root);
        for (int i = 0; i < ChatHistoryStore.MaxEntries + 5; i++)
        {
            store.Append("a", ChatAuthor.User, ChatEntryKind.Text, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        IReadOnlyList<ChatEntry> entries = store.Get("a");
        Assert.Equal(ChatHistoryStore.MaxEntries, entries.Count);
        Assert.Equal("5", entries[0].Text);

        ChatEntry big = store.Append("b", ChatAuthor.Contact, ChatEntryKind.Text, new string('x', ChatHistoryStore.MaxEntryChars + 10));
        Assert.True(big.Text.Length <= ChatHistoryStore.MaxEntryChars + 2);
    }

    [Theory]
    [InlineData("../../etc/passwd", "______etc_passwd")]
    [InlineData("Opus Architect", "opus_architect")]
    [InlineData("opus-architect--1a2b3c4d", "opus-architect--1a2b3c4d")]
    public void ContactIdIsSafeAsFileName(string id, string expected) =>
        Assert.Equal(expected, ChatHistoryStore.SafeId(id));
}
