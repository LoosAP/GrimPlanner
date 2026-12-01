using System.Text.Json;
using System.Text.Json.Serialization;
using GrimPlanner.Core.Army;

namespace GrimPlanner.Core.Settings;

/// <summary>How detailed 3D previews are. Auto picks Full on dedicated GPUs and Reduced otherwise.</summary>
public enum PreviewQuality
{
    Auto,
    Reduced,
    Full,
}

/// <summary>User settings, stored as JSON in the app's user data folder.</summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public List<string> LibraryRoots { get; set; } = new();
    public PreviewQuality Quality { get; set; } = PreviewQuality.Auto;
    /// <summary>Triangle budget of a reduced preview mesh.</summary>
    public int ReducedTriangles { get; set; } = 120_000;
    /// <summary>Triangle budget used when rendering thumbnails (always reduced: they are tiny).</summary>
    public int ThumbnailTriangles { get; set; } = 40_000;
    public int ThumbnailSize { get; set; } = 160;
    /// <summary>Files bigger than this get no rendered thumbnail (reading them takes seconds).</summary>
    public int ThumbnailMaxFileMegabytes { get; set; } = 300;
    /// <summary>UI language code ("en", "hu").</summary>
    public string Language { get; set; } = "en";
    /// <summary>Thumbnail cache limit in megabytes; oldest files are removed first.</summary>
    public int ThumbnailCacheMegabytes { get; set; } = 512;
    /// <summary>The Builder (assembly) feature; switched off it disappears from the interface.</summary>
    public bool BuilderEnabled { get; set; } = true;
    /// <summary>Painting inside the builder (schemes, regions, brush, decals); needs the builder.</summary>
    public bool PaintingEnabled { get; set; } = true;
    /// <summary>The army tab (lists, points, datasheets); switched off it disappears.</summary>
    public bool ArmyEnabled { get; set; } = true;
    /// <summary>Where Warhammer 40,000 game data is downloaded from (a zip of .gst/.cat files); empty = the default source.</summary>
    public string GameDataUrl { get; set; } = string.Empty;
    /// <summary>Army lists for Epic Armageddon; switched off, its lists and data are hidden.</summary>
    public bool EpicArmageddonEnabled { get; set; } = true;
    /// <summary>Where Epic Armageddon game data is downloaded from; empty = the default source.</summary>
    public string EpicArmageddonDataUrl { get; set; } = string.Empty;
    /// <summary>Army lists for Legions Imperialis; switched off, its lists and data are hidden.</summary>
    public bool LegionsImperialisEnabled { get; set; } = true;
    /// <summary>Where Legions Imperialis game data is downloaded from; empty = the default source.</summary>
    public string LegionsImperialisDataUrl { get; set; } = string.Empty;
    /// <summary>Collection status per model and unit, and what an army still needs.</summary>
    public bool CollectionEnabled { get; set; } = true;
    /// <summary>The paints on the user's shelf and shopping lists from painting guides.</summary>
    public bool InventoryEnabled { get; set; } = true;
    /// <summary>Saving a picture of a build from the builder.</summary>
    public bool RendersEnabled { get; set; } = true;
    /// <summary>Exporting a build assembled, as it stands in the builder, into one STL file.</summary>
    public bool AssembledExportEnabled { get; set; } = true;
    /// <summary>Exporting army lists as text, PDF and BattleScribe rosters.</summary>
    public bool ListExportEnabled { get; set; } = true;
    /// <summary>Joints taught in the builder (Teach): an added part goes where it was taught on another.</summary>
    public bool LearnedJointsEnabled { get; set; } = true;
    /// <summary>Printer plate size for the laid-out STL export, in millimetres.</summary>
    public int PlateWidthMm { get; set; } = 256;
    public int PlateDepthMm { get; set; } = 256;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Whether army lists for a game are on (Warhammer 40,000 goes with the army tab itself).</summary>
    public bool GameSystemEnabled(GameSystem system) => system.Key switch
    {
        GameSystems.EpicArmageddonKey => EpicArmageddonEnabled,
        GameSystems.LegionsImperialisKey => LegionsImperialisEnabled,
        _ => true,
    };

    /// <summary>The source address the user set for a game's data; empty = its default source.</summary>
    public string GameDataUrlFor(GameSystem system) => system.Key switch
    {
        GameSystems.EpicArmageddonKey => EpicArmageddonDataUrl,
        GameSystems.LegionsImperialisKey => LegionsImperialisDataUrl,
        _ => GameDataUrl,
    };

    public void SetGameDataUrl(GameSystem system, string url)
    {
        switch (system.Key)
        {
            case GameSystems.EpicArmageddonKey:
                EpicArmageddonDataUrl = url;
                break;
            case GameSystems.LegionsImperialisKey:
                LegionsImperialisDataUrl = url;
                break;
            default:
                GameDataUrl = url;
                break;
        }
    }

    /// <summary>Reads settings; a missing, empty or broken file gives the defaults.</summary>
    public static AppSettings FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AppSettings();
        }
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
            settings.Normalize();
            return settings;
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public static AppSettings Load(string path)
    {
        try
        {
            return FromJson(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Keeps values in sensible ranges after loading a hand-edited file.</summary>
    public void Normalize()
    {
        LibraryRoots ??= new();
        Language ??= "en";
        GameDataUrl ??= string.Empty;
        EpicArmageddonDataUrl ??= string.Empty;
        LegionsImperialisDataUrl ??= string.Empty;
        LibraryRoots = LibraryRoots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ReducedTriangles = Math.Clamp(ReducedTriangles, 5_000, 5_000_000);
        ThumbnailTriangles = Math.Clamp(ThumbnailTriangles, 2_000, 500_000);
        ThumbnailSize = Math.Clamp(ThumbnailSize, 64, 512);
        ThumbnailMaxFileMegabytes = Math.Clamp(ThumbnailMaxFileMegabytes, 1, 100_000);
        ThumbnailCacheMegabytes = Math.Clamp(ThumbnailCacheMegabytes, 32, 100_000);
        PlateWidthMm = Math.Clamp(PlateWidthMm, 50, 2000);
        PlateDepthMm = Math.Clamp(PlateDepthMm, 50, 2000);
        if (Language is not ("en" or "hu"))
        {
            Language = "en";
        }
        Version = CurrentVersion;
    }
}
