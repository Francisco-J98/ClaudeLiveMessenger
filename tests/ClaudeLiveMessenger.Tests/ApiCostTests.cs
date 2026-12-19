using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Tests;

public sealed class ApiCostTests
{
    private static readonly Dictionary<string, ApiModelPrice> Prices = ApiModelPrice.Defaults();

    [Fact]
    public void CacheReadsAreMuchCheaperThanFreshInput()
    {
        ApiCostEstimate cold = ApiCostCalculator.Estimate([new ApiUsageSample("claude-opus-5-5", 0, 20_000, 0, 0)], Prices);
        ApiCostEstimate warm = ApiCostCalculator.Estimate([new ApiUsageSample("claude-opus-5-5", 0, 0, 20_000, 0)], Prices);

        Assert.Equal(0.10m, cold.Usd);  // 20 000 × 5 $/M
        Assert.Equal(0.004m, warm.Usd); // 20 000 × 0,20 $/M
    }

    [Fact]
    public void UnknownModelHasNoPriceButKeepsTokens()
    {
        ApiCostEstimate cost = ApiCostCalculator.Estimate([new ApiUsageSample("modelo-x", 10, 0, 0, 5)], Prices);

        Assert.Null(cost.Usd);
        Assert.Equal(["modelo-x"], cost.UnpricedModels);
        Assert.Equal(10, cost.InputTokens);
        Assert.Null(ApiCostEstimate.Zero.Add(cost).Usd);
    }

    [Fact]
    public void SessionTotalAddsMessages()
    {
        ApiCostEstimate a = ApiCostCalculator.Estimate([new ApiUsageSample("claude-sonnet-5-5", 1_000_000, 0, 0, 0)], Prices);
        ApiCostEstimate b = ApiCostCalculator.Estimate([new ApiUsageSample("claude-sonnet-5-5", 0, 0, 0, 100_000)], Prices);

        ApiCostEstimate total = ApiCostEstimate.Zero.Add(a).Add(b);

        Assert.Equal(3m, total.Usd);
        Assert.Equal(1_000_000, total.InputTokens);
        Assert.Equal(100_000, total.OutputTokens);
    }

    [Theory]
    [InlineData(ApiCostWarningChoice.Ok, true, false)]
    [InlineData(ApiCostWarningChoice.OkDontShowAgain, true, true)]
    [InlineData(ApiCostWarningChoice.Cancel, false, false)]
    public void CostWarningChoices(ApiCostWarningChoice choice, bool proceeds, bool dismissed)
    {
        var settings = new AnthropicApiSettings();
        Assert.True(ApiCostWarningPolicy.ShouldShow(settings));

        Assert.Equal(proceeds, ApiCostWarningPolicy.Resolve(settings, choice));
        Assert.Equal(dismissed, settings.CostWarningDismissed);
        Assert.Equal(!dismissed, ApiCostWarningPolicy.ShouldShow(settings));
    }

    [Theory]
    [InlineData("0.0042", "$0.0042")]
    [InlineData("0.0304", "$0.030")]
    [InlineData("0.5", "$0.500")]
    [InlineData("12.345", "$12.35")]
    [InlineData("-1", "$0.0000")]
    public void UsdFormatting(string amount, string expected)
    {
        Span<char> buffer = stackalloc char[32];
        Assert.True(FormatHelperZeroAlloc.TryFormatUsd(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), buffer, out int written));
        Assert.Equal(expected, buffer[..written].ToString());
    }

    [Fact]
    public void UsdFormattingDoesNotAllocate()
    {
        Span<char> buffer = stackalloc char[32];
        FormatHelperZeroAlloc.TryFormatUsd(0.25m, buffer, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            FormatHelperZeroAlloc.TryFormatUsd(0.0123m + i, buffer, out _);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
