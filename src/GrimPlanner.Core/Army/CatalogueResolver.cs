using System.Globalization;
using System.Xml.Linq;

namespace GrimPlanner.Core.Army;

/// <summary>
/// Turns a BattleScribe catalogue (with the catalogues it links to and its game system) into
/// datasheets. Only what a list builder needs is read: units offered at the root, their points at
/// every unit size (points modifiers are evaluated where their conditions are about the unit's size or
/// the army's catalogue), sizes, categories, stat lines, weapons, abilities, wargear groups and how often
/// they may be taken. Conditions about the rest of the roster are not evaluated; list checks warn
/// instead of enforcing.
/// </summary>
public static class CatalogueResolver
{
    private const int MaxLinkedCatalogues = 32;
    private const int MaxDepth = 12;
    /// <summary>Entries and groups one unit may visit; real units need a few hundred.</summary>
    private const int MaxVisits = 20_000;
    /// <summary>Largest unit size priced one by one (real units stay far below).</summary>
    private const int MaxPricedModels = 200;
    private const int MaxConditionDepth = 16;
    /// <summary>Conditions, modifiers and repeats one catalogue may make us evaluate; real armies need under 200,000.</summary>
    private const int MaxConditionChecks = 5_000_000;
    /// <summary>Unit sizes beyond this are a crafted file, not a squad.</summary>
    private const int MaxModelsInUnit = 10_000;

    /// <summary>Work left for one resolve; a catalogue that needs more is refused instead of hanging the app.</summary>
    private sealed class Budget
    {
        private int _left = MaxConditionChecks;

        public void Spend()
        {
            if (--_left < 0)
            {
                throw new FormatException("the catalogue is too complex to read");
            }
        }
    }

    public static ArmyData Resolve(IReadOnlyList<GameDataFile> files, string catalogueId)
    {
        var catalogue = files.FirstOrDefault(f => !f.IsGameSystem && f.Id == catalogueId)
            ?? throw new FormatException($"catalogue {catalogueId} not found");
        // another system's .gst would price everything at 0: the catalogue's own system or nothing
        var system = files.FirstOrDefault(f => f.IsGameSystem && f.Id == catalogue.GameSystemId)
            ?? (catalogue.GameSystemId is null && files.Count(f => f.IsGameSystem) == 1 ? files.First(f => f.IsGameSystem) : null)
            ?? throw new FormatException($"the game system of {catalogue.Name} is missing; import its .gst file too");

        var loaded = new Dictionary<string, XElement>(StringComparer.Ordinal);
        var order = new List<XElement>();
        void LoadCatalogue(string id)
        {
            if (loaded.ContainsKey(id) || loaded.Count >= MaxLinkedCatalogues || files.FirstOrDefault(f => !f.IsGameSystem && f.Id == id) is not { } file)
            {
                return;
            }
            var root = GameDataFiles.Load(file.Path);
            loaded[id] = root;
            order.Add(root);
            foreach (var link in Children(root, "catalogueLinks", "catalogueLink"))
            {
                if (Attr(link, "targetId") is { } target)
                {
                    LoadCatalogue(target);
                }
            }
        }
        LoadCatalogue(catalogue.Id);
        var systemRoot = GameDataFiles.Load(system.Path);
        order.Add(systemRoot);

        var index = new Index(order);
        var pointsType = Children(systemRoot, "costTypes", "costType")
            .FirstOrDefault(c => string.Equals(Attr(c, "name"), "pts", StringComparison.OrdinalIgnoreCase))
            ?? Children(systemRoot, "costTypes", "costType").FirstOrDefault();
        var pointsId = pointsType is null ? null : Attr(pointsType, "id");

        var limit = Children(systemRoot, "forceEntries", "forceEntry")
            .SelectMany(f => Children(f, "constraints", "constraint"))
            .Where(c => Attr(c, "field") == pointsId && Attr(c, "type") == "max")
            .Select(c => Int(Attr(c, "value")))
            .FirstOrDefault(v => v > 0);

        var primary = PrimaryCatalogues(loaded, catalogue.Id);
        var budget = new Budget();
        var datasheets = new List<Datasheet>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (link, entry) in RootEntries(loaded, catalogue.Id, index))
        {
            var id = Attr(entry, "id");
            if (id is null || !seen.Add(id))
            {
                continue;
            }
            datasheets.Add(Sheet(link, entry, index, pointsId, primary, budget));
        }
        var force = Children(systemRoot, "forceEntries", "forceEntry").FirstOrDefault();
        return new ArmyData(system.Id, system.Name, catalogue.Id, catalogue.Name, limit > 0 ? limit : 2000,
            datasheets.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList())
        {
            PointsTypeId = pointsId ?? "pts",
            ForceEntryId = force is null ? string.Empty : Attr(force, "id") ?? string.Empty,
            ForceName = force is null ? "Army" : Attr(force, "name") ?? "Army",
            SystemRevision = system.Revision,
            CatalogueRevision = catalogue.Revision,
        };
    }

    /// <summary>All ids of entries, groups, profiles and rules, first file wins.</summary>
    private sealed class Index
    {
        private readonly Dictionary<string, XElement> _byId = new(StringComparer.Ordinal);

        public Index(IEnumerable<XElement> roots)
        {
            foreach (var root in roots)
            {
                foreach (var element in root.Descendants())
                {
                    if (element.Name.LocalName is "selectionEntry" or "selectionEntryGroup" or "profile" or "rule"
                        && Attr(element, "id") is { } id)
                    {
                        _byId.TryAdd(id, element);
                    }
                }
            }
        }

        public XElement? Get(string? id) => id is not null && _byId.TryGetValue(id, out var element) ? element : null;
    }

    /// <summary>
    /// What "the primary catalogue is X" is true for: the army's catalogue and the catalogues whose root
    /// entries it imports (an Ultramarines army is also a Space Marines army).
    /// </summary>
    private static IReadOnlySet<string> PrimaryCatalogues(Dictionary<string, XElement> loaded, string catalogueId)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue(catalogueId);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!ids.Add(id) || !loaded.TryGetValue(id, out var root))
            {
                continue;
            }
            foreach (var link in Children(root, "catalogueLinks", "catalogueLink"))
            {
                if (Attr(link, "importRootEntries") == "true" && Attr(link, "targetId") is { } target)
                {
                    pending.Enqueue(target);
                }
            }
        }
        return ids;
    }

    /// <summary>Units offered at the catalogue's root, including roots imported from linked catalogues.</summary>
    private static IEnumerable<(XElement? Link, XElement Entry)> RootEntries(Dictionary<string, XElement> loaded, string catalogueId, Index index)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        pending.Enqueue(catalogueId);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!visited.Add(id) || !loaded.TryGetValue(id, out var root))
            {
                continue;
            }
            foreach (var link in Children(root, "entryLinks", "entryLink"))
            {
                if (Attr(link, "hidden") == "true" || Attr(link, "type") != "selectionEntry")
                {
                    continue;
                }
                if (index.Get(Attr(link, "targetId")) is { } target && Attr(target, "type") is "unit" or "model")
                {
                    yield return (link, target);
                }
            }
            foreach (var entry in Children(root, "selectionEntries", "selectionEntry"))
            {
                if (Attr(entry, "hidden") != "true" && Attr(entry, "type") is "unit" or "model")
                {
                    yield return (null, entry);
                }
            }
            foreach (var link in Children(root, "catalogueLinks", "catalogueLink"))
            {
                if (Attr(link, "importRootEntries") == "true" && Attr(link, "targetId") is { } target)
                {
                    pending.Enqueue(target);
                }
            }
        }
    }

    private static Datasheet Sheet(XElement? link, XElement entry, Index index, string? pointsId, IReadOnlySet<string> primary, Budget budget)
    {
        var id = Attr(entry, "id")!;
        var kind = Attr(entry, "type") ?? "unit";
        var categoryIds = Children(entry, "categoryLinks", "categoryLink").Concat(link is null ? Enumerable.Empty<XElement>() : Children(link, "categoryLinks", "categoryLink"))
            .Select(c => Attr(c, "targetId"))
            .Where(c => c is not null)
            .Select(c => c!)
            .ToHashSet(StringComparer.Ordinal);
        // "instance of" conditions name categories or the entry itself (enhancements for Captains only)
        categoryIds.Add(id);
        if (link is not null && Attr(link, "id") is { } linkId)
        {
            categoryIds.Add(linkId);
        }
        var walk = new Walk(index, pointsId, categoryIds, budget);
        walk.Visit(entry, Attr(entry, "name") ?? id, 0, link ?? entry);

        var models = walk.Models;
        var (min, max) = kind == "model" || models.Count == 0
            ? (1, 1)
            : (Math.Max(models.Sum(m => m.Min), 1), Math.Max(models.Sum(m => m.Max), 1));
        if (kind != "model" && walk.ModelGroup is { } group)
        {
            // the group of models has its own bounds ("5 to 10 models" while the lines add up to more)
            min = Math.Max(min, group.Min);
            max = Math.Min(max, Math.Max(group.Max, min));
        }
        // sizes from the file are capped: a crafted "10 to a billion models" must not become a billion entries
        min = Math.Clamp(min, 1, MaxModelsInUnit);
        max = Math.Clamp(max, min, min + MaxPricedModels);
        var prices = Enumerable.Range(min, max - min + 1)
            .Select(n => (Models: n, Points: PriceAt(link, entry, pointsId, n, primary, budget)))
            .ToList();
        var steps = new List<(int, int)>();
        for (var i = 1; i < prices.Count; i++)
        {
            if (prices[i].Points != prices[i - 1].Points)
            {
                steps.Add((prices[i].Models, prices[i].Points));
            }
        }
        var categories = Children(entry, "categoryLinks", "categoryLink").Concat(link is null ? Enumerable.Empty<XElement>() : Children(link, "categoryLinks", "categoryLink"))
            .Select(c => Attr(c, "name"))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var limits = Children(entry, "constraints", "constraint").Concat(link is null ? Enumerable.Empty<XElement>() : Children(link, "constraints", "constraint"))
            .Where(c => Attr(c, "field") == "selections" && Attr(c, "scope") is "force" or "roster" && Attr(c, "type") is "max" or "min")
            .Select(c => new UnitLimit(Attr(c, "scope")!, Attr(c, "type")!, Int(Attr(c, "value"))))
            .Distinct()
            .ToList();

        return new Datasheet
        {
            Id = id,
            LinkId = link is null ? id : Attr(link, "id") ?? id,
            Name = Attr(entry, "name") ?? id,
            Kind = kind,
            BasePoints = prices[0].Points,
            PointSteps = steps,
            MinModels = min,
            MaxModels = max,
            Categories = categories,
            Models = models,
            Stats = walk.Stats.Values.ToList(),
            Weapons = walk.Weapons.Values.ToList(),
            Abilities = walk.Abilities.Values.ToList(),
            Wargear = walk.Groups,
            Limits = limits,
        };
    }

    /// <summary>
    /// The unit's points at a given size: its cost, then its points modifiers in order (set,
    /// increment, decrement; repeats per so many models). A condition counts when it is about the
    /// unit's number of models or about the army's catalogue; any other condition is treated as not met.
    /// </summary>
    private static int PriceAt(XElement? link, XElement entry, string? pointsId, int models, IReadOnlySet<string> primary, Budget budget)
    {
        var price = Cost(link, pointsId) ?? Cost(entry, pointsId) ?? 0;
        if (pointsId is null)
        {
            return price;
        }
        foreach (var holder in new[] { entry, link })
        {
            if (holder is null)
            {
                continue;
            }
            foreach (var modifier in Children(holder, "modifiers", "modifier"))
            {
                budget.Spend();
                if (Attr(modifier, "field") != pointsId || !CostConditions(modifier, "and", models, primary, 0, budget))
                {
                    continue;
                }
                var value = Int(Attr(modifier, "value"));
                var times = Repeats(modifier, models, budget);
                if (times is null)
                {
                    continue;
                }
                price = Attr(modifier, "type") switch
                {
                    "set" => value,
                    "increment" => price + value * times.Value,
                    "decrement" => price - value * times.Value,
                    _ => price,
                };
            }
        }
        return Math.Max(price, 0);
    }

    /// <summary>How often a modifier applies: once, or per so many models; null when it repeats on something else.</summary>
    private static int? Repeats(XElement modifier, int models, Budget budget)
    {
        var repeats = Children(modifier, "repeats", "repeat").ToList();
        if (repeats.Count == 0)
        {
            return 1;
        }
        var total = 0;
        foreach (var repeat in repeats)
        {
            budget.Spend();
            if (Attr(repeat, "field") != "selections" || Attr(repeat, "childId") != "model")
            {
                return null;
            }
            var per = Math.Max(Int(Attr(repeat, "value")), 1);
            var count = Math.Max(Int(Attr(repeat, "repeats")), 1);
            total += models / per * count;
        }
        return total;
    }

    private static bool CostConditions(XElement holder, string combine, int models, IReadOnlySet<string> primary, int depth, Budget budget)
    {
        if (depth > MaxConditionDepth)
        {
            return false;
        }
        var results = new List<bool>();
        foreach (var condition in Children(holder, "conditions", "condition"))
        {
            budget.Spend();
            results.Add(CostCondition(condition, models, primary));
        }
        foreach (var group in Children(holder, "conditionGroups", "conditionGroup"))
        {
            results.Add(CostConditions(group, Attr(group, "type") ?? "and", models, primary, depth + 1, budget));
        }
        if (results.Count == 0)
        {
            return true; // a modifier without conditions always applies
        }
        return combine == "or" ? results.Any(r => r) : results.All(r => r);
    }

    private static bool CostCondition(XElement condition, int models, IReadOnlySet<string> primary)
    {
        var type = Attr(condition, "type");
        var scope = Attr(condition, "scope");
        if (scope == "primary-catalogue" && type is "instanceOf" or "notInstanceOf")
        {
            var has = Attr(condition, "childId") is { } id && primary.Contains(id);
            return type == "instanceOf" ? has : !has;
        }
        if (Attr(condition, "field") != "selections" || Attr(condition, "childId") != "model" || scope is "force" or "roster" or "primary-catalogue")
        {
            return false; // about the rest of the roster: not evaluated
        }
        var value = Int(Attr(condition, "value"));
        return type switch
        {
            "atLeast" => models >= value,
            "greaterThan" => models > value,
            "atMost" => models <= value,
            "lessThan" => models < value,
            "equalTo" => models == value,
            "notEqualTo" => models != value,
            _ => false,
        };
    }

    /// <summary>Walks a unit's entries, groups and links, collecting models, wargear and profiles.</summary>
    private sealed class Walk
    {
        private readonly Index _index;
        private readonly string? _pointsId;
        // each placement (a link, or an element written in place) is walked once per model: a shared
        // group linked from the sergeant and from the trooper is offered to both, but one reached through
        // many paths under the same model is walked once (walking every path is exponential on crafted data)
        private readonly HashSet<(string Owner, XElement Placement)> _visited = new();
        // the entries on the current path: links that lead back into themselves stop here
        private readonly HashSet<XElement> _path = new();
        private int _visits;
        private readonly HashSet<string> _categories;

        private readonly Budget _budget;

        public Walk(Index index, string? pointsId, HashSet<string> categories, Budget budget)
        {
            _budget = budget;
            _index = index;
            _pointsId = pointsId;
            _categories = categories;
        }

        /// <summary>
        /// True when a "hidden" modifier applies because of the unit's own categories (enhancements
        /// are hidden on units that are not characters). Conditions about the rest of the roster are
        /// not evaluated.
        /// </summary>
        private bool HiddenForUnit(XElement? link, XElement entry)
        {
            foreach (var element in new[] { link, entry })
            {
                if (element is null)
                {
                    continue;
                }
                foreach (var modifier in Children(element, "modifiers", "modifier"))
                {
                    _budget.Spend();
                    if (Attr(modifier, "field") == "hidden" && Attr(modifier, "type") == "set" && Attr(modifier, "value") == "true"
                        && Evaluate(modifier, "and", 0) == true)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public List<ModelLine> Models { get; } = new();
        /// <summary>Bounds of the group the unit's models are chosen in, if they come from one.</summary>
        public (int Min, int Max)? ModelGroup { get; private set; }
        public List<WargearGroup> Groups { get; } = new();
        public Dictionary<string, StatLine> Stats { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, StatLine> Weapons { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Ability> Abilities { get; } = new(StringComparer.Ordinal);

        public void Visit(XElement entry, string owner, int depth, XElement placement)
        {
            if (depth > MaxDepth || ++_visits > MaxVisits || !_visited.Add((owner, placement)) || !_path.Add(entry))
            {
                return;
            }
            try
            {
                VisitChildren(entry, owner, depth);
            }
            finally
            {
                _path.Remove(entry);
            }
        }

        private void VisitChildren(XElement entry, string owner, int depth)
        {
            var type = Attr(entry, "type");
            var name = Attr(entry, "name") ?? owner;
            var weaponsOnly = type == "upgrade";
            ReadProfiles(entry, weaponsOnly);
            foreach (var info in Children(entry, "infoLinks", "infoLink"))
            {
                if (_index.Get(Attr(info, "targetId")) is { } target)
                {
                    if (target.Name.LocalName == "rule" && !weaponsOnly)
                    {
                        var text = target.Element(Ns(target, "description"))?.Value ?? string.Empty;
                        Abilities.TryAdd(Attr(target, "name") ?? Attr(info, "name") ?? "?", new Ability(Attr(target, "name") ?? "?", text.Trim()));
                    }
                    else if (target.Name.LocalName == "profile")
                    {
                        ReadProfile(target, weaponsOnly);
                    }
                }
            }
            var modelOwner = type == "model" ? name : owner;
            foreach (var child in ChildEntries(entry))
            {
                var childType = Attr(child.Entry, "type");
                if (childType == "model")
                {
                    var (min, max) = MinMax(child.Link, child.Entry);
                    Models.Add(new ModelLine(Attr(child.Entry, "name") ?? "?", min, Math.Max(max, min), EntryPath(child.Link, child.Entry)));
                }
                else if (childType == "upgrade" && type is "unit" or "model")
                {
                    var (min, max) = MinMax(child.Link, child.Entry);
                    if (min == 0 && max > 0)
                    {
                        // an optional piece of wargear on its own (a toggle)
                        Groups.Add(new WargearGroup(Attr(child.Link ?? child.Entry, "id") ?? "?", Attr(child.Entry, "name") ?? "?", modelOwner, 0, max, null,
                            new[] { Option(child.Link, child.Entry) }));
                    }
                }
                Visit(child.Entry, modelOwner, depth + 1, child.Link ?? child.Entry);
            }
            foreach (var group in ChildGroups(entry))
            {
                if (++_visits > MaxVisits || !_visited.Add((modelOwner, group.Link ?? group.Group)) || _path.Contains(group.Group))
                {
                    continue;
                }
                var options = new List<WargearOption>();
                var groupModels = 0;
                foreach (var option in ChildEntries(group.Group))
                {
                    if (Attr(option.Entry, "type") == "upgrade")
                    {
                        if (HiddenForUnit(option.Link, option.Entry))
                        {
                            continue;
                        }
                        options.Add(Option(option.Link, option.Entry));
                    }
                    else if (Attr(option.Entry, "type") == "model")
                    {
                        var (min, max) = MinMax(option.Link, option.Entry);
                        Models.Add(new ModelLine(Attr(option.Entry, "name") ?? "?", min, Math.Max(max, min), EntryPath(option.Link, option.Entry)));
                        groupModels++;
                    }
                    Visit(option.Entry, modelOwner, depth + 1, option.Link ?? option.Entry);
                }
                if (groupModels > 0 && ModelGroup is null && HasBounds(group.Link, group.Group))
                {
                    ModelGroup = MinMax(group.Link, group.Group);
                }
                if (options.Count > 0)
                {
                    var (min, max) = MinMax(group.Link, group.Group);
                    var defaultId = Attr(group.Group, "defaultSelectionEntryId");
                    Groups.Add(new WargearGroup(Attr(group.Link ?? group.Group, "id") ?? "?", Attr(group.Group, "name") ?? "?", modelOwner, min, Math.Max(max, min), defaultId, options,
                        EntryPath(group.Link, group.Group)));
                }
                // groups inside groups (rare): walked for their models and wargear too
                foreach (var inner in ChildGroups(group.Group))
                {
                    Visit(inner.Group, modelOwner, depth + 1, inner.Link ?? inner.Group);
                }
            }
        }

        /// <summary>
        /// The truth of a modifier's or condition group's conditions when every one of them is about
        /// the unit's own categories; null when any is about something else (then it is not evaluated).
        /// </summary>
        private bool? Evaluate(XElement holder, string combine, int depth)
        {
            if (depth > MaxConditionDepth)
            {
                return null;
            }
            var results = new List<bool>();
            foreach (var condition in Children(holder, "conditions", "condition"))
            {
                _budget.Spend();
                var type = Attr(condition, "type");
                if (type is not ("instanceOf" or "notInstanceOf"))
                {
                    return null;
                }
                var has = Attr(condition, "childId") is { } category && _categories.Contains(category);
                results.Add(type == "instanceOf" ? has : !has);
            }
            foreach (var group in Children(holder, "conditionGroups", "conditionGroup"))
            {
                if (Evaluate(group, Attr(group, "type") ?? "and", depth + 1) is not { } inner)
                {
                    return null;
                }
                results.Add(inner);
            }
            if (results.Count == 0)
            {
                return null;
            }
            return combine == "or" ? results.Any(r => r) : results.All(r => r);
        }

        private WargearOption Option(XElement? link, XElement entry) =>
            new(Attr(link ?? entry, "id") ?? "?", Attr(link ?? entry, "name") ?? Attr(entry, "name") ?? "?", Cost(link, _pointsId) ?? Cost(entry, _pointsId) ?? 0,
                EntryPath(link, entry));

        private void ReadProfiles(XElement entry, bool weaponsOnly)
        {
            foreach (var profile in Children(entry, "profiles", "profile"))
            {
                ReadProfile(profile, weaponsOnly);
            }
        }

        private void ReadProfile(XElement profile, bool weaponsOnly)
        {
            var typeName = Attr(profile, "typeName") ?? string.Empty;
            var name = Attr(profile, "name") ?? "?";
            var values = Children(profile, "characteristics", "characteristic")
                .Select(c => (Attr(c, "name") ?? "?", c.Value.Trim()))
                .ToList();
            if (typeName.Contains("Weapon", StringComparison.OrdinalIgnoreCase))
            {
                Weapons.TryAdd(name, new StatLine(name, values));
            }
            else if (weaponsOnly)
            {
                return;
            }
            else if (string.Equals(typeName, "Unit", StringComparison.OrdinalIgnoreCase))
            {
                Stats.TryAdd(name, new StatLine(name, values));
            }
            else if (typeName.Contains("Abilit", StringComparison.OrdinalIgnoreCase))
            {
                Abilities.TryAdd(name, new Ability(name, string.Join(" ", values.Select(v => v.Item2))));
            }
        }

        private IEnumerable<(XElement? Link, XElement Entry)> ChildEntries(XElement parent)
        {
            foreach (var entry in Children(parent, "selectionEntries", "selectionEntry"))
            {
                if (Attr(entry, "hidden") != "true")
                {
                    yield return (null, entry);
                }
            }
            foreach (var link in Children(parent, "entryLinks", "entryLink"))
            {
                if (Attr(link, "type") == "selectionEntry" && Attr(link, "hidden") != "true"
                    && _index.Get(Attr(link, "targetId")) is { } target && target.Name.LocalName == "selectionEntry" && Attr(target, "hidden") != "true")
                {
                    yield return (link, target);
                }
            }
        }

        private IEnumerable<(XElement? Link, XElement Group)> ChildGroups(XElement parent)
        {
            foreach (var group in Children(parent, "selectionEntryGroups", "selectionEntryGroup"))
            {
                if (Attr(group, "hidden") != "true")
                {
                    yield return (null, group);
                }
            }
            foreach (var link in Children(parent, "entryLinks", "entryLink"))
            {
                if (Attr(link, "type") == "selectionEntryGroup" && Attr(link, "hidden") != "true"
                    && _index.Get(Attr(link, "targetId")) is { } target && target.Name.LocalName == "selectionEntryGroup" && Attr(target, "hidden") != "true")
                {
                    yield return (link, target);
                }
            }
        }
    }

    /// <summary>A selection's data id as rosters write it: "link::entry" when reached through a link, else the entry's id.</summary>
    private static string EntryPath(XElement? link, XElement entry)
    {
        var id = Attr(entry, "id") ?? string.Empty;
        return link is not null && Attr(link, "id") is { } linkId && linkId != id ? $"{linkId}::{id}" : id;
    }

    private static bool HasBounds(XElement? link, XElement entry) =>
        (link is null ? Enumerable.Empty<XElement>() : Children(link, "constraints", "constraint"))
            .Concat(Children(entry, "constraints", "constraint"))
            .Any(c => Attr(c, "field") == "selections" && Attr(c, "scope") is "parent" or null && Attr(c, "type") is "min" or "max");

    /// <summary>Min and max selections from the link's or entry's own constraints (scope parent).</summary>
    private static (int Min, int Max) MinMax(XElement? link, XElement entry)
    {
        var constraints = (link is null ? Enumerable.Empty<XElement>() : Children(link, "constraints", "constraint"))
            .Concat(Children(entry, "constraints", "constraint"))
            .Where(c => Attr(c, "field") == "selections" && Attr(c, "scope") is "parent" or null)
            .ToList();
        var min = constraints.Where(c => Attr(c, "type") == "min").Select(c => Int(Attr(c, "value"))).DefaultIfEmpty(0).First();
        var max = constraints.Where(c => Attr(c, "type") == "max").Select(c => Int(Attr(c, "value"))).DefaultIfEmpty(-1).First();
        return (Math.Max(min, 0), max < 0 ? Math.Max(min, 1) : max);
    }

    private static int? Cost(XElement? element, string? pointsId)
    {
        if (element is null || pointsId is null)
        {
            return null;
        }
        var cost = Children(element, "costs", "cost").FirstOrDefault(c => Attr(c, "typeId") == pointsId);
        return cost is null ? null : Int(Attr(cost, "value"));
    }

    private static IEnumerable<XElement> Children(XElement parent, string list, string item)
    {
        var container = parent.Element(Ns(parent, list));
        return container is null ? Enumerable.Empty<XElement>() : container.Elements(Ns(parent, item));
    }

    private static XName Ns(XElement element, string local) => element.Name.Namespace + local;

    private static string? Attr(XElement element, string name) => element.Attribute(name)?.Value;

    private static int Int(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? (int)Math.Clamp(Math.Round(value), int.MinValue, int.MaxValue)
            : 0;
}
