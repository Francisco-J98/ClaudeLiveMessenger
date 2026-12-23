using ClaudeLiveMessenger.UI;
using Godot;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Temas intercambiables en caliente (sin reiniciar): Claro (Aero), Oscuro, Noche OLED y Windows XP.
/// Carga <c>res://assets/themes/theme_wlm_&lt;id&gt;.tres</c> (editables en el editor de Godot) y, si no existen,
/// los genera en memoria con <see cref="WlmThemeFactory"/>. Aplicar un tema es asignar el <see cref="Theme"/> a la raíz:
/// Godot propaga el cambio y cada vista se repinta en <c>NotificationThemeChanged</c>.
/// </summary>
public static class ThemeManager
{
    public const string ThemeDirectory = "res://assets/themes";

    public static IReadOnlyList<string> SupportedThemes => WorkspaceStateManager.SupportedThemes;

    public static string Current { get; private set; } = WorkspaceStateManager.DefaultTheme;

    public static event Action<string>? ThemeChanged;

    public static string PathFor(string id) => $"{ThemeDirectory}/theme_wlm_{id}.tres";

    public static Theme Load(string id)
    {
        string path = PathFor(id);
        if (ResourceLoader.Exists(path) && ResourceLoader.Load(path) is Theme theme)
        {
            return theme;
        }

        return WlmThemeFactory.Build(WlmPalette.ById(id));
    }

    public static void Apply(Control root, string id)
    {
        ArgumentNullException.ThrowIfNull(root);
        string target = SupportedThemes.Contains(id) ? id : WorkspaceStateManager.DefaultTheme;
        root.Theme = Load(target);
        RenderingServer.SetDefaultClearColor(WlmPalette.ById(target).Background);
        Current = target;
        ThemeChanged?.Invoke(target);
    }

    /// <summary>Regenera los .tres a partir de las paletas (argumento <c>--export-themes</c>).</summary>
    public static IReadOnlyList<string> ExportAll()
    {
        var written = new List<string>();
        DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(ThemeDirectory));
        foreach (WlmPalette palette in WlmPalette.All)
        {
            string path = PathFor(palette.Id);
            Error error = ResourceSaver.Save(WlmThemeFactory.Build(palette), path);
            if (error == Error.Ok)
            {
                written.Add(path);
            }
            else
            {
                GD.PushError($"No se pudo guardar {path}: {error}");
            }
        }

        return written;
    }
}
