using System.Buffers;

namespace ClaudeLiveMessenger.Utilities;

/// <summary>
/// Búfer de caracteres reutilizable respaldado por <see cref="ArrayPool{T}.Shared"/>.
/// Tras alcanzar su tamaño de trabajo, <see cref="Clear"/> + <c>Append</c> no generan basura.
/// No es seguro para hilos: cada propietario lo protege con su propio <see cref="Lock"/>.
/// </summary>
public sealed class PooledCharBuffer : IDisposable
{
    private char[] _buffer;
    private int _length;

    public PooledCharBuffer(int initialCapacity = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(initialCapacity, 16);
        _buffer = ArrayPool<char>.Shared.Rent(initialCapacity);
    }

    public int Length => _length;

    public int Capacity => _buffer.Length;

    public ReadOnlySpan<char> WrittenSpan => _buffer.AsSpan(0, _length);

    public char this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_length, nameof(index));
            return _buffer[index];
        }
    }

    public void Clear() => _length = 0;

    /// <summary>Recorta el contenido a <paramref name="length"/> caracteres.</summary>
    public void Truncate(int length)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)length, (uint)_length, nameof(length));
        _length = length;
    }

    public void Append(char c)
    {
        if (_length == _buffer.Length)
        {
            Grow(1);
        }

        _buffer[_length++] = c;
    }

    public void Append(char c, int repeatCount)
    {
        if (repeatCount <= 0)
        {
            return;
        }

        if (repeatCount > _buffer.Length - _length)
        {
            Grow(repeatCount);
        }

        _buffer.AsSpan(_length, repeatCount).Fill(c);
        _length += repeatCount;
    }

    public void Append(ReadOnlySpan<char> text)
    {
        if (text.Length > _buffer.Length - _length)
        {
            Grow(text.Length);
        }

        text.CopyTo(_buffer.AsSpan(_length));
        _length += text.Length;
    }

    /// <summary>Añade un valor formateable sin cadenas intermedias.</summary>
    public void AppendFormatted<T>(T value, ReadOnlySpan<char> format = default)
        where T : ISpanFormattable
    {
        while (true)
        {
            if (value.TryFormat(_buffer.AsSpan(_length), out int written, format, System.Globalization.CultureInfo.InvariantCulture))
            {
                _length += written;
                return;
            }

            Grow(Math.Max(32, _buffer.Length - _length + 1));
        }
    }

    /// <summary>Reserva espacio libre para escribir directamente; confirmar con <see cref="Advance"/>.</summary>
    public Span<char> GetSpan(int sizeHint)
    {
        if (sizeHint > _buffer.Length - _length)
        {
            Grow(sizeHint);
        }

        return _buffer.AsSpan(_length);
    }

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)(_buffer.Length - _length), nameof(count));
        _length += count;
    }

    /// <summary>Último carácter escrito o <c>'\0'</c> si está vacío.</summary>
    public char LastOrDefault() => _length == 0 ? '\0' : _buffer[_length - 1];

    /// <summary>Materializa el contenido (única asignación, necesaria para portapapeles/UI).</summary>
    public override string ToString() => new(WrittenSpan);

    public void Dispose()
    {
        char[] toReturn = _buffer;
        _buffer = [];
        _length = 0;
        if (toReturn.Length > 0)
        {
            ArrayPool<char>.Shared.Return(toReturn);
        }
    }

    private void Grow(int additional)
    {
        int required = checked(_length + additional);
        int newSize = Math.Max(required, Math.Max(_buffer.Length * 2, 16));
        char[] next = ArrayPool<char>.Shared.Rent(newSize);
        _buffer.AsSpan(0, _length).CopyTo(next);
        char[] old = _buffer;
        _buffer = next;
        if (old.Length > 0)
        {
            ArrayPool<char>.Shared.Return(old);
        }
    }
}
