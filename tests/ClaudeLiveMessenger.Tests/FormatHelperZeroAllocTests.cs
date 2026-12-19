using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class FormatHelperZeroAllocTests
{
    [Theory]
    [InlineData(0, "~0")]
    [InlineData(850, "~850")]
    [InlineData(12_400, "~12.4k")]
    [InlineData(1_240_000, "~1.2M")]
    public void TryFormatTokens_FormatsCompactly(long tokens, string expected)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        Assert.True(FormatHelperZeroAlloc.TryFormatTokens(tokens, buffer, out int written));
        Assert.Equal(expected, buffer[..written].ToString());
    }

    [Fact]
    public void TryFormatDiffStat_FormatsAddedAndRemoved()
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        Assert.True(FormatHelperZeroAlloc.TryFormatDiffStat(12, 3, buffer, out int written));
        Assert.Equal("+12 -3", buffer[..written].ToString());
    }

    [Theory]
    [InlineData(350, "350 ms")]
    [InlineData(4_200, "4.2 s")]
    [InlineData(187_000, "3m 07s")]
    public void TryFormatDuration_PicksUnit(int milliseconds, string expected)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        Assert.True(FormatHelperZeroAlloc.TryFormatDuration(TimeSpan.FromMilliseconds(milliseconds), buffer, out int written));
        Assert.Equal(expected, buffer[..written].ToString());
    }

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(3_482, "3.4 KiB")]
    [InlineData(1_258_291, "1.2 MiB")]
    public void TryFormatBytes_UsesBinaryUnits(long bytes, string expected)
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        Assert.True(FormatHelperZeroAlloc.TryFormatBytes(bytes, buffer, out int written));
        Assert.Equal(expected, buffer[..written].ToString());
    }

    [Fact]
    public void TryFormat_ReturnsFalseWhenBufferTooSmall()
    {
        Span<char> tiny = stackalloc char[3];
        Assert.False(FormatHelperZeroAlloc.TryFormatDiffStat(12345, 678, tiny, out _));
        Assert.False(FormatHelperZeroAlloc.TryFormatTokens(12_400, tiny, out _));
        Assert.False(FormatHelperZeroAlloc.TryFormatBytes(3_482, tiny, out _));
    }

    [Theory]
    [InlineData(0, TokenTrafficLight.Green)]
    [InlineData(4_999, TokenTrafficLight.Green)]
    [InlineData(5_000, TokenTrafficLight.Amber)]
    [InlineData(24_999, TokenTrafficLight.Amber)]
    [InlineData(25_000, TokenTrafficLight.Red)]
    public void Classify_UsesThresholds(long tokens, TokenTrafficLight expected) =>
        Assert.Equal(expected, FormatHelperZeroAlloc.Classify(tokens, 5_000, 25_000));

    [Fact]
    public void EstimateTokens_IsCeilingOfCharsDividedByFour()
    {
        Assert.Equal(0, FormatHelperZeroAlloc.EstimateTokens(ReadOnlySpan<char>.Empty));
        Assert.Equal(1, FormatHelperZeroAlloc.EstimateTokens("abc".AsSpan()));
        Assert.Equal(2, FormatHelperZeroAlloc.EstimateTokens("abcde".AsSpan()));
    }

    [Fact]
    public void Formatting_DoesNotAllocateOnTheHeap()
    {
        Span<char> buffer = stackalloc char[FormatHelperZeroAlloc.MaxFormattedLength];
        RunAll(buffer); // Calentamiento: JIT y cachés de cultura.

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            RunAll(buffer);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);

        static void RunAll(Span<char> b)
        {
            FormatHelperZeroAlloc.TryFormatTokens(12_400, b, out _);
            FormatHelperZeroAlloc.TryFormatDiffStat(42, 7, b, out _);
            FormatHelperZeroAlloc.TryFormatDuration(TimeSpan.FromSeconds(4.2), b, out _);
            FormatHelperZeroAlloc.TryFormatBytes(1_258_291, b, out _);
            FormatHelperZeroAlloc.EstimateTokens("public sealed class Foo { }".AsSpan());
        }
    }
}
