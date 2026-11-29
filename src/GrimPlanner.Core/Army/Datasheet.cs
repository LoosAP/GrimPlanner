namespace GrimPlanner.Core.Army;

/// <summary>A stat line or weapon line: a name and its characteristics in file order.</summary>
public sealed record StatLine(string Name, IReadOnlyList<(string Name, string Value)> Values);

/// <summary>An ability with the data source's own description.</summary>
public sealed record Ability(string Name, string Text);

/// <summary>One choice in a wargear group.</summary>
/// <param name="Id">Stable key of the choice in saved lists (the link's id, or the entry's).</param>
/// <param name="EntryPath">The data's id as a roster records it: the entry's id, or "link::entry" when offered through a link.</param>
public sealed record WargearOption(string Id, string Name, int Points, string EntryPath = "");

/// <summary>A wargear choice of the unit (e.g. the sergeant's weapons), with its options.</summary>
/// <param name="GroupPath">The group's data id as a roster records it ("" for a single optional item).</param>
public sealed record WargearGroup(string Id, string Name, string Owner, int Min, int Max, string? DefaultOptionId, IReadOnlyList<WargearOption> Options, string GroupPath = "");

/// <summary>A limit on how often a unit may be taken ("force": per detachment, "roster": per army).</summary>
public sealed record UnitLimit(string Scope, string Type, int Value);

/// <summary>A model type inside a unit, with how many of it the unit may have.</summary>
/// <param name="EntryPath">The model entry's data id as a roster records it.</param>
public sealed record ModelLine(string Name, int Min, int Max, string EntryPath = "");

/// <summary>
/// What the list builder needs about one unit from the game data: points by unit size, sizes,
/// categories, stat lines, weapons, abilities, wargear choices and how often it may be taken.
/// </summary>
public sealed record Datasheet
{
    /// <summary>Id of the unit's selection entry in the data.</summary>
    public required string Id { get; init; }
    /// <summary>Id of the catalogue link that offers it (a roster records both).</summary>
    public required string LinkId { get; init; }
    public required string Name { get; init; }
    /// <summary>"unit" or "model" (a single-model unit such as a character).</summary>
    public required string Kind { get; init; }
    public int BasePoints { get; init; }
    /// <summary>Points by unit size: at this many models or more, the unit costs this much.</summary>
    public IReadOnlyList<(int Models, int Points)> PointSteps { get; init; } = Array.Empty<(int, int)>();
    public int MinModels { get; init; } = 1;
    public int MaxModels { get; init; } = 1;
    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ModelLine> Models { get; init; } = Array.Empty<ModelLine>();
    public IReadOnlyList<StatLine> Stats { get; init; } = Array.Empty<StatLine>();
    public IReadOnlyList<StatLine> Weapons { get; init; } = Array.Empty<StatLine>();
    public IReadOnlyList<Ability> Abilities { get; init; } = Array.Empty<Ability>();
    public IReadOnlyList<WargearGroup> Wargear { get; init; } = Array.Empty<WargearGroup>();
    public IReadOnlyList<UnitLimit> Limits { get; init; } = Array.Empty<UnitLimit>();

    /// <summary>
    /// Unit sizes the points table knows (5 or 10 Intercessors), or every size from min to max. Data
    /// writes a price change either at the new size ("10 models or more") or one above the old size
    /// ("more than 10"); in the second form the size it stands for is the top of its band (20 Necron
    /// Warriors, not 11).
    /// </summary>
    public IReadOnlyList<int> Sizes
    {
        get
        {
            var steps = PointSteps.Select(s => s.Models).Where(m => m > MinModels && m <= MaxModels).Distinct().OrderBy(m => m).ToList();
            if (steps.Count == 0)
            {
                // at most 201 sizes, whatever a datasheet says
                return Enumerable.Range(MinModels, Math.Clamp(MaxModels - MinModels + 1, 1, 201)).ToList();
            }
            var sizes = new List<int> { MinModels };
            for (var i = 0; i < steps.Count; i++)
            {
                var size = steps[i] == sizes[^1] + 1
                    ? (i + 1 < steps.Count ? steps[i + 1] - 1 : MaxModels)
                    : steps[i];
                if (size > sizes[^1] && size <= MaxModels)
                {
                    sizes.Add(size);
                }
            }
            return sizes;
        }
    }

    /// <summary>Points for a unit of this size, without wargear.</summary>
    public int PointsFor(int models)
    {
        var points = BasePoints;
        foreach (var (atLeast, cost) in PointSteps.OrderBy(s => s.Models))
        {
            if (models >= atLeast)
            {
                points = cost;
            }
        }
        return points;
    }
}

/// <summary>A catalogue resolved into datasheets, with the army's default points limit.</summary>
public sealed record ArmyData(string SystemId, string SystemName, string CatalogueId, string CatalogueName, int DefaultPointsLimit, IReadOnlyList<Datasheet> Datasheets)
{
    /// <summary>Id of the "pts" cost type (a roster records costs by it).</summary>
    public string PointsTypeId { get; init; } = "pts";
    /// <summary>The game system's force entry (a roster's force refers to it).</summary>
    public string ForceEntryId { get; init; } = string.Empty;
    public string ForceName { get; init; } = "Army";
    public int SystemRevision { get; init; }
    public int CatalogueRevision { get; init; }

    public Datasheet? Find(string id) => Datasheets.FirstOrDefault(d => d.Id == id);
}
