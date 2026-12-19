using Godot;

namespace ClaudeLiveMessenger.Core;

/// <summary>
/// Idiomas de la interfaz. Las traducciones vienen de <c>res://localization/translations.csv</c>
/// (Godot las importa como <c>translations.&lt;idioma&gt;.translation</c> y <c>project.godot</c> las registra).
/// Los controles usan claves como texto, así que Godot los retraduce solos al cambiar de idioma;
/// los textos compuestos se regeneran con <c>NotificationTranslationChanged</c>.
/// </summary>
public static class LocalizationManager
{
    public static readonly IReadOnlyList<string> SupportedLocales = WorkspaceStateManager.SupportedLocales;

    public static string Current => TranslationServer.GetLocale();

    public static void Apply(string locale)
    {
        string target = SupportedLocales.Contains(locale) ? locale : WorkspaceStateManager.DefaultLocale;
        TranslationServer.SetLocale(target);
    }

    /// <summary>Traduce una clave y aplica <see cref="string.Format(IFormatProvider, string, object[])"/>.</summary>
    public static string Format(string key, params object[] arguments) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, TranslationServer.Translate(key), arguments);
}
