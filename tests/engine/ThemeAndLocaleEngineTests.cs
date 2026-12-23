using ClaudeLiveMessenger.Core;
using ClaudeLiveMessenger.UI;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

namespace ClaudeLiveMessenger.EngineTests;

/// <summary>
/// Pruebas que necesitan el motor de Godot en ejecución (GdUnit4 + gdUnit4.test.adapter):
/// cambio de tema en caliente, cambio de idioma con TranslationServer y carga de escenas.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ThemeAndLocaleEngineTests
{
    [TestCase]
    public void Theme_resources_exist_for_every_supported_theme()
    {
        foreach (string id in ThemeManager.SupportedThemes)
        {
            AssertThat(ResourceLoader.Exists(ThemeManager.PathFor(id))).IsTrue();
            AssertThat(ThemeManager.Load(id)).IsNotNull();
        }
    }

    [TestCase]
    public void Apply_swaps_theme_hot_and_raises_event()
    {
        var root = new Control();
        string? raised = null;
        void OnChanged(string id) => raised = id;
        ThemeManager.ThemeChanged += OnChanged;
        try
        {
            ThemeManager.Apply(root, "dark");
            AssertThat(ThemeManager.Current).IsEqual("dark");
            AssertThat(raised).IsEqual("dark");
            Theme dark = root.Theme;

            ThemeManager.Apply(root, "night");
            AssertThat(ThemeManager.Current).IsEqual("night");
            AssertThat(root.Theme).IsNotSame(dark);
        }
        finally
        {
            ThemeManager.ThemeChanged -= OnChanged;
            root.Free();
        }
    }

    [TestCase]
    public void Unknown_theme_falls_back_to_light()
    {
        var root = new Control();
        try
        {
            ThemeManager.Apply(root, "../../etc/passwd");
            AssertThat(ThemeManager.Current).IsEqual("light");
        }
        finally
        {
            root.Free();
        }
    }

    [TestCase]
    public void Palettes_match_the_specified_colors()
    {
        AssertThat(WlmPalette.ById("light").Background.ToHtml(false)).IsEqual("f4f7fa");
        AssertThat(WlmPalette.ById("dark").Background.ToHtml(false)).IsEqual("16181d");
        AssertThat(WlmPalette.ById("night").Background.ToHtml(false)).IsEqual("000000");
        AssertThat(WlmPalette.ById("xp").Background.ToHtml(false)).IsEqual("d6dff7");
        AssertThat(ThemeManager.SupportedThemes.Contains("xp")).IsTrue();
    }

    [TestCase]
    public void Locale_switch_translates_keys_in_three_languages()
    {
        string previous = TranslationServer.GetLocale();
        try
        {
            LocalizationManager.Apply("es_ES");
            AssertThat(TranslationServer.Translate("TOOLBAR_CONNECT_LOCAL").ToString()).IsEqual("Conectar directorio local");
            AssertThat(TranslationServer.Translate("CLAUDE_RECENT_REMOVE").ToString()).IsEqual("Quitar de recientes (no borra la carpeta ni sus archivos)");
            AssertThat(TranslationServer.Translate("API_WARN_OK_DONT_SHOW").ToString()).IsEqual("OK y no volver a mostrar");
            LocalizationManager.Apply("en");
            AssertThat(TranslationServer.Translate("TOOLBAR_CONNECT_LOCAL").ToString()).IsEqual("Connect local folder");
            AssertThat(TranslationServer.Translate("CLAUDE_RECENT_REMOVE").ToString()).IsEqual("Remove from recents (does not delete the folder or its files)");
            AssertThat(TranslationServer.Translate("API_WARN_OK_DONT_SHOW").ToString()).IsEqual("OK and don't show again");
            LocalizationManager.Apply("fr");
            AssertThat(TranslationServer.Translate("TOOLBAR_CONNECT_LOCAL").ToString()).IsEqual("Connecter un dossier local");
            AssertThat(TranslationServer.Translate("CLAUDE_RECENT_REMOVE").ToString()).IsEqual("Retirer des récents (ne supprime ni le dossier ni ses fichiers)");
            AssertThat(TranslationServer.Translate("API_WARN_OK_DONT_SHOW").ToString()).IsEqual("OK et ne plus afficher");
        }
        finally
        {
            TranslationServer.SetLocale(previous);
        }
    }

    [TestCase]
    public void All_scenes_load_and_instantiate()
    {
        string[] scenes =
        [
            "res://scenes/ContactListView.tscn",
            "res://scenes/ChatWindowView.tscn",
            "res://scenes/components/DiffPreviewCard.tscn",
            "res://scenes/components/FileTreeSelector.tscn",
            "res://scenes/MainShell.tscn",
        ];
        foreach (string path in scenes)
        {
            var packed = ResourceLoader.Load<PackedScene>(path);
            AssertThat(packed).IsNotNull();
            AssertThat(packed.CanInstantiate()).IsTrue();
            Node instance = packed.Instantiate();
            AssertThat(instance).IsNotNull();
            instance.Free();
        }
    }
}
