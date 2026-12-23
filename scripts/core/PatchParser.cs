namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Lee la respuesta de Claude y extrae los cambios. Formatos admitidos:
/// <list type="bullet">
/// <item><c>FILE: ruta</c> seguido de bloques <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt; SEARCH</c> / <c>=======</c> / <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt; REPLACE</c>
/// (también con la ruta sola en la línea anterior y dentro de bloques ``` ).</item>
/// <item><c>DELETE: ruta</c>.</item>
/// <item>Unified diff (<c>--- a/ruta</c>, <c>+++ b/ruta</c>, <c>@@ ... @@</c>), incluidos <c>/dev/null</c> para crear o borrar.</item>
/// </list>
/// </summary>
public static class PatchParser
{
    private const string SearchMarker = "<<<<<<<";
    private const string DividerMarker = "=======";
    private const string ReplaceMarker = ">>>>>>>";

    public static PatchParseResult Parse(string response)
    {
        ArgumentNullException.ThrowIfNull(response);

        string[] lines = response.ReplaceLineEndings("\n").Split('\n');
        var files = new List<FilePatch>();
        var byPath = new Dictionary<string, FilePatch>(ProjectIndexer.PathComparer);
        var warnings = new List<string>();

        string? currentPath = null;
        string? lastPathLike = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.Trim();

            if (TryStripPrefix(trimmed, "FILE:", out string filePath))
            {
                currentPath = CleanPath(filePath);
                continue;
            }

            if (TryStripPrefix(trimmed, "DELETE:", out string deletePath))
            {
                string path = CleanPath(deletePath);
                FilePatch patch = GetOrAdd(path, PatchOperation.Delete);
                patch.Operation = PatchOperation.Delete;
                continue;
            }

            if (trimmed.StartsWith(SearchMarker, StringComparison.Ordinal) && trimmed.Contains("SEARCH", StringComparison.Ordinal))
            {
                string? path = currentPath ?? lastPathLike;
                int end = ReadSearchReplace(lines, i + 1, out string search, out string replace, out bool closed);
                if (!closed)
                {
                    warnings.Add($"Bloque SEARCH sin cerrar en la línea {i + 1}.");
                }

                if (path is null)
                {
                    warnings.Add($"Bloque SEARCH sin archivo en la línea {i + 1}: usa 'FILE: ruta'.");
                }
                else
                {
                    FilePatch patch = GetOrAdd(path, search.Length == 0 ? PatchOperation.Create : PatchOperation.Modify);
                    if (closed)
                    {
                        patch.Hunks.Add(new PatchHunk(search, replace));
                    }
                    else
                    {
                        // Respuesta cortada (límite de tokens o copia parcial): aplicar un REPLACE a medias
                        // escribiría código truncado. El archivo queda marcado como inválido.
                        patch.ParseError ??= $"Bloque SEARCH/REPLACE sin cerrar (línea {i + 1}): la respuesta está cortada.";
                    }
                }

                i = end;
                continue;
            }

            if (line.StartsWith("--- ", StringComparison.Ordinal) && i + 1 < lines.Length && lines[i + 1].StartsWith("+++ ", StringComparison.Ordinal))
            {
                i = ReadUnifiedDiff(lines, i, warnings, GetOrAdd);
                currentPath = null;
                continue;
            }

            if (trimmed.Length > 0 && !trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                lastPathLike = LooksLikePath(trimmed) ? CleanPath(trimmed) : null;
            }
        }

        return new PatchParseResult(files, warnings);

        FilePatch GetOrAdd(string path, PatchOperation operation)
        {
            if (!byPath.TryGetValue(path, out FilePatch? patch))
            {
                patch = new FilePatch(path, operation);
                byPath[path] = patch;
                files.Add(patch);
            }

            return patch;
        }
    }

    private static int ReadSearchReplace(string[] lines, int start, out string search, out string replace, out bool closed)
    {
        var searchLines = new List<string>();
        var replaceLines = new List<string>();
        bool inReplace = false;
        closed = false;

        int i = start;
        for (; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();
            if (!inReplace && trimmed == DividerMarker)
            {
                inReplace = true;
                continue;
            }

            if (inReplace && trimmed.StartsWith(ReplaceMarker, StringComparison.Ordinal))
            {
                closed = true;
                break;
            }

            (inReplace ? replaceLines : searchLines).Add(lines[i]);
        }

        search = string.Join('\n', searchLines);
        replace = string.Join('\n', replaceLines);
        return i;
    }

    private static int ReadUnifiedDiff(string[] lines, int start, List<string> warnings, Func<string, PatchOperation, FilePatch> getOrAdd)
    {
        string oldPath = DiffPath(lines[start][4..]);
        string newPath = DiffPath(lines[start + 1][4..]);
        bool isNew = oldPath == "/dev/null";
        bool isDelete = newPath == "/dev/null";
        string path = isDelete ? oldPath : newPath;

        FilePatch patch = getOrAdd(path, isNew ? PatchOperation.Create : isDelete ? PatchOperation.Delete : PatchOperation.Modify);
        if (isDelete)
        {
            patch.Operation = PatchOperation.Delete;
        }

        int i = start + 2;
        while (i < lines.Length && lines[i].StartsWith("@@", StringComparison.Ordinal))
        {
            var search = new List<string>();
            var replace = new List<string>();
            i++;
            for (; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("@@", StringComparison.Ordinal)
                    || line.StartsWith("--- ", StringComparison.Ordinal)
                    || line.StartsWith("diff ", StringComparison.Ordinal)
                    || line.StartsWith("```", StringComparison.Ordinal))
                {
                    break;
                }

                if (line.Length == 0)
                {
                    // Algunas herramientas quitan el espacio de las líneas de contexto vacías.
                    search.Add(string.Empty);
                    replace.Add(string.Empty);
                    continue;
                }

                switch (line[0])
                {
                    case ' ':
                        search.Add(line[1..]);
                        replace.Add(line[1..]);
                        break;
                    case '-':
                        search.Add(line[1..]);
                        break;
                    case '+':
                        replace.Add(line[1..]);
                        break;
                    case '\\':
                        break; // "\ No newline at end of file"
                    default:
                        warnings.Add($"Línea de diff no reconocida en {path}: '{line}'.");
                        break;
                }
            }

            TrimTrailingEmpty(search, replace);
            if (!isDelete)
            {
                patch.Hunks.Add(new PatchHunk(isNew ? string.Empty : string.Join('\n', search), string.Join('\n', replace)));
            }
        }

        return i - 1;
    }

    private static void TrimTrailingEmpty(List<string> search, List<string> replace)
    {
        // Líneas vacías finales producidas por el salto de línea que cierra la respuesta.
        while (search.Count > 0 && replace.Count > 0 && search[^1].Length == 0 && replace[^1].Length == 0)
        {
            search.RemoveAt(search.Count - 1);
            replace.RemoveAt(replace.Count - 1);
        }
    }

    private static string DiffPath(string raw)
    {
        string path = raw.Trim();
        int tab = path.IndexOf('\t');
        if (tab >= 0)
        {
            path = path[..tab];
        }

        if (path.StartsWith("a/", StringComparison.Ordinal) || path.StartsWith("b/", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        return path == "/dev/null" ? path : CleanPath(path);
    }

    private static bool TryStripPrefix(string trimmed, string prefix, out string rest)
    {
        string candidate = trimmed.Trim('*', '#', ' ');
        if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rest = candidate[prefix.Length..];
            return true;
        }

        rest = string.Empty;
        return false;
    }

    private static string CleanPath(string raw) =>
        ProjectIndexer.NormalizeRelative(raw.Trim().Trim('`', '*', '"', '\'').Trim());

    private static bool LooksLikePath(string trimmed)
    {
        string candidate = trimmed.Trim('`', '*', '"', '\'');
        return candidate.Length is > 2 and < 260
            && !candidate.Contains(' ', StringComparison.Ordinal)
            && candidate.Contains('.', StringComparison.Ordinal)
            && !candidate.EndsWith(':')
            && (candidate.Contains('/', StringComparison.Ordinal) || candidate.Contains('\\', StringComparison.Ordinal) || Path.HasExtension(candidate));
    }
}
