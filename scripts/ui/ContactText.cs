using ClaudeLiveMessenger.Utilities;
using Godot;

namespace ClaudeLiveMessenger.UI;

/// <summary>
/// Textos visibles de un contacto IA. Los contactos de serie tienen claves en translations.csv
/// (<c>CONTACT_&lt;ID&gt;_NAME</c> y <c>CONTACT_&lt;ID&gt;_STATUS</c>); los que añada el usuario en
/// system_prompts.json no las tienen y se muestran tal cual están escritos.
/// </summary>
internal static class ContactText
{
    /// <summary>Clave de traducción si existe; si no, el texto literal del JSON.</summary>
    public static string NameSource(AiContactDefinition contact) => KeyOr(contact.Id, "NAME", contact.DisplayName);

    /// <summary>Clave de traducción si existe; si no, el texto literal del JSON.</summary>
    public static string StatusSource(AiContactDefinition contact) => KeyOr(contact.Id, "STATUS", contact.StatusMessage);

    /// <summary>Nombre ya traducido al idioma actual (para textos compuestos, como cabeceras de mensajes).</summary>
    public static string TranslatedName(AiContactDefinition contact) => TranslationServer.Translate(NameSource(contact)).ToString();

    private static string KeyOr(string id, string suffix, string fallback)
    {
        string key = $"CONTACT_{id.ToUpperInvariant().Replace('-', '_')}_{suffix}";
        return TranslationServer.Translate(key).ToString() == key ? fallback : key;
    }
}
