using ClaudeLiveMessenger.Core;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Árbol de archivos con checkboxes quirúrgicos:
/// columna 1 = enviar el archivo completo (marcar una carpeta marca todo su contenido);
/// columna 2 = carpetas incluidas en el Mapa de Firmas (ninguna marcada = todo el proyecto).
/// Incluye un filtro por nombre o ruta y un botón para desmarcar todo.
/// </summary>
public partial class FileTreeSelector : VBoxContainer
{
    private const int FileColumn = 0;
    private const int MapColumn = 1;

    private Tree _tree = null!;
    private Label _summary = null!;
    private LineEdit _filter = null!;
    private Button _clear = null!;
    private bool _suppressEvents;

    // Lo que hay pintado: si un reindexado devuelve exactamente los mismos archivos, el árbol no se reconstruye
    // (antes se rehacía entero tras cada parche o compilación, perdiendo carpetas desplegadas y posición).
    private string? _shownRoot;
    private string[] _shownPaths = [];

    // Selección en caché: recorrer el árbol cuesta una llamada al motor por nodo, y cada clic la pedía cuatro veces.
    private List<string>? _checkedCache;
    private List<string>? _foldersCache;

    // Carpetas plegadas antes de empezar a filtrar, para restaurarlas al borrar el filtro.
    private HashSet<string>? _collapsedBeforeFilter;

    public event Action? SelectionChanged;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 6);

        _summary = new Label { Text = "FILES_EMPTY", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        AddChild(_summary);

        var tools = new HBoxContainer();
        tools.AddThemeConstantOverride("separation", 6);
        AddChild(tools);

        _filter = new LineEdit
        {
            PlaceholderText = "FILES_FILTER",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize),
        };
        _filter.TextChanged += ApplyFilter;
        tools.AddChild(_filter);

        _clear = new Button
        {
            Text = "FILES_CLEAR_SELECTION",
            TooltipText = "FILES_CLEAR_SELECTION_TIP",
            Disabled = true,
            CustomMinimumSize = new Vector2(0, WlmThemeFactory.MinTouchSize),
        };
        _clear.Pressed += ClearSelection;
        tools.AddChild(_clear);

        _tree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SelectMode = Tree.SelectModeEnum.Row,
        };
        _tree.SetColumnTitle(FileColumn, "FILES_COLUMN_SEND");
        _tree.SetColumnTitle(MapColumn, "FILES_COLUMN_MAP");
        _tree.SetColumnExpand(FileColumn, true);
        _tree.SetColumnExpand(MapColumn, false);
        _tree.SetColumnCustomMinimumWidth(MapColumn, 64);
        _tree.ItemEdited += OnItemEdited;
        AddChild(_tree);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTranslationChanged && _tree?.GetRoot() is not null)
        {
            UpdateSummary();
        }
    }

    public void Clear()
    {
        _tree.Clear();
        _shownRoot = null;
        _shownPaths = [];
        _collapsedBeforeFilter = null;
        InvalidateSelection();
        _clear.Disabled = true;
        _summary.Text = "FILES_EMPTY";
        _summary.AutoTranslateMode = AutoTranslateModeEnum.Always;
    }

    public void ShowIndex(ProjectIndex index, IReadOnlyCollection<string> checkedFiles, IReadOnlyCollection<string> mapFolders)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (IsSameListing(index))
        {
            return; // mismos archivos: se conservan marcas, carpetas desplegadas y desplazamiento
        }

        // Mismo proyecto con archivos nuevos o borrados: se respetan las carpetas que el usuario plegó o desplegó.
        bool sameRoot = _shownRoot is not null && ProjectIndexer.PathComparer.Equals(_shownRoot, index.Root);
        Dictionary<string, bool>? previousCollapse = sameRoot ? CaptureCollapseState() : null;

        _suppressEvents = true;
        _tree.Clear();
        _collapsedBeforeFilter = null;
        TreeItem root = _tree.CreateItem();
        var folders = new Dictionary<string, TreeItem>(StringComparer.Ordinal) { [string.Empty] = root };
        var checkedSet = new HashSet<string>(checkedFiles, StringComparer.Ordinal);
        var mapSet = new HashSet<string>(mapFolders, StringComparer.Ordinal);
        var paths = new string[index.Entries.Count];

        for (int i = 0; i < index.Entries.Count; i++)
        {
            ProjectFileEntry entry = index.Entries[i];
            paths[i] = entry.RelativePath;
            int slash = entry.RelativePath.LastIndexOf('/');
            TreeItem parent = EnsureFolder(slash < 0 ? string.Empty : entry.RelativePath[..slash], folders, mapSet, previousCollapse);
            TreeItem item = _tree.CreateItem(parent);
            item.SetCellMode(FileColumn, TreeItem.TreeCellMode.Check);
            item.SetEditable(FileColumn, true);
            item.SetText(FileColumn, slash < 0 ? entry.RelativePath : entry.RelativePath[(slash + 1)..]);
            item.SetChecked(FileColumn, checkedSet.Contains(entry.RelativePath));
            item.SetMetadata(FileColumn, entry.RelativePath);
            item.SetTooltipText(FileColumn, entry.RelativePath);
            item.SetAutoTranslateMode(FileColumn, AutoTranslateModeEnum.Disabled);
        }

        // Estados indeterminados de carpetas según sus hijos.
        foreach (TreeItem folder in root.GetChildren())
        {
            RefreshFolderState(folder);
        }

        _shownRoot = index.Root;
        _shownPaths = paths;
        _suppressEvents = false;
        InvalidateSelection();
        UpdateSummary();
        if (_filter.Text.Length > 0)
        {
            ApplyFilter(_filter.Text);
        }
    }

    /// <summary>Escribe el filtro y lo aplica (igual que teclearlo).</summary>
    public void SetFilter(string text)
    {
        _filter.Text = text;
        ApplyFilter(text);
    }

    /// <summary>Rutas de los archivos visibles con el filtro actual, en orden.</summary>
    internal List<string> VisibleFiles()
    {
        var result = new List<string>();
        TreeItem? root = _tree.GetRoot();
        if (root is not null)
        {
            CollectVisible(root, result);
        }

        return result;
    }

    /// <summary>Carpetas desplegadas (visibles o no).</summary>
    internal List<string> ExpandedFolders() =>
        [.. CaptureCollapseState().Where(pair => !pair.Value).Select(pair => pair.Key).Order(StringComparer.Ordinal)];

    /// <summary>Pliega o despliega una carpeta por su ruta (como hacer clic en su flecha).</summary>
    internal void SetFolderCollapsed(string path, bool collapsed)
    {
        TreeItem? root = _tree.GetRoot();
        TreeItem? folder = root is null ? null : FindFolder(root, path);
        if (folder is not null)
        {
            folder.Collapsed = collapsed;
        }
    }

    private static TreeItem? FindFolder(TreeItem item, string path)
    {
        foreach (TreeItem child in item.GetChildren())
        {
            if (child.GetCellMode(MapColumn) != TreeItem.TreeCellMode.Check)
            {
                continue;
            }

            if (child.GetMetadata(MapColumn).AsString() == path)
            {
                return child;
            }

            TreeItem? nested = FindFolder(child, path);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static void CollectVisible(TreeItem item, List<string> result)
    {
        foreach (TreeItem child in item.GetChildren())
        {
            if (!child.Visible)
            {
                continue;
            }

            string path = child.GetMetadata(FileColumn).AsString();
            if (path.Length > 0)
            {
                result.Add(path);
            }
            else
            {
                CollectVisible(child, result);
            }
        }
    }

    public List<string> GetCheckedFiles() => [.. CheckedFiles()];

    public List<string> GetMapFolders() => [.. MapFolders()];

    private bool IsSameListing(ProjectIndex index)
    {
        if (_shownRoot is null
            || _tree.GetRoot() is null
            || !ProjectIndexer.PathComparer.Equals(_shownRoot, index.Root)
            || _shownPaths.Length != index.Entries.Count)
        {
            return false;
        }

        for (int i = 0; i < _shownPaths.Length; i++)
        {
            if (!string.Equals(_shownPaths[i], index.Entries[i].RelativePath, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private List<string> CheckedFiles()
    {
        if (_checkedCache is null)
        {
            _checkedCache = [];
            TreeItem? root = _tree.GetRoot();
            if (root is not null)
            {
                Collect(root, _checkedCache);
            }
        }

        return _checkedCache;
    }

    private List<string> MapFolders()
    {
        if (_foldersCache is null)
        {
            _foldersCache = [];
            TreeItem? root = _tree.GetRoot();
            if (root is not null)
            {
                CollectFolders(root, _foldersCache);
            }
        }

        return _foldersCache;
    }

    private void InvalidateSelection()
    {
        _checkedCache = null;
        _foldersCache = null;
    }

    private TreeItem EnsureFolder(string path, Dictionary<string, TreeItem> folders, HashSet<string> mapSet, Dictionary<string, bool>? previousCollapse)
    {
        if (folders.TryGetValue(path, out TreeItem? existing))
        {
            return existing;
        }

        int slash = path.LastIndexOf('/');
        TreeItem parent = EnsureFolder(slash < 0 ? string.Empty : path[..slash], folders, mapSet, previousCollapse);
        TreeItem folder = _tree.CreateItem(parent);
        folder.SetCellMode(FileColumn, TreeItem.TreeCellMode.Check);
        folder.SetEditable(FileColumn, true);
        folder.SetText(FileColumn, (slash < 0 ? path : path[(slash + 1)..]) + "/");
        folder.SetMetadata(FileColumn, string.Empty);
        folder.SetAutoTranslateMode(FileColumn, AutoTranslateModeEnum.Disabled);
        folder.SetCellMode(MapColumn, TreeItem.TreeCellMode.Check);
        folder.SetEditable(MapColumn, true);
        folder.SetChecked(MapColumn, mapSet.Contains(path));
        folder.SetMetadata(MapColumn, path);
        folder.SetTooltipText(MapColumn, "FILES_MAP_TOOLTIP");
        folder.Collapsed = previousCollapse is not null && previousCollapse.TryGetValue(path, out bool collapsed)
            ? collapsed
            : path.Contains('/', StringComparison.Ordinal);
        folders[path] = folder;
        return folder;
    }

    private void OnItemEdited()
    {
        if (_suppressEvents)
        {
            return;
        }

        TreeItem? item = _tree.GetEdited();
        if (item is null)
        {
            return;
        }

        _suppressEvents = true;
        if (_tree.GetEditedColumn() == FileColumn)
        {
            bool value = item.IsChecked(FileColumn);
            SetCheckedRecursive(item, value, visibleOnly: _filter.Text.Length > 0);
            TreeItem? root = _tree.GetRoot();
            if (item.GetChildCount() > 0)
            {
                // Con filtro activo solo se marcó lo visible: el estado de la carpeta depende de todos sus hijos.
                RefreshFolderState(item);
            }

            for (TreeItem? parent = item.GetParent(); parent is not null && parent != root; parent = parent.GetParent())
            {
                RefreshFolderState(parent, recurse: false);
            }
        }

        _suppressEvents = false;
        InvalidateSelection();
        UpdateSummary();
        SelectionChanged?.Invoke();
    }

    /// <summary>Desmarca todos los archivos (las carpetas del mapa no cambian).</summary>
    private void ClearSelection()
    {
        TreeItem? root = _tree.GetRoot();
        if (root is null || CheckedFiles().Count == 0)
        {
            return;
        }

        _suppressEvents = true;
        foreach (TreeItem child in root.GetChildren())
        {
            SetCheckedRecursive(child, false, visibleOnly: false);
        }

        _suppressEvents = false;
        InvalidateSelection();
        UpdateSummary();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Muestra solo los archivos cuyo nombre o ruta contiene el texto (sin distinguir mayúsculas) y despliega las
    /// carpetas con coincidencias. Al borrar el filtro vuelve el plegado anterior. No cambia ninguna marca.
    /// </summary>
    private void ApplyFilter(string text)
    {
        TreeItem? root = _tree.GetRoot();
        if (root is null)
        {
            return;
        }

        string needle = text.Trim();
        if (needle.Length == 0)
        {
            foreach (TreeItem child in root.GetChildren())
            {
                ShowAll(child, _collapsedBeforeFilter);
            }

            _collapsedBeforeFilter = null;
            return;
        }

        if (_collapsedBeforeFilter is null)
        {
            // Se captura en una variable local: CaptureCollapseState consulta _collapsedBeforeFilter y, si ya
            // estuviera asignado (vacío), daría todas las carpetas por desplegadas.
            var collapsedNow = new HashSet<string>(StringComparer.Ordinal);
            foreach ((string path, bool collapsed) in CaptureCollapseState())
            {
                if (collapsed)
                {
                    collapsedNow.Add(path);
                }
            }

            _collapsedBeforeFilter = collapsedNow;
        }

        foreach (TreeItem child in root.GetChildren())
        {
            FilterItem(child, needle);
        }
    }

    private static bool FilterItem(TreeItem item, string needle)
    {
        string path = item.GetMetadata(FileColumn).AsString();
        if (path.Length > 0)
        {
            bool match = path.Contains(needle, StringComparison.OrdinalIgnoreCase);
            item.Visible = match;
            return match;
        }

        bool any = false;
        foreach (TreeItem child in item.GetChildren())
        {
            any |= FilterItem(child, needle);
        }

        item.Visible = any;
        if (any)
        {
            item.Collapsed = false;
        }

        return any;
    }

    private static void ShowAll(TreeItem item, HashSet<string>? collapsed)
    {
        item.Visible = true;
        if (item.GetCellMode(MapColumn) != TreeItem.TreeCellMode.Check)
        {
            return; // archivo
        }

        if (collapsed is not null)
        {
            item.Collapsed = collapsed.Contains(item.GetMetadata(MapColumn).AsString());
        }

        foreach (TreeItem child in item.GetChildren())
        {
            ShowAll(child, collapsed);
        }
    }

    /// <summary>Ruta de cada carpeta y si está plegada.</summary>
    private Dictionary<string, bool> CaptureCollapseState()
    {
        var state = new Dictionary<string, bool>(StringComparer.Ordinal);
        TreeItem? root = _tree.GetRoot();
        if (root is not null)
        {
            if (_collapsedBeforeFilter is not null)
            {
                // Con un filtro activo las carpetas están desplegadas a la fuerza: vale el plegado anterior.
                CaptureFolders(root, state, _collapsedBeforeFilter);
            }
            else
            {
                CaptureFolders(root, state, null);
            }
        }

        return state;
    }

    private static void CaptureFolders(TreeItem item, Dictionary<string, bool> state, HashSet<string>? collapsedOverride)
    {
        foreach (TreeItem child in item.GetChildren())
        {
            if (child.GetCellMode(MapColumn) != TreeItem.TreeCellMode.Check)
            {
                continue;
            }

            string path = child.GetMetadata(MapColumn).AsString();
            state[path] = collapsedOverride?.Contains(path) ?? child.Collapsed;
            CaptureFolders(child, state, collapsedOverride);
        }
    }

    private static void SetCheckedRecursive(TreeItem item, bool value, bool visibleOnly)
    {
        if (visibleOnly && !item.Visible)
        {
            return;
        }

        item.SetChecked(FileColumn, value);
        item.SetIndeterminate(FileColumn, false);
        foreach (TreeItem child in item.GetChildren())
        {
            SetCheckedRecursive(child, value, visibleOnly);
        }
    }

    /// <summary>Marca la carpeta si todos sus hijos lo están, indeterminada si solo algunos.</summary>
    private static void RefreshFolderState(TreeItem folder, bool recurse = true)
    {
        if (folder.GetChildCount() == 0)
        {
            return;
        }

        int checkedCount = 0;
        bool anyPartial = false;
        foreach (TreeItem child in folder.GetChildren())
        {
            if (recurse && child.GetChildCount() > 0)
            {
                RefreshFolderState(child);
            }

            if (child.IsChecked(FileColumn))
            {
                checkedCount++;
            }
            else if (child.IsIndeterminate(FileColumn))
            {
                anyPartial = true;
            }
        }

        bool all = checkedCount == folder.GetChildCount();
        folder.SetChecked(FileColumn, all);
        folder.SetIndeterminate(FileColumn, !all && (checkedCount > 0 || anyPartial));
    }

    private static void Collect(TreeItem item, List<string> result)
    {
        foreach (TreeItem child in item.GetChildren())
        {
            string path = child.GetMetadata(FileColumn).AsString();
            if (path.Length > 0)
            {
                if (child.IsChecked(FileColumn))
                {
                    result.Add(path);
                }
            }
            else
            {
                Collect(child, result);
            }
        }
    }

    private static void CollectFolders(TreeItem item, List<string> result)
    {
        foreach (TreeItem child in item.GetChildren())
        {
            if (child.GetCellMode(MapColumn) == TreeItem.TreeCellMode.Check)
            {
                if (child.IsChecked(MapColumn))
                {
                    result.Add(child.GetMetadata(MapColumn).AsString());
                }

                CollectFolders(child, result);
            }
        }
    }

    private void UpdateSummary()
    {
        int files = CheckedFiles().Count;
        int folders = MapFolders().Count;
        _clear.Disabled = files == 0;
        _summary.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _summary.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            TranslationServer.Translate("FILES_SUMMARY"),
            files,
            folders == 0 ? TranslationServer.Translate("FILES_MAP_ALL") : folders.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
