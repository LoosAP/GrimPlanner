using Godot;

namespace GrimPlanner.App.Services;

/// <summary>Where the app keeps its own files (never inside the user's library).</summary>
public static class AppPaths
{
    /// <summary>%APPDATA%\GrimPlanner on Windows, ~/.local/share/GrimPlanner on Linux, ~/Library/Application Support/GrimPlanner on macOS.</summary>
    public static string UserData => ProjectSettings.GlobalizePath("user://");

    public static string SettingsFile => System.IO.Path.Combine(UserData, "settings.json");

    public static string ThumbnailFolder => System.IO.Path.Combine(UserData, "cache", "thumbnails");

    /// <summary>Sockets per part and saved builds (SQLite).</summary>
    public static string KitbashDatabase => System.IO.Path.Combine(UserData, "kitbash.db");

    /// <summary>Images the user imported as decals (copied here, referenced by file name).</summary>
    public static string DecalFolder => System.IO.Path.Combine(UserData, "decals");

    /// <summary>Optional folder-to-tags rules replacing the built-in ones (docs/library-conventions.md).</summary>
    public static string LayoutFile => System.IO.Path.Combine(UserData, "layout.json");
}
