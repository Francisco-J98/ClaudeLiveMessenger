namespace ClaudeLiveMessenger.Core;

/// <summary>Trozo de un mensaje: texto normal o bloque de código delimitado por ```.</summary>
public readonly record struct MessageSegment(bool IsCode, string Language, string Text);

/// <summary>Divide un mensaje en texto y bloques de código (para pintarlos con botón "Copiar").</summary>
public static class MessageSegmenter
{
    public static IReadOnlyList<MessageSegment> Split(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string[] lines = message.ReplaceLineEndings("\n").Split('\n');
        var segments = new List<MessageSegment>();
        var buffer = new List<string>();
        bool inCode = false;
        int fenceLength = 0;
        string language = string.Empty;

        foreach (string line in lines)
        {
            string trimmed = line.TrimStart();
            int ticks = CountLeadingBackticks(trimmed);

            if (!inCode && ticks >= 3)
            {
                Flush(isCode: false);
                inCode = true;
                fenceLength = ticks;
                language = trimmed[ticks..].Trim();
                continue;
            }

            if (inCode && ticks >= fenceLength && trimmed[ticks..].Trim().Length == 0)
            {
                Flush(isCode: true);
                inCode = false;
                language = string.Empty;
                continue;
            }

            buffer.Add(line);
        }

        Flush(inCode);
        return segments;

        void Flush(bool isCode)
        {
            string text = string.Join('\n', buffer);
            buffer.Clear();
            if (isCode ? text.Length > 0 : text.Trim().Length > 0)
            {
                segments.Add(new MessageSegment(isCode, language, isCode ? text : text.Trim('\n')));
            }
        }
    }

    private static int CountLeadingBackticks(string text)
    {
        int count = 0;
        while (count < text.Length && text[count] == '`')
        {
            count++;
        }

        return count;
    }
}
