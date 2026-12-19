using ClaudeLiveMessenger.Core;

namespace ClaudeLiveMessenger.Tests;

public sealed class MessageSegmenterTests
{
    [Fact]
    public void SplitsTextAndCodeBlocks()
    {
        const string message = """
            Aquí está:

            ```csharp
            var x = 1;
            ```
            Y listo.
            """;

        IReadOnlyList<MessageSegment> segments = MessageSegmenter.Split(message);

        Assert.Equal(3, segments.Count);
        Assert.Equal(new MessageSegment(false, "", "Aquí está:"), segments[0]);
        Assert.Equal(new MessageSegment(true, "csharp", "var x = 1;"), segments[1]);
        Assert.Equal(new MessageSegment(false, "", "Y listo."), segments[2]);
    }

    [Fact]
    public void LongerFenceContainsShorterOne()
    {
        const string message = "````markdown\n```\ninterior\n```\n````";
        MessageSegment segment = Assert.Single(MessageSegmenter.Split(message));
        Assert.True(segment.IsCode);
        Assert.Equal("```\ninterior\n```", segment.Text);
    }

    [Fact]
    public void UnclosedFenceIsStillCode()
    {
        MessageSegment segment = Assert.Single(MessageSegmenter.Split("```\nabierto"));
        Assert.True(segment.IsCode);
        Assert.Equal("abierto", segment.Text);
    }
}
