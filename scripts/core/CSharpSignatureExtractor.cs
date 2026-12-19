using ClaudeLiveMessenger.Utilities;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Extrae el "Mapa de Firmas" de un archivo C#: espacios de nombres, tipos y miembros visibles
/// (<c>public</c>, <c>protected</c>, <c>internal</c> o miembros de interfaz) sin cuerpos, comentarios,
/// directivas <c>using</c> ni de preprocesador.
/// <para>
/// Es un analizador léxico ligero (no Roslyn): entiende comentarios, literales de cadena normales, verbatim,
/// interpolados (con agujeros anidados) y raw (<c>"""</c>), caracteres, bloques e inicializadores.
/// Trabaja sobre <see cref="ReadOnlySpan{T}"/> y escribe en búferes reutilizables: tras el calentamiento no asigna memoria.
/// </para>
/// </summary>
public static class CSharpSignatureExtractor
{
    private const int MaxDepth = 128;
    private const int IndentWidth = 2;

    private enum Mode : byte
    {
        Namespace,
        Type,
        Interface,
        Body,
        Accessors,
        Enum,
        Initializer,
    }

    /// <summary>
    /// Añade a <paramref name="output"/> las firmas de <paramref name="source"/>.
    /// <paramref name="scratch"/> es un búfer de trabajo (se vacía al empezar).
    /// </summary>
    public static void Extract(ReadOnlySpan<char> source, PooledCharBuffer output, PooledCharBuffer scratch)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(scratch);

        Span<Mode> stack = stackalloc Mode[MaxDepth];
        int depth = 0;
        stack[depth] = Mode.Namespace;

        int keepDepth = 0;   // niveles de indentación emitidos
        int parenDepth = 0;  // paréntesis/corchetes abiertos en la cabecera actual
        bool atLineStart = true;
        scratch.Clear();

        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            Mode mode = stack[depth];

            // Directivas de preprocesador (#region, #if...): se descartan hasta fin de línea.
            if (atLineStart && c == '#')
            {
                i = SkipToEndOfLine(source, i);
                continue;
            }

            if (c == '\n')
            {
                atLineStart = true;
                AppendSpace(mode, scratch, output);
                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                AppendSpace(mode, scratch, output);
                i++;
                continue;
            }

            atLineStart = false;

            // Comentarios.
            if (c == '/' && i + 1 < source.Length)
            {
                if (source[i + 1] == '/')
                {
                    i = SkipToEndOfLine(source, i);
                    continue;
                }

                if (source[i + 1] == '*')
                {
                    int end = source[(i + 2)..].IndexOf("*/");
                    i = end < 0 ? source.Length : i + 2 + end + 2;
                    AppendSpace(mode, scratch, output);
                    continue;
                }
            }

            // Literales.
            if (c is '"' or '\'' or '@' or '$')
            {
                int end = SkipLiteral(source, i);
                if (end > i)
                {
                    if (mode == Mode.Enum)
                    {
                        output.Append(source[i..end]);
                    }
                    else if (mode is not (Mode.Body or Mode.Initializer))
                    {
                        scratch.Append(source[i..end]);
                    }

                    i = end;
                    continue;
                }
            }

            switch (mode)
            {
                case Mode.Body:
                case Mode.Initializer:
                    if (c == '{')
                    {
                        Push(stack, ref depth, Mode.Body);
                    }
                    else if (c == '}')
                    {
                        depth--;
                    }

                    i++;
                    continue;

                case Mode.Enum:
                    if (c == '}')
                    {
                        TrimTrailingSpace(output);
                        output.Append(" }\n");
                        depth--;
                    }
                    else
                    {
                        output.Append(c);
                    }

                    i++;
                    continue;
            }

            // Modos que acumulan cabecera: Namespace, Type, Interface, Accessors.
            if (c is '(' or '[')
            {
                parenDepth++;
                scratch.Append(c);
                i++;
                continue;
            }

            if (c is ')' or ']')
            {
                if (parenDepth > 0)
                {
                    parenDepth--;
                }

                scratch.Append(c);
                i++;
                continue;
            }

            if (parenDepth > 0)
            {
                // Llaves dentro de paréntesis/corchetes (p. ej. new[] { } en un atributo) se tratan como texto.
                scratch.Append(c);
                i++;
                continue;
            }

            if (mode == Mode.Accessors)
            {
                if (c == ';')
                {
                    EmitAccessor(scratch, output);
                }
                else if (c == '{')
                {
                    EmitAccessor(scratch, output);
                    Push(stack, ref depth, Mode.Body);
                }
                else if (c == '=' && i + 1 < source.Length && source[i + 1] == '>')
                {
                    EmitAccessor(scratch, output);
                    Push(stack, ref depth, Mode.Initializer);
                    i = SkipExpressionToSemicolon(source, i + 2, stack, ref depth);
                    continue;
                }
                else if (c == '}')
                {
                    scratch.Clear();
                    output.Append(" }\n");
                    depth--;
                }
                else
                {
                    scratch.Append(c);
                }

                i++;
                continue;
            }

            // Namespace, Type o Interface.
            if (c == ';')
            {
                HandleStatement(scratch.WrittenSpan, stack[depth], keepDepth, output);
                scratch.Clear();
                i++;
                continue;
            }

            if (c == '}')
            {
                scratch.Clear();
                if (depth > 0)
                {
                    depth--;
                    keepDepth--;
                    Indent(output, keepDepth);
                    output.Append("}\n");
                }

                i++;
                continue;
            }

            if (c == '{')
            {
                ReadOnlySpan<char> header = scratch.WrittenSpan.Trim();
                Mode container = stack[depth];

                if (header.IsEmpty)
                {
                    Push(stack, ref depth, Mode.Body);
                }
                else if (FindTopLevelAssignment(header) >= 0)
                {
                    // Inicializador (= new() { ... }) o cuerpo de expresión (=> x switch { ... }):
                    // la sentencia continúa hasta ';' y se trunca entonces.
                    Push(stack, ref depth, Mode.Initializer);
                    i++;
                    continue;
                }
                else if (TryGetTypeKeyword(header, out Mode typeMode))
                {
                    if (typeMode == Mode.Namespace || IsVisible(header, container, isTypeDeclaration: true))
                    {
                        Indent(output, keepDepth);
                        EmitHeader(header, output);
                        if (typeMode == Mode.Enum)
                        {
                            output.Append(" { ");
                            Push(stack, ref depth, Mode.Enum);
                        }
                        else
                        {
                            output.Append(" {\n");
                            Push(stack, ref depth, typeMode);
                            keepDepth++;
                        }
                    }
                    else
                    {
                        Push(stack, ref depth, Mode.Body);
                    }
                }
                else if (StripAttributes(header).IndexOf('(') >= 0)
                {
                    // Método, constructor, operador: se emite la firma y se descarta el cuerpo.
                    if (IsVisible(header, container, isTypeDeclaration: false))
                    {
                        Indent(output, keepDepth);
                        EmitHeader(header, output);
                        output.Append(";\n");
                    }

                    Push(stack, ref depth, Mode.Body);
                }
                else if (IsVisible(header, container, isTypeDeclaration: false))
                {
                    // Propiedad, indexador o evento con accesores.
                    Indent(output, keepDepth);
                    EmitHeader(header, output);
                    output.Append(" {");
                    Push(stack, ref depth, Mode.Accessors);
                }
                else
                {
                    Push(stack, ref depth, Mode.Body);
                }

                scratch.Clear();
                i++;
                continue;
            }

            scratch.Append(c);
            i++;
        }
    }

    /// <summary>
    /// Devuelve el índice siguiente al literal que empieza en <paramref name="start"/>,
    /// o <paramref name="start"/> si ahí no empieza ningún literal (p. ej. un identificador <c>@class</c>).
    /// </summary>
    public static int SkipLiteral(ReadOnlySpan<char> source, int start)
    {
        char first = source[start];
        if (first == '\'')
        {
            int j = start + 1;
            while (j < source.Length)
            {
                char c = source[j];
                if (c == '\\')
                {
                    j += 2;
                    continue;
                }

                if (c == '\'')
                {
                    return j + 1;
                }

                if (c == '\n')
                {
                    return j;
                }

                j++;
            }

            return source.Length;
        }

        int p = start;
        int dollars = 0;
        bool verbatim = false;
        while (p < source.Length && (source[p] == '$' || source[p] == '@'))
        {
            if (source[p] == '$')
            {
                dollars++;
            }
            else
            {
                verbatim = true;
            }

            p++;
        }

        if (p >= source.Length || source[p] != '"')
        {
            return start;
        }

        int quotes = 0;
        while (p + quotes < source.Length && source[p + quotes] == '"')
        {
            quotes++;
        }

        if (quotes >= 3)
        {
            // Literal raw: termina en la misma cantidad de comillas.
            ReadOnlySpan<char> rest = source[(p + quotes)..];
            int run = 0;
            for (int k = 0; k < rest.Length; k++)
            {
                if (rest[k] == '"')
                {
                    run++;
                    if (run == quotes)
                    {
                        // Absorbe comillas extra contiguas (forman parte del cierre).
                        int end = p + quotes + k + 1;
                        while (end < source.Length && source[end] == '"')
                        {
                            end++;
                        }

                        return end;
                    }
                }
                else
                {
                    run = 0;
                }
            }

            return source.Length;
        }

        if (quotes == 2)
        {
            return p + 2; // ""
        }

        int i = p + 1;
        while (i < source.Length)
        {
            char c = source[i];
            if (verbatim)
            {
                if (c == '"')
                {
                    if (i + 1 < source.Length && source[i + 1] == '"')
                    {
                        i += 2;
                        continue;
                    }

                    return i + 1;
                }
            }
            else
            {
                if (c == '\\')
                {
                    i += 2;
                    continue;
                }

                if (c == '"')
                {
                    return i + 1;
                }

                if (c == '\n')
                {
                    return i;
                }
            }

            if (dollars > 0 && c == '{')
            {
                if (i + 1 < source.Length && source[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                i = SkipInterpolationHole(source, i + 1);
                continue;
            }

            i++;
        }

        return source.Length;
    }

    private static int SkipInterpolationHole(ReadOnlySpan<char> source, int start)
    {
        int braces = 1;
        int i = start;
        while (i < source.Length)
        {
            char c = source[i];
            if (c is '"' or '\'' or '@' or '$')
            {
                int end = SkipLiteral(source, i);
                if (end > i)
                {
                    i = end;
                    continue;
                }
            }

            if (c == '{')
            {
                braces++;
            }
            else if (c == '}' && --braces == 0)
            {
                return i + 1;
            }

            i++;
        }

        return source.Length;
    }

    /// <summary>Salta un cuerpo de expresión (<c>=&gt; ...;</c>) dentro de un bloque de accesores.</summary>
    private static int SkipExpressionToSemicolon(ReadOnlySpan<char> source, int start, Span<Mode> stack, ref int depth)
    {
        int nesting = 0;
        int i = start;
        while (i < source.Length)
        {
            char c = source[i];
            if (c is '"' or '\'' or '@' or '$')
            {
                int end = SkipLiteral(source, i);
                if (end > i)
                {
                    i = end;
                    continue;
                }
            }

            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i = SkipToEndOfLine(source, i);
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                nesting++;
            }
            else if (c is ')' or ']' or '}')
            {
                nesting--;
            }
            else if (c == ';' && nesting <= 0)
            {
                depth--; // sale del modo Initializer
                return i + 1;
            }

            i++;
        }

        depth--;
        return source.Length;
    }

    private static void HandleStatement(ReadOnlySpan<char> raw, Mode container, int keepDepth, PooledCharBuffer output)
    {
        ReadOnlySpan<char> statement = raw.Trim();
        if (statement.IsEmpty || statement[0] == '=')
        {
            return; // vacío o resto de "= valor;" tras una propiedad
        }

        if (StartsWithWord(statement, "using")
            || statement.StartsWith("global using", StringComparison.Ordinal)
            || StartsWithWord(statement, "extern"))
        {
            return;
        }

        if (StartsWithWord(statement, "namespace"))
        {
            EmitHeader(statement, output);
            output.Append(";\n");
            return;
        }

        bool isType = TryGetTypeKeyword(statement, out _);
        if (!IsVisible(statement, container, isType))
        {
            return;
        }

        int assignment = FindTopLevelAssignment(statement);
        if (assignment >= 0)
        {
            bool arrow = assignment + 1 < statement.Length && statement[assignment + 1] == '>';
            ReadOnlySpan<char> head = statement[..assignment].TrimEnd();
            if (arrow && !isType && StripAttributes(head).IndexOf('(') < 0)
            {
                // Propiedad o indexador con cuerpo de expresión: solo lectura.
                Indent(output, keepDepth);
                EmitHeader(head, output);
                output.Append(" { get; }\n");
                return;
            }

            statement = head;
        }

        Indent(output, keepDepth);
        EmitHeader(statement, output);
        output.Append(";\n");
    }

    /// <summary>
    /// Índice del primer <c>=</c> o <c>=&gt;</c> fuera de paréntesis, ignorando <c>==</c>, <c>!=</c>, <c>&lt;=</c> y <c>&gt;=</c>.
    /// </summary>
    private static int FindTopLevelAssignment(ReadOnlySpan<char> header)
    {
        int nesting = 0;
        for (int i = 0; i < header.Length; i++)
        {
            char c = header[i];
            if (c is '(' or '[')
            {
                nesting++;
            }
            else if (c is ')' or ']')
            {
                nesting--;
            }
            else if (c == '=' && nesting == 0)
            {
                char next = i + 1 < header.Length ? header[i + 1] : '\0';
                char prev = i > 0 ? header[i - 1] : '\0';
                if (next == '>')
                {
                    return i;
                }

                if (next == '=')
                {
                    i++;
                    continue;
                }

                if (prev is '!' or '<' or '>' or '=')
                {
                    continue;
                }

                return i;
            }
        }

        return -1;
    }

    private static bool TryGetTypeKeyword(ReadOnlySpan<char> header, out Mode mode)
    {
        ReadOnlySpan<char> core = StripAttributes(header);
        int paren = core.IndexOf('(');
        ReadOnlySpan<char> prefix = paren >= 0 ? core[..paren] : core;

        if (ContainsWord(prefix, "namespace"))
        {
            mode = Mode.Namespace;
            return true;
        }

        if (ContainsWord(prefix, "interface"))
        {
            mode = Mode.Interface;
            return true;
        }

        if (ContainsWord(prefix, "enum"))
        {
            mode = Mode.Enum;
            return true;
        }

        if (ContainsWord(prefix, "class") || ContainsWord(prefix, "struct") || ContainsWord(prefix, "record"))
        {
            mode = Mode.Type;
            return true;
        }

        mode = Mode.Body;
        return false;
    }

    private static bool IsVisible(ReadOnlySpan<char> header, Mode container, bool isTypeDeclaration)
    {
        ReadOnlySpan<char> core = StripAttributes(header);
        int paren = core.IndexOf('(');
        ReadOnlySpan<char> modifiers = paren >= 0 ? core[..paren] : core;

        if (ContainsWord(modifiers, "private") && !ContainsWord(modifiers, "protected"))
        {
            return false;
        }

        if (ContainsWord(modifiers, "public") || ContainsWord(modifiers, "protected") || ContainsWord(modifiers, "internal"))
        {
            return true;
        }

        // Sin modificador: miembros de interfaz son públicos; tipos de nivel superior son internal.
        return container == Mode.Interface || (isTypeDeclaration && container == Mode.Namespace);
    }

    private static void EmitAccessor(PooledCharBuffer scratch, PooledCharBuffer output)
    {
        ReadOnlySpan<char> accessor = scratch.WrittenSpan.Trim();
        if (!accessor.IsEmpty)
        {
            output.Append(' ');
            EmitHeader(accessor, output);
            output.Append(';');
        }

        scratch.Clear();
    }

    /// <summary>Emite la cabecera quitando atributos salvo los relevantes para Godot (Export, Signal, GlobalClass, Tool).</summary>
    private static void EmitHeader(ReadOnlySpan<char> header, PooledCharBuffer output)
    {
        header = header.Trim();
        while (!header.IsEmpty && header[0] == '[')
        {
            int close = FindMatchingBracket(header);
            if (close < 0)
            {
                break;
            }

            ReadOnlySpan<char> attribute = header[..(close + 1)];
            ReadOnlySpan<char> name = attribute[1..].TrimStart();
            if (name.StartsWith("Export", StringComparison.Ordinal)
                || name.StartsWith("Signal", StringComparison.Ordinal)
                || name.StartsWith("GlobalClass", StringComparison.Ordinal)
                || name.StartsWith("Tool", StringComparison.Ordinal))
            {
                output.Append(attribute);
                output.Append(' ');
            }

            header = header[(close + 1)..].TrimStart();
        }

        output.Append(header);
    }

    /// <summary>Quita los grupos de atributos iniciales (<c>[...]</c>) para clasificar la declaración.</summary>
    private static ReadOnlySpan<char> StripAttributes(ReadOnlySpan<char> header)
    {
        header = header.TrimStart();
        while (!header.IsEmpty && header[0] == '[')
        {
            int close = FindMatchingBracket(header);
            if (close < 0)
            {
                break;
            }

            header = header[(close + 1)..].TrimStart();
        }

        return header;
    }

    private static int FindMatchingBracket(ReadOnlySpan<char> text)
    {
        int nesting = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[')
            {
                nesting++;
            }
            else if (text[i] == ']' && --nesting == 0)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool StartsWithWord(ReadOnlySpan<char> text, ReadOnlySpan<char> word) =>
        text.StartsWith(word, StringComparison.Ordinal)
        && (text.Length == word.Length || !IsIdentifierChar(text[word.Length]));

    private static bool ContainsWord(ReadOnlySpan<char> text, ReadOnlySpan<char> word)
    {
        int offset = 0;
        while (offset < text.Length)
        {
            int index = text[offset..].IndexOf(word, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            int absolute = offset + index;
            bool startOk = absolute == 0 || !IsIdentifierChar(text[absolute - 1]);
            int after = absolute + word.Length;
            bool endOk = after >= text.Length || !IsIdentifierChar(text[after]);
            if (startOk && endOk)
            {
                return true;
            }

            offset = absolute + 1;
        }

        return false;
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@';

    private static int SkipToEndOfLine(ReadOnlySpan<char> source, int start)
    {
        int newline = source[start..].IndexOf('\n');
        return newline < 0 ? source.Length : start + newline; // el '\n' lo procesa el bucle principal
    }

    private static void AppendSpace(Mode mode, PooledCharBuffer scratch, PooledCharBuffer output)
    {
        switch (mode)
        {
            case Mode.Body:
            case Mode.Initializer:
                return;
            case Mode.Enum:
                if (output.Length > 0 && output.LastOrDefault() != ' ')
                {
                    output.Append(' ');
                }

                return;
            default:
                if (scratch.Length > 0 && scratch.LastOrDefault() != ' ')
                {
                    scratch.Append(' ');
                }

                return;
        }
    }

    private static void TrimTrailingSpace(PooledCharBuffer output)
    {
        int length = output.Length;
        while (length > 0 && output[length - 1] == ' ')
        {
            length--;
        }

        output.Truncate(length);
    }

    private static void Indent(PooledCharBuffer output, int level) => output.Append(' ', level * IndentWidth);

    private static void Push(Span<Mode> stack, ref int depth, Mode mode)
    {
        if (depth + 1 >= stack.Length)
        {
            throw new InvalidOperationException("Anidamiento de llaves demasiado profundo para el extractor de firmas.");
        }

        stack[++depth] = mode;
    }
}
