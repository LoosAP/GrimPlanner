using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Army;

/// <summary>One unit in an army list.</summary>
public sealed class ListUnit
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Selection entry id of the datasheet in the game data (empty in a damaged saved list).</summary>
    public string DatasheetId { get; set; } = string.Empty;
    /// <summary>The datasheet's name when it was added, shown if the data no longer has it.</summary>
    public string Name { get; set; } = string.Empty;
    public int Models { get; set; } = 1;
    /// <summary>Wargear group id → chosen option id.</summary>
    public Dictionary<string, string> Wargear { get; set; } = new();
    /// <summary>Library model the unit is represented by (named characters included).</summary>
    public string? ModelId { get; set; }
    /// <summary>A saved build that shows the unit's loadout.</summary>
    public Guid? BuildId { get; set; }
    public string? Notes { get; set; }
    /// <summary>How far the unit's models are; null follows the linked library model.</summary>
    public CollectionStatus? Status { get; set; }
}

/// <summary>An army list for one catalogue of a game system.</summary>
public sealed class ArmyList
{
    public const int MaxUnits = 500;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string SystemId { get; set; } = string.Empty;
    public string SystemName { get; set; } = string.Empty;
    public string CatalogueId { get; set; } = string.Empty;
    public string CatalogueName { get; set; } = string.Empty;
    public int PointsLimit { get; set; } = 2000;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public List<ListUnit> Units { get; init; } = new();

    public void Touch() => ModifiedUtc = DateTime.UtcNow;

    /// <summary>Adds a unit at its smallest size with every wargear group at its default.</summary>
    public ListUnit Add(Datasheet sheet)
    {
        var unit = new ListUnit { DatasheetId = sheet.Id, Name = sheet.Name, Models = sheet.MinModels };
        foreach (var group in sheet.Wargear)
        {
            if (group.DefaultOptionId is { } chosen && group.Options.Any(o => o.Id == chosen))
            {
                unit.Wargear[group.Id] = chosen;
            }
            else if (group.Min > 0 && group.Options.Count > 0)
            {
                unit.Wargear[group.Id] = group.Options[0].Id;
            }
        }
        Units.Add(unit);
        Touch();
        return unit;
    }
}

/// <summary>A problem with a list. Lists are never blocked; the app shows these next to the units.</summary>
/// <param name="Code">over_limit, unknown_unit, size, too_many, too_few, loadout_extra, loadout_missing.</param>
public sealed record ListWarning(Guid? UnitId, string Code, IReadOnlyList<object> Args);

public sealed record ListReport(int Points, IReadOnlyDictionary<Guid, int> UnitPoints, IReadOnlyList<ListWarning> Warnings);

/// <summary>Points and warnings for a list: limit, unit sizes, how often units are taken, and built loadouts.</summary>
public static class ArmyCheck
{
    public static int PointsOf(ListUnit unit, Datasheet sheet)
    {
        var points = sheet.PointsFor(unit.Models);
        foreach (var (groupId, optionId) in unit.Wargear)
        {
            points += sheet.Wargear.FirstOrDefault(g => g.Id == groupId)?.Options.FirstOrDefault(o => o.Id == optionId)?.Points ?? 0;
        }
        return points;
    }

    /// <param name="buildOf">A saved build by id, or null when it is gone.</param>
    public static ListReport Check(ArmyList list, ArmyData? data, Func<Guid, Build?>? buildOf = null)
    {
        var warnings = new List<ListWarning>();
        var unitPoints = new Dictionary<Guid, int>();
        var total = 0;
        foreach (var unit in list.Units)
        {
            var sheet = data?.Find(unit.DatasheetId);
            if (sheet is null)
            {
                warnings.Add(new ListWarning(unit.Id, "unknown_unit", new object[] { unit.Name }));
                continue;
            }
            var points = PointsOf(unit, sheet);
            unitPoints[unit.Id] = points;
            total += points;
            if (unit.Models < sheet.MinModels || unit.Models > sheet.MaxModels || !sheet.Sizes.Contains(unit.Models))
            {
                warnings.Add(new ListWarning(unit.Id, "size", new object[] { sheet.Name, unit.Models, string.Join(", ", sheet.Sizes) }));
            }
            if (unit.BuildId is { } buildId && buildOf?.Invoke(buildId) is { } build)
            {
                warnings.AddRange(Loadout(unit, sheet, build));
            }
        }
        // how often each datasheet is taken (one list = one force here, so force and roster limits match)
        if (data is not null)
        {
            foreach (var group in list.Units.GroupBy(u => u.DatasheetId))
            {
                if (data.Find(group.Key) is not { } sheet)
                {
                    continue;
                }
                var count = group.Count();
                foreach (var limit in sheet.Limits)
                {
                    if (limit.Type == "max" && count > limit.Value)
                    {
                        warnings.Add(new ListWarning(group.First().Id, "too_many", new object[] { sheet.Name, count, limit.Value }));
                    }
                    else if (limit.Type == "min" && count < limit.Value)
                    {
                        warnings.Add(new ListWarning(group.First().Id, "too_few", new object[] { sheet.Name, count, limit.Value }));
                    }
                }
            }
        }
        if (list.PointsLimit > 0 && total > list.PointsLimit)
        {
            warnings.Insert(0, new ListWarning(null, "over_limit", new object[] { total, list.PointsLimit }));
        }
        return new ListReport(total, unitPoints, warnings);
    }

    /// <summary>
    /// Compares the weapons named in the build's parts with the wargear chosen in the list. Names
    /// are matched by weapon words ("plasma", "fist", "sword"), so this is a hint, not a ruling.
    /// </summary>
    public static IEnumerable<ListWarning> Loadout(ListUnit unit, Datasheet sheet, Build build)
    {
        var built = build.Nodes
            .SelectMany(n => TextTokens.Split(n.Name + " " + Path.GetFileNameWithoutExtension(n.FilePath)))
            .Where(IsLoadoutWord)
            .ToHashSet(StringComparer.Ordinal);
        var chosen = unit.Wargear
            .Select(kv => sheet.Wargear.FirstOrDefault(g => g.Id == kv.Key)?.Options.FirstOrDefault(o => o.Id == kv.Value)?.Name)
            .Where(n => n is not null)
            .SelectMany(n => TextTokens.Split(n!))
            .Where(IsLoadoutWord)
            .ToHashSet(StringComparer.Ordinal);
        if (chosen.Count == 0 && built.Count == 0)
        {
            yield break;
        }
        foreach (var word in built.Where(w => !chosen.Any(c => SameWeapon(c, w))).OrderBy(w => w, StringComparer.Ordinal))
        {
            yield return new ListWarning(unit.Id, "loadout_extra", new object[] { sheet.Name, word });
        }
        foreach (var word in chosen.Where(c => !built.Any(w => SameWeapon(c, w))).OrderBy(w => w, StringComparer.Ordinal))
        {
            yield return new ListWarning(unit.Id, "loadout_missing", new object[] { sheet.Name, word });
        }
    }

    /// <summary>A weapon word of the library classifier, or a hand weapon it counts as an arm, but not a general one.</summary>
    private static bool IsLoadoutWord(string word) =>
        (PartClassifier.WeaponWords.Contains(word) || HandWeaponWords.Contains(word)) && !GenericWeaponWords.Contains(word);

    /// <summary>Wargear the classifier files under arms ("left arm with power fist" is an arm), but a list names.</summary>
    private static readonly HashSet<string> HandWeaponWords = new(StringComparer.Ordinal)
    {
        "fist", "fists", "gauntlet", "gauntlets", "shield", "shields",
    };

    /// <summary>Words too general to tell weapons apart ("power" sword vs "power" fist).</summary>
    private static readonly HashSet<string> GenericWeaponWords = new(StringComparer.Ordinal)
    {
        "power", "storm", "weapon", "weapons", "gun", "guns", "charge", "combi", "bolt",
    };

    /// <summary>"pistol" and "pistols", "sword" and "chainsword" count as the same weapon.</summary>
    private static bool SameWeapon(string a, string b) =>
        a == b || a.TrimEnd('s') == b.TrimEnd('s') || (a.Length >= 4 && b.Contains(a, StringComparison.Ordinal)) || (b.Length >= 4 && a.Contains(b, StringComparison.Ordinal));
}
