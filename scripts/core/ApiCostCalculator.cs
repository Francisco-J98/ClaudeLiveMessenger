using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Tokens de un intento de la API. Si un filtro de seguridad rechaza la petición y se reintenta en otro modelo,
/// cada intento llega por separado (<c>usage.iterations</c>) y se cobra a la tarifa de su propio modelo.
/// </summary>
public readonly record struct ApiUsageSample(
    string Model,
    long InputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    long OutputTokens)
{
    public long TotalInputTokens => InputTokens + CacheWriteTokens + CacheReadTokens;
}

/// <summary>Coste estimado de un mensaje. <see cref="Usd"/> es <c>null</c> si algún modelo no tiene precio configurado.</summary>
public readonly record struct ApiCostEstimate(
    long InputTokens,
    long CacheWriteTokens,
    long CacheReadTokens,
    long OutputTokens,
    decimal? Usd,
    IReadOnlyList<string> UnpricedModels)
{
    public static ApiCostEstimate Zero { get; } = new(0, 0, 0, 0, 0m, []);

    /// <summary>Suma dos estimaciones (contador de sesión). Si alguna no tenía precio, el total tampoco lo tiene.</summary>
    public ApiCostEstimate Add(ApiCostEstimate other) => new(
        InputTokens + other.InputTokens,
        CacheWriteTokens + other.CacheWriteTokens,
        CacheReadTokens + other.CacheReadTokens,
        OutputTokens + other.OutputTokens,
        Usd is { } a && other.Usd is { } b ? a + b : null,
        [.. UnpricedModels.Union(other.UnpricedModels, StringComparer.Ordinal)]);
}

/// <summary>
/// Calcula el coste orientativo de una respuesta con los precios de <c>messenger_settings.json</c>
/// (USD por millón de tokens). No sustituye a la factura de la consola de Anthropic.
/// </summary>
public static class ApiCostCalculator
{
    private const decimal PerMillion = 1_000_000m;

    public static ApiCostEstimate Estimate(IReadOnlyList<ApiUsageSample> samples, IReadOnlyDictionary<string, ApiModelPrice> prices)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(prices);

        long input = 0, write = 0, read = 0, output = 0;
        decimal usd = 0m;
        List<string>? unpriced = null;
        foreach (ApiUsageSample sample in samples)
        {
            input += sample.InputTokens;
            write += sample.CacheWriteTokens;
            read += sample.CacheReadTokens;
            output += sample.OutputTokens;

            if (prices.TryGetValue(sample.Model, out ApiModelPrice? price))
            {
                usd += (sample.InputTokens * price.Input
                        + sample.CacheWriteTokens * price.CacheWrite
                        + sample.CacheReadTokens * price.CacheRead
                        + sample.OutputTokens * price.Output) / PerMillion;
            }
            else
            {
                unpriced ??= [];
                if (!unpriced.Contains(sample.Model, StringComparer.Ordinal))
                {
                    unpriced.Add(sample.Model);
                }
            }
        }

        return new ApiCostEstimate(input, write, read, output, unpriced is null ? usd : null, unpriced ?? (IReadOnlyList<string>)[]);
    }
}

/// <summary>Botón pulsado en el aviso de créditos de pago.</summary>
public enum ApiCostWarningChoice : byte
{
    Cancel = 0,
    Ok = 1,
    OkDontShowAgain = 2,
}

/// <summary>
/// Reglas del aviso «puede consumir créditos de pago adicionales», que se muestra al activar el modo API y al
/// enviar por la API, salvo que el usuario haya elegido «OK y no volver a mostrar».
/// </summary>
public static class ApiCostWarningPolicy
{
    public static bool ShouldShow(AnthropicApiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !settings.CostWarningDismissed;
    }

    /// <summary>Aplica la elección. Devuelve <c>true</c> si se puede continuar (activar o enviar).</summary>
    public static bool Resolve(AnthropicApiSettings settings, ApiCostWarningChoice choice)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (choice == ApiCostWarningChoice.OkDontShowAgain)
        {
            settings.CostWarningDismissed = true;
        }

        return choice != ApiCostWarningChoice.Cancel;
    }
}
