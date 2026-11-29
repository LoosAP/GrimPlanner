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

    /// <summary>Downloaded and imported game data (BattleScribe .gst/.cat files), one folder per source.</summary>
    public static string GameDataFolder => System.IO.Path.Combine(UserData, "gamedata");

    /// <summary>Images the user imported as decals (copied here, referenced by file name).</summary>
    public static string DecalFolder => System.IO.Path.Combine(UserData, "decals");

    /// <summary>Optional folder-to-tags rules replacing the built-in ones (docs/library-conventions.md).</summary>
    public static string LayoutFile => System.IO.Path.Combine(UserData, "layout.json");

    /// <summary>The library models of the last scan with their file fingerprints, to tell a moved model from a deleted one.</summary>
    public static string KnownModelsFile => System.IO.Path.Combine(UserData, "known-models.json");
}
