using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Army;

/// <summary>
/// A game GrimPlanner keeps army lists for: where its BattleScribe data comes from by default, the
/// folder (under the app's game data folder) a download goes to, and the scale of its miniatures.
/// </summary>
/// <param name="Key">Stable key in settings ("wh40k", "epic-armageddon", "legions-imperialis").</param>
/// <param name="DataFolder">Folder name under the game data folder that a download replaces.</param>
/// <param name="Scale">Value of the models' "scale" tag that fits ("" for normal scale, "epic").</param>
/// <param name="SystemIds">Ids of the data's game system (.gst) files.</param>
/// <param name="SystemNames">Full names of its game system files, for a file whose id is not known (matched whole, so "Warhammer 40,000: Kill Team" is not 40k).</param>
public sealed record GameSystem(
    string Key,
    string Name,
    string DefaultSourceUrl,
    string DataFolder,
    string Scale,
    IReadOnlyList<string> SystemIds,
    IReadOnlyList<string> SystemNames,
    string CreditName,
    string CreditUrl);

/// <summary>
/// The games army lists can be built for. Each one's data lives in its own folder; imported data
/// (any game) lives in the shared "imported" folder and is told apart by its game system id.
/// </summary>
public static class GameSystems
{
    /// <summary>The "scale" tag value of normal-scale models: none.</summary>
    public const string NormalScale = "";
    /// <summary>The "scale" tag value of 6–8 mm models (Epic, Legions Imperialis).</summary>
    public const string EpicScale = "epic";

    public const string Warhammer40kKey = "wh40k";
    public const string EpicArmageddonKey = "epic-armageddon";
    public const string LegionsImperialisKey = "legions-imperialis";

    /// <summary>The community 40kdc-data export for Warhammer 40,000 (11th edition), CC BY 4.0.</summary>
    public const string Warhammer40kSourceUrl = "https://github.com/wn-mitch/40kdc-data/releases/download/bsdata-latest/wh40k-11e-40kdc-battlescribe.zip";

    /// <summary>
    /// Warhammer 40,000. Its data folder is "downloaded", where it was before other games came, so
    /// existing data and lists keep working without a move.
    /// </summary>
    public static readonly GameSystem Warhammer40k = new(
        Warhammer40kKey, "Warhammer 40,000", Warhammer40kSourceUrl, "downloaded", NormalScale,
        new[] { "sys-352e-adc2-7639-d610" }, new[] { "Warhammer 40,000", "Warhammer 40,000 10th Edition", "Warhammer 40,000 11th Edition" },
        "Powered by 40kdc-data", "https://40kdc.alpacasoft.dev");

    /// <summary>Epic Armageddon (6 mm), from the community BattleScribe repository.</summary>
    public static readonly GameSystem EpicArmageddon = new(
        EpicArmageddonKey, "Epic Armageddon", "https://github.com/gwitecki/wh40k-epic-armageddon/archive/refs/heads/master.zip", "epic-armageddon", EpicScale,
        new[] { "8f10-ee06-8dc1-beb6" }, new[] { "Epic Armageddon" },
        "wh40k-epic-armageddon", "https://github.com/gwitecki/wh40k-epic-armageddon");

    /// <summary>Horus Heresy: Legions Imperialis (8 mm), from the community BattleScribe repository.</summary>
    public static readonly GameSystem LegionsImperialis = new(
        LegionsImperialisKey, "Legions Imperialis", "https://github.com/Blackjack-AoD/Horus-Heresy-Legions-Imperialis/archive/refs/heads/main.zip", "legions-imperialis", EpicScale,
        new[] { "sys-9498-516a-178a-3f4f" }, new[] { "Horus Heresy: Legions Imperialis", "Legions Imperialis" },
        "Horus-Heresy-Legions-Imperialis", "https://github.com/Blackjack-AoD/Horus-Heresy-Legions-Imperialis");

    public static IReadOnlyList<GameSystem> All { get; } = new[] { Warhammer40k, EpicArmageddon, LegionsImperialis };

    public static GameSystem? ByKey(string? key) => All.FirstOrDefault(s => s.Key == key);

    /// <summary>The known game a game system file is (by id, then by its whole name); null for a game GrimPlanner doesn't know.</summary>
    public static GameSystem? For(string? systemId, string? systemName)
    {
        if (!string.IsNullOrEmpty(systemId) && All.FirstOrDefault(s => s.SystemIds.Contains(systemId, StringComparer.Ordinal)) is { } byId)
        {
            return byId;
        }
        return string.IsNullOrWhiteSpace(systemName)
            ? null
            : All.FirstOrDefault(s => s.SystemNames.Contains(systemName.Trim(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The known game of a game data file: a .gst by itself, a catalogue by the .gst it belongs to.</summary>
    public static GameSystem? For(GameDataFile file, IReadOnlyList<GameDataFile> files)
    {
        if (file.IsGameSystem)
        {
            return For(file.Id, file.Name);
        }
        var system = files.FirstOrDefault(f => f.IsGameSystem && f.Id == file.GameSystemId);
        return For(file.GameSystemId, system?.Name);
    }

    /// <summary>
    /// The game of a saved list, by the game system it records. Lists saved before v0.7 may record
    /// none (they were saved before their data was read): those were Warhammer 40,000 lists.
    /// </summary>
    public static GameSystem? Of(ArmyList list) =>
        string.IsNullOrEmpty(list.SystemId) && string.IsNullOrEmpty(list.SystemName) ? Warhammer40k : For(list.SystemId, list.SystemName);

    /// <summary>The model scale a list's units are built at.</summary>
    public static string ScaleOf(ArmyList list) => Of(list)?.Scale ?? NormalScale;

    /// <summary>A model's scale: its "scale" tag, or normal scale without one.</summary>
    public static string ScaleOf(ModelEntry model) => model.Tag(TagKeys.Scale) is { Length: > 0 } scale ? scale : NormalScale;

    /// <summary>
    /// The library models that can stand for a unit of a list at this scale: a 40k list never offers
    /// Epic models, and an Epic or Legions Imperialis list offers only Epic ones.
    /// </summary>
    public static IEnumerable<ModelEntry> ModelsAtScale(IEnumerable<ModelEntry> models, string scale) =>
        models.Where(m => string.Equals(ScaleOf(m), scale, StringComparison.OrdinalIgnoreCase));
}
