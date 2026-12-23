using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.UI;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

namespace ClaudeLiveMessenger.EngineTests;

/// <summary>
/// Comportamiento de la interfaz que necesita el motor: el hilo del chat no crece sin límite, y el árbol de archivos
/// filtra, conserva el plegado al reindexar y no se reconstruye si nada cambió.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class UiBehaviourEngineTests
{
    private static Window Root => ((SceneTree)Engine.GetMainLoop()).Root;

    private static ProjectIndex Index(string root, params string[] paths)
    {
        var entries = new List<ProjectFileEntry>();
        foreach (string path in paths.Order(StringComparer.Ordinal))
        {
            entries.Add(new ProjectFileEntry(path, 10, DateTime.UnixEpoch, path.EndsWith(".cs", StringComparison.Ordinal)));
        }

        return new ProjectIndex(root, entries, 0);
    }

    [TestCase]
    public void Chat_thread_keeps_a_bounded_number_of_nodes()
    {
        var chat = ResourceLoader.Load<PackedScene>("res://scenes/ChatWindowView.tscn").Instantiate<ChatWindowView>();
        Root.AddChild(chat);
        try
        {
            chat.ShowHistory([]);
            AssertThat(chat.RenderedCount).IsEqual(1); // la guía de la conversación vacía

            for (int i = 0; i < ChatWindowView.MaxRendered + 40; i++)
            {
                chat.AddEntry(new ChatEntry { Author = ChatAuthor.System, Kind = ChatEntryKind.Text, Text = "mensaje " + i });
            }

            AssertThat(chat.RenderedCount).IsEqual(ChatWindowView.MaxRendered);

            chat.ShowHistory([new ChatEntry { Author = ChatAuthor.User, Kind = ChatEntryKind.Text, Text = "hola" }]);
            AssertThat(chat.RenderedCount).IsEqual(1);
        }
        finally
        {
            chat.Free();
        }
    }

    [TestCase]
    public void File_tree_filters_without_changing_the_selection()
    {
        var tree = ResourceLoader.Load<PackedScene>("res://scenes/components/FileTreeSelector.tscn").Instantiate<FileTreeSelector>();
        Root.AddChild(tree);
        try
        {
            ProjectIndex index = Index("/proj", "README.md", "scripts/core/Player.cs", "scripts/ui/Hud.cs", "scripts/ui/HudTheme.cs");
            tree.ShowIndex(index, ["scripts/core/Player.cs"], []);
            AssertThat(tree.VisibleFiles().Count).IsEqual(4);

            tree.SetFilter("hud");
            AssertThat(string.Join('|', tree.VisibleFiles())).IsEqual("scripts/ui/Hud.cs|scripts/ui/HudTheme.cs");
            AssertThat(string.Join('|', tree.GetCheckedFiles())).IsEqual("scripts/core/Player.cs");

            tree.SetFilter(string.Empty);
            AssertThat(tree.VisibleFiles().Count).IsEqual(4);
            AssertThat(string.Join('|', tree.ExpandedFolders())).IsEqual("scripts"); // al quitar el filtro vuelve el plegado previo
        }
        finally
        {
            tree.Free();
        }
    }

    [TestCase]
    public void File_tree_keeps_expanded_folders_when_the_project_is_reindexed()
    {
        var tree = ResourceLoader.Load<PackedScene>("res://scenes/components/FileTreeSelector.tscn").Instantiate<FileTreeSelector>();
        Root.AddChild(tree);
        try
        {
            tree.ShowIndex(Index("/proj", "scripts/core/Player.cs", "scripts/ui/Hud.cs"), [], []);
            tree.SetFolderCollapsed("scripts/ui", false);
            AssertThat(string.Join('|', tree.ExpandedFolders())).IsEqual("scripts|scripts/ui");

            // Mismos archivos: no se reconstruye nada.
            tree.ShowIndex(Index("/proj", "scripts/core/Player.cs", "scripts/ui/Hud.cs"), [], []);
            AssertThat(string.Join('|', tree.ExpandedFolders())).IsEqual("scripts|scripts/ui");

            // Un parche crea un archivo: el árbol se rehace, pero lo desplegado sigue desplegado.
            tree.ShowIndex(Index("/proj", "scripts/core/Player.cs", "scripts/ui/Hud.cs", "scripts/ui/New.cs"), ["scripts/ui/New.cs"], []);
            AssertThat(string.Join('|', tree.ExpandedFolders())).IsEqual("scripts|scripts/ui");
            AssertThat(string.Join('|', tree.GetCheckedFiles())).IsEqual("scripts/ui/New.cs");

            // Otro proyecto: plegado por defecto.
            tree.ShowIndex(Index("/other", "scripts/ui/Hud.cs"), [], []);
            AssertThat(string.Join('|', tree.ExpandedFolders())).IsEqual("scripts");
        }
        finally
        {
            tree.Free();
        }
    }

    [TestCase]
    public void Contact_list_exposes_its_header_and_group_can_be_reparented()
    {
        var list = ResourceLoader.Load<PackedScene>("res://scenes/ContactListView.tscn").Instantiate<ContactListView>();
        var host = new VBoxContainer();
        Root.AddChild(host);
        host.AddChild(list);
        try
        {
            // La ventana principal saca la cabecera de la pestaña para dejarla siempre a la vista.
            Control header = list.Header;
            AssertThat(header).IsNotNull();
            header.Reparent(host);
            host.MoveChild(header, 0);
            AssertThat(header.GetParent()).IsEqual(host);
            list.SetUserName("Ana Pérez");
            list.SetUserStatus("coding");
            list.SetProjectPath("/proj");
        }
        finally
        {
            host.Free();
        }
    }

    [TestCase]
    public void Conversation_title_text_exists_in_three_languages()
    {
        string previous = TranslationServer.GetLocale();
        try
        {
            LocalizationManager.Apply("es_ES");
            AssertThat(TranslationServer.Translate("CHAT_WINDOW_TITLE").ToString()).IsEqual("Conversación");
            LocalizationManager.Apply("en");
            AssertThat(TranslationServer.Translate("CHAT_WINDOW_TITLE").ToString()).IsEqual("Conversation");
            LocalizationManager.Apply("fr");
            AssertThat(TranslationServer.Translate("CHAT_WINDOW_TITLE").ToString()).IsEqual("Conversation");
        }
        finally
        {
            TranslationServer.SetLocale(previous);
        }
    }

    [TestCase]
    public void New_interface_texts_exist_in_three_languages()
    {
        string previous = TranslationServer.GetLocale();
        try
        {
            foreach (string locale in LocalizationManager.SupportedLocales)
            {
                LocalizationManager.Apply(locale);
                foreach (string key in new[] { "MSG_BUSY_WAIT", "FILES_REFRESH", "FILES_REFRESH_TIP", "FILES_FILTER", "FILES_CLEAR_SELECTION", "FILES_CLEAR_SELECTION_TIP", "CHAT_EMPTY_HINT" })
                {
                    AssertThat(TranslationServer.Translate(key).ToString()).IsNotEqual(key);
                }
            }
        }
        finally
        {
            TranslationServer.SetLocale(previous);
        }
    }
}
