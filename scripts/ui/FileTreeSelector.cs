using ClaudeLiveMessenger.Core;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Árbol de archivos con checkboxes quirúrgicos:
/// columna 1 = enviar el archivo completo (marcar una carpeta marca todo su contenido);
/// columna 2 = carpetas incluidas en el Mapa de Firmas (ninguna marcada = todo el proyecto).
/// </summary>
public partial class FileTreeSelector : VBoxContainer
{
    private const int FileColumn = 0;
    private const int MapColumn = 1;

    private Tree _tree = null!;
    private Label _summary = null!;
    private bool _suppressEvents;

    public event Action? SelectionChanged;

    public override void _Ready()
    {
        AddThemeConstantOverride("separation", 6);

        _summary = new Label { Text = "FILES_EMPTY", ThemeTypeVariation = WlmThemeFactory.MutedLabel, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        AddChild(_summary);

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
        _summary.Text = "FILES_EMPTY";
        _summary.AutoTranslateMode = AutoTranslateModeEnum.Always;
    }

    public void ShowIndex(ProjectIndex index, IReadOnlyCollection<string> checkedFiles, IReadOnlyCollection<string> mapFolders)
    {
        ArgumentNullException.ThrowIfNull(index);
        _suppressEvents = true;
        _tree.Clear();
        TreeItem root = _tree.CreateItem();
        var folders = new Dictionary<string, TreeItem>(StringComparer.Ordinal) { [string.Empty] = root };
        var checkedSet = new HashSet<string>(checkedFiles, StringComparer.Ordinal);
        var mapSet = new HashSet<string>(mapFolders, StringComparer.Ordinal);

        foreach (ProjectFileEntry entry in index.Entries)
        {
            int slash = entry.RelativePath.LastIndexOf('/');
            TreeItem parent = EnsureFolder(slash < 0 ? string.Empty : entry.RelativePath[..slash], folders, mapSet);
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

        _suppressEvents = false;
        UpdateSummary();
    }

    public List<string> GetCheckedFiles()
    {
        var result = new List<string>();
        TreeItem? root = _tree.GetRoot();
        if (root is not null)
        {
            Collect(root, result);
        }

        return result;
    }

    public List<string> GetMapFolders()
    {
        var result = new List<string>();
        TreeItem? root = _tree.GetRoot();
        if (root is not null)
        {
            CollectFolders(root, result);
        }

        return result;
    }

    private TreeItem EnsureFolder(string path, Dictionary<string, TreeItem> folders, HashSet<string> mapSet)
    {
        if (folders.TryGetValue(path, out TreeItem? existing))
        {
            return existing;
        }

        int slash = path.LastIndexOf('/');
        TreeItem parent = EnsureFolder(slash < 0 ? string.Empty : path[..slash], folders, mapSet);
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
        folder.Collapsed = path.Contains('/', StringComparison.Ordinal);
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
            SetCheckedRecursive(item, value);
            for (TreeItem? parent = item.GetParent(); parent is not null && parent != _tree.GetRoot(); parent = parent.GetParent())
            {
                RefreshFolderState(parent);
            }
        }

        _suppressEvents = false;
        UpdateSummary();
        SelectionChanged?.Invoke();
    }

    private static void SetCheckedRecursive(TreeItem item, bool value)
    {
        item.SetChecked(FileColumn, value);
        item.SetIndeterminate(FileColumn, false);
        foreach (TreeItem child in item.GetChildren())
        {
            SetCheckedRecursive(child, value);
        }
    }

    /// <summary>Marca la carpeta si todos sus hijos lo están, indeterminada si solo algunos.</summary>
    private static void RefreshFolderState(TreeItem folder)
    {
        if (folder.GetChildCount() == 0)
        {
            return;
        }

        int checkedCount = 0;
        bool anyPartial = false;
        foreach (TreeItem child in folder.GetChildren())
        {
            if (child.GetChildCount() > 0)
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
        int files = GetCheckedFiles().Count;
        int folders = GetMapFolders().Count;
        _summary.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _summary.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            TranslationServer.Translate("FILES_SUMMARY"),
            files,
            folders == 0 ? TranslationServer.Translate("FILES_MAP_ALL") : folders.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
