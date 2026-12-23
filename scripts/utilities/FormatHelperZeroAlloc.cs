using System.Globalization;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>Semáforo del estimador de tokens.</summary>
public enum TokenTrafficLight : byte
{
    Green = 0,
    Amber = 1,
    Red = 2,
}

/// <summary>
/// Formateo sin asignaciones en el heap: todo escribe en un <see cref="Span{T}"/> del llamador
/// mediante <see cref="ISpanFormattable.TryFormat"/>. La conversión final a <see cref="string"/>
/// (necesaria para <c>Label.Text</c> en Godot) queda en manos de la UI, que solo la hace cuando el valor cambia.
/// </summary>
public static class FormatHelperZeroAlloc
{
    /// <summary>Tamaño de búfer suficiente para cualquier salida de esta clase.</summary>
    public const int MaxFormattedLength = 64;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Estimación de tokens: ceil(caracteres / 4). Es una aproximación, no un tokenizador real.</summary>
    public static int EstimateTokens(ReadOnlySpan<char> text) => (text.Length + 3) >> 2;

    /// <summary>Estimación a partir de un recuento de caracteres ya conocido.</summary>
    public static long EstimateTokens(long charCount) =>
        charCount <= 0 ? 0 : (charCount + 3) >> 2;

    /// <summary>Clasifica una cantidad de tokens según los umbrales configurados (verde &lt; ámbar &lt; rojo).</summary>
    public static TokenTrafficLight Classify(long tokens, int greenBelow, int amberBelow)
    {
        if (tokens < greenBelow)
        {
            return TokenTrafficLight.Green;
        }

        return tokens < amberBelow ? TokenTrafficLight.Amber : TokenTrafficLight.Red;
    }

    /// <summary>
    /// Formatea tokens de forma compacta: <c>~850</c>, <c>~12.4k</c>, <c>~1.2M</c>.
    /// </summary>
    public static bool TryFormatTokens(long tokens, Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        if (destination.IsEmpty)
        {
            return false;
        }

        destination[0] = '~';
        Span<char> rest = destination[1..];
        bool ok;
        int written;

        if (tokens < 1_000)
        {
            ok = tokens.TryFormat(rest, out written, default, Invariant);
        }
        else if (tokens < 999_950)
        {
            // A partir de 999 950 el redondeo a un decimal daría "1000k": pasa a millones.
            ok = TryFormatScaled(tokens / 1_000d, 'k', rest, out written);
        }
        else
        {
            ok = TryFormatScaled(tokens / 1_000_000d, 'M', rest, out written);
        }

        if (!ok)
        {
            return false;
        }

        charsWritten = written + 1;
        return true;
    }

    /// <summary>Formatea un resumen de diff: <c>+12 -3</c>.</summary>
    public static bool TryFormatDiffStat(int added, int removed, Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        int pos = 0;

        if (!TryAppend('+', destination, ref pos)
            || !added.TryFormat(destination[pos..], out int a, default, Invariant))
        {
            return false;
        }

        pos += a;

        if (!TryAppend(' ', destination, ref pos)
            || !TryAppend('-', destination, ref pos)
            || !removed.TryFormat(destination[pos..], out int r, default, Invariant))
        {
            return false;
        }

        charsWritten = pos + r;
        return true;
    }

    /// <summary>Formatea una duración: <c>350 ms</c>, <c>4.2 s</c>, <c>3m 07s</c>.</summary>
    public static bool TryFormatDuration(TimeSpan duration, Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        int pos = 0;

        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        if (duration.TotalSeconds < 1)
        {
            if (!((int)duration.TotalMilliseconds).TryFormat(destination, out pos, default, Invariant)
                || !TryAppend(" ms", destination, ref pos))
            {
                return false;
            }
        }
        else if (duration.TotalMinutes < 1)
        {
            if (!duration.TotalSeconds.TryFormat(destination, out pos, "0.0", Invariant)
                || !TryAppend(" s", destination, ref pos))
            {
                return false;
            }
        }
        else
        {
            if (!((long)duration.TotalMinutes).TryFormat(destination, out pos, default, Invariant)
                || !TryAppend("m ", destination, ref pos)
                || !duration.Seconds.TryFormat(destination[pos..], out int s, "00", Invariant))
            {
                return false;
            }

            pos += s;
            if (!TryAppend('s', destination, ref pos))
            {
                return false;
            }
        }

        charsWritten = pos;
        return true;
    }

    /// <summary>
    /// Formatea un importe en dólares para el contador de coste: <c>$0.0042</c> por debajo de un céntimo,
    /// <c>$0.123</c> por debajo de un dólar y <c>$12.34</c> a partir de ahí.
    /// </summary>
    public static bool TryFormatUsd(decimal amount, Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        if (amount < 0)
        {
            amount = 0;
        }

        int pos = 0;
        if (!TryAppend('$', destination, ref pos))
        {
            return false;
        }

        string format = amount < 0.01m ? "0.0000" : amount < 1m ? "0.000" : "0.00";
        if (!amount.TryFormat(destination[pos..], out int written, format, Invariant))
        {
            return false;
        }

        charsWritten = pos + written;
        return true;
    }

    /// <summary>Formatea bytes en unidades binarias: <c>512 B</c>, <c>3.4 KiB</c>, <c>1.2 MiB</c>.</summary>
    public static bool TryFormatBytes(long bytes, Span<char> destination, out int charsWritten)
    {
        charsWritten = 0;
        int pos;

        if (bytes < 1024)
        {
            if (!bytes.TryFormat(destination, out pos, default, Invariant) || !TryAppend(" B", destination, ref pos))
            {
                return false;
            }
        }
        else
        {
            double value = bytes;
            ReadOnlySpan<char> unit = " KiB";
            value /= 1024d;
            if (value >= 1024d)
            {
                value /= 1024d;
                unit = " MiB";
            }

            if (value >= 1024d)
            {
                value /= 1024d;
                unit = " GiB";
            }

            if (!value.TryFormat(destination, out pos, "0.0", Invariant) || !TryAppend(unit, destination, ref pos))
            {
                return false;
            }
        }

        charsWritten = pos;
        return true;
    }

    private static bool TryFormatScaled(double value, char suffix, Span<char> destination, out int written)
    {
        written = 0;
        if (!value.TryFormat(destination, out int pos, "0.#", Invariant))
        {
            return false;
        }

        if (!TryAppend(suffix, destination, ref pos))
        {
            return false;
        }

        written = pos;
        return true;
    }

    private static bool TryAppend(char c, Span<char> destination, ref int pos)
    {
        if ((uint)pos >= (uint)destination.Length)
        {
            return false;
        }

        destination[pos++] = c;
        return true;
    }

    private static bool TryAppend(ReadOnlySpan<char> text, Span<char> destination, ref int pos)
    {
        if (!text.TryCopyTo(destination[pos..]))
        {
            return false;
        }

        pos += text.Length;
        return true;
    }
}
