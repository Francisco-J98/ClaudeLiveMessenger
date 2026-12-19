using Godot;

namespace ClaudeLiveMessenger.GodotAdapters;

/// <summary>
/// Único punto de contacto entre las rutas virtuales de Godot y el código .NET puro.
/// <c>user://</c> apunta a la carpeta de datos del usuario (fuera de cualquier repositorio):
/// Windows <c>%APPDATA%\Godot\app_userdata\Claude Live Messenger</c>,
/// Linux <c>~/.local/share/godot/app_userdata/Claude Live Messenger</c>.
/// </summary>
public static class GodotPaths
{
    /// <summary>Ruta absoluta de <c>user://</c>.</summary>
    public static string UserDataDirectory => ProjectSettings.GlobalizePath("user://");

    /// <summary>Ruta absoluta de un archivo dentro de <c>user://</c>.</summary>
    public static string UserFile(string fileName) => ProjectSettings.GlobalizePath("user://" + fileName);

    /// <summary>
    /// Lee un recurso empaquetado (<c>res://</c>). En un ejecutable exportado los recursos viven dentro del .pck,
    /// por eso se usa <see cref="Godot.FileAccess"/> y no System.IO.
    /// </summary>
    public static byte[] ReadResourceBytes(string resourcePath) => Godot.FileAccess.GetFileAsBytes(resourcePath);
}
