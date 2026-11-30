using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GrimPlanner.Core.Army;

/// <summary>
/// Turns a BattleScribe catalogue (with the catalogues it links to and its game system) into
/// datasheets. Only what a list builder needs is read: units offered at the root, their points at
/// every unit size (points modifiers are evaluated where their conditions are about the unit's size or
/// the army's catalogue), sizes, categories, stat lines, weapons, abilities, wargear groups and how often
/// they may be taken. Conditions about the rest of the roster are not evaluated; list checks warn
/// instead of enforcing. Older data (BattleScribe 2.00 files such as Epic Armageddon's) writes some
/// things differently: costs by "costTypeId", profiles by "profileTypeId", values in a "value"
/// attribute and a unit's category in "categoryEntryId"; both forms are read.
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

    /// <summary>
    /// Entries, links, groups, profiles and characteristics the walks of all units in one catalogue may
    /// look at. A shared group is looked at again for every unit and link that offers it, so
    /// <see cref="MaxVisits"/> alone would let thousands of units each walk a huge group. Real armies
    /// need under 240,000 (Space Wolves in the BSData 10th edition files, the largest seen: 235,265;
    /// Horus Heresy 82,253; the data the app downloads 30,113), about 3 steps per element loaded at most.
    /// </summary>
    private const int MaxWalkSteps = 2_500_000;

    /// <summary>Work left for one resolve; a catalogue that needs more is refused instead of hanging the app.</summary>
    private sealed class Budget
    {
        private int _left = MaxConditionChecks;
        // a walk step costs far more than a condition check, so it has its own, smaller allowance
        private int _walkStepsLeft = MaxWalkSteps;

        public void Spend()
        {
            if (--_left < 0)
            {
                throw new FormatException("the catalogue is too complex to read");
            }
        }

        public void SpendWalkStep()
        {
            if (--_walkStepsLeft < 0)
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
        // "pts" in most data, "points" in others, sometimes padded with invisible marks
        var pointsType = Children(systemRoot, "costTypes", "costType")
            .FirstOrDefault(c => PlainName(Attr(c, "name")) is "pts" or "points")
            ?? Children(systemRoot, "costTypes", "costType").FirstOrDefault();
        var pointsId = pointsType is null ? null : Attr(pointsType, "id");

        // the limit of the force a list is built in (the first); later forces are other game sizes
        var force = Children(systemRoot, "forceEntries", "forceEntry").FirstOrDefault();
        var limit = (force is null ? Enumerable.Empty<XElement>() : Children(force, "constraints", "constraint"))
            .Where(c => Attr(c, "field") == pointsId && Attr(c, "type") == "max")
            .Select(c => Int(Attr(c, "value")))
            .FirstOrDefault(v => v > 0);
        if (limit <= 0 && pointsType is not null)
        {
            limit = Int(Attr(pointsType, "defaultCostLimit"));
        }

        var primary = PrimaryCatalogues(loaded, catalogue.Id);
        var budget = new Budget();
        var cache = new PricingCache(pointsId); // shared entries are priced and read once per resolve
        var datasheets = new List<Datasheet>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (link, entry) in RootEntries(loaded, catalogue.Id, index))
        {
            var id = Attr(entry, "id");
            if (id is null || !seen.Add(id))
            {
                continue;
            }
            datasheets.Add(Sheet(link, entry, index, pointsId, primary, budget, cache));
        }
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

    /// <summary>All ids of entries, groups, profiles and rules, first file wins; and the names of categories and profile types.</summary>
    private sealed class Index
    {
        private readonly Dictionary<string, XElement> _byId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _categoryNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _profileTypeNames = new(StringComparer.Ordinal);

        public Index(IEnumerable<XElement> roots)
        {
            foreach (var root in roots)
            {
                foreach (var element in root.Descendants())
                {
                    if (Attr(element, "id") is not { } id)
                    {
                        continue;
                    }
                    switch (element.Name.LocalName)
                    {
                        case "selectionEntry" or "selectionEntryGroup" or "profile" or "rule":
                            _byId.TryAdd(id, element);
                            break;
                        case "categoryEntry" when Attr(element, "name") is { } categoryName:
                            _categoryNames.TryAdd(id, categoryName);
                            break;
                        case "profileType" when Attr(element, "name") is { } typeName:
                            _profileTypeNames.TryAdd(id, typeName);
                            break;
                    }
                }
            }
        }

        public XElement? Get(string? id) => id is not null && _byId.TryGetValue(id, out var element) ? element : null;

        public string? CategoryName(string? id) => id is not null && _categoryNames.TryGetValue(id, out var name) ? name : null;

        public string? ProfileTypeName(string? id) => id is not null && _profileTypeNames.TryGetValue(id, out var name) ? name : null;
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

    private static Datasheet Sheet(XElement? link, XElement entry, Index index, string? pointsId, IReadOnlySet<string> primary, Budget budget,
        PricingCache cache)
    {
        var id = Attr(entry, "id")!;
        var kind = Attr(entry, "type") ?? "unit";
        var categoryIds = Children(entry, "categoryLinks", "categoryLink").Concat(link is null ? Enumerable.Empty<XElement>() : Children(link, "categoryLinks", "categoryLink"))
            .Select(c => Attr(c, "targetId"))
            .Concat(OldCategories(link, entry))
            .Where(c => c is not null)
            .Select(c => c!)
            .ToHashSet(StringComparer.Ordinal);
        // "instance of" conditions name categories or the entry itself (enhancements for Captains only)
        categoryIds.Add(id);
        if (link is not null && Attr(link, "id") is { } linkId)
        {
            categoryIds.Add(linkId);
        }
        var walk = new Walk(index, categoryIds, budget, cache);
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
        var content = RequiredContent(entry, index, pointsId, budget, 0, new HashSet<XElement>(), cache);
        // models priced one by one (Legions Imperialis knights and Rhinos): each one past the smallest
        // size costs what the cheapest model that may be added costs
        var extra = Enumerable.Range(0, models.Count).Where(i => models[i].Max > models[i].Min).Select(i => walk.ModelCosts[i]).DefaultIfEmpty(0).Min();
        var prices = Enumerable.Range(min, max - min + 1)
            .Select(n => (Models: n, Points: PriceAt(link, entry, pointsId, n, primary, budget, content + (long)(n - min) * extra, walk.ModelIds)))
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
            .Concat(OldCategories(link, entry).Select(index.CategoryName))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var limits = Children(entry, "constraints", "constraint").Concat(link is null ? Enumerable.Empty<XElement>() : Children(link, "constraints", "constraint"))
            .Where(c => Attr(c, "field") == "selections" && Attr(c, "scope") is "force" or "roster" && Attr(c, "type") is "max" or "min")
            .Select(c => new UnitLimit(Attr(c, "scope")!, Attr(c, "type")!, Int(Attr(c, "value"))))
            .Where(l => l.Value >= 0) // older data writes "max -1" for no limit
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
    /// <paramref name="content"/> is what the models and units it must take cost on top (see <see cref="RequiredContent"/>).
    /// </summary>
    private static int PriceAt(XElement? link, XElement entry, string? pointsId, int models, IReadOnlySet<string> primary, Budget budget, long content = 0,
        IReadOnlySet<string>? modelIds = null)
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
                if (Attr(modifier, "field") != pointsId || !CostConditions(modifier, "and", models, primary, 0, budget, modelIds))
                {
                    continue;
                }
                var value = Int(Attr(modifier, "value"));
                var times = Repeats(modifier, models, budget, modelIds);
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
        return (int)Math.Clamp(price + content, 0, int.MaxValue); // crafted costs must not wrap around
    }

    /// <summary>
    /// What the models and units an entry must take cost, as a roster adds them up: Epic formations
    /// price their contents ("Lictor Swarm": 4 to 7 Lictors at 50 each) rather than themselves, and
    /// some set a discount on the formation (-150) against them. Counted at their minimum, a group by
    /// its default choice or else its cheapest; optional wargear and wargear groups are left to the wargear choices.
    /// 40k data prices the unit itself and its models cost nothing, so there this adds 0.
    /// Each entry is worked out once per resolve and kept (<paramref name="cache"/>): shared entries
    /// linked from many places would otherwise be walked once per path, which crafted data makes
    /// exponential. Entries that must take each other (a required loop: invalid data that no roster can
    /// be built from) are priced by whichever entry is reached first: the loop is cut there (it counts
    /// 0) and the values found on the way are kept, so in such data a total can depend on which unit was
    /// read first. Every value is kept all the same, as working cut values out again re-opens the
    /// exponential walk.
    /// </summary>
    private static int RequiredContent(XElement entry, Index index, string? pointsId, Budget budget, int depth, HashSet<XElement> path,
        PricingCache cache)
    {
        if (pointsId is null)
        {
            return 0;
        }
        if (cache.Contents.TryGetValue(entry, out var known))
        {
            return known;
        }
        if (depth > MaxDepth || !path.Add(entry))
        {
            return 0; // too deep, or a link back into itself
        }
        try
        {
            var total = 0L;
            foreach (var (link, child) in RequiredChildren(entry, index, budget, cache))
            {
                budget.Spend();
                var (min, _) = cache.MinMax(link, child, budget);
                // a required upgrade is not offered as a choice, so its cost is part of the unit's
                if (min > 0 && cache.Facts(child, budget).Type is "model" or "unit" or "upgrade")
                {
                    total += (long)Math.Min(min, MaxModelsInUnit) * PriceOf(link, child, index, pointsId, budget, depth, path, cache);
                }
            }
            foreach (var (groupLink, group) in RequiredGroups(entry, index, budget, cache))
            {
                budget.Spend();
                var (min, _) = cache.MinMax(groupLink, group, budget);
                if (min <= 0)
                {
                    continue;
                }
                if (!cache.Choices.TryGetValue(group, out var each))
                {
                    each = GroupChoice(group, index, pointsId, budget, depth, path, cache);
                    cache.Choices[group] = each; // a group linked from many units is priced once
                }
                if (each is { } points)
                {
                    total += (long)Math.Min(min, MaxModelsInUnit) * points;
                }
            }
            var result = (int)Math.Clamp(total, -1_000_000, 1_000_000);
            cache.Contents[entry] = result;
            return result;
        }
        finally
        {
            path.Remove(entry);
        }
    }

    /// <summary>What one pick of a required group costs: its default model or unit, else its cheapest; null without one.</summary>
    private static long? GroupChoice(XElement group, Index index, string pointsId, Budget budget, int depth, HashSet<XElement> path, PricingCache cache)
    {
        var options = RequiredChildren(group, index, budget, cache).Where(o => cache.Facts(o.Entry, budget).Type is "model" or "unit").ToList();
        if (options.Count == 0)
        {
            return null;
        }
        var defaultId = Attr(group, "defaultSelectionEntryId");
        var priced = new List<((XElement? Link, XElement Entry) o, long Points)>(options.Count);
        foreach (var option in options)
        {
            budget.Spend();
            priced.Add((option, PriceOf(option.Link, option.Entry, index, pointsId, budget, depth, path, cache)));
        }
        var chosen = priced.FirstOrDefault(p => defaultId is not null
            && ((p.o.Link is not null && Attr(p.o.Link, "id") == defaultId) || cache.Facts(p.o.Entry, budget).Id == defaultId));
        return chosen.o.Entry is not null ? chosen.Points : priced.Min(p => p.Points);
    }

    private static long PriceOf(XElement? link, XElement entry, Index index, string pointsId, Budget budget, int depth, HashSet<XElement> path,
        PricingCache cache) =>
        (long)(Cost(link, pointsId) ?? cache.Facts(entry, budget).Cost ?? 0) + RequiredContent(entry, index, pointsId, budget, depth + 1, path, cache);

    /// <summary>What pricing reads off an entry or group, read once per element and resolve.</summary>
    private readonly record struct EntryFacts(string? Type, string? Id, bool Hidden, int? FirstMin, int? FirstMax, int? Cost);

    /// <summary>
    /// What required-content pricing has worked out in one resolve: each entry's content, each required
    /// group's pick, and the facts read off each entry or group (type, hidden, bounds, cost). An entry
    /// reached through thousands of links is read once, not once per link (each link's own children are
    /// still read, they are its own). The walk reads bounds and costs through it too.
    /// </summary>
    private sealed class PricingCache
    {
        private readonly string? _pointsId;
        private readonly Dictionary<XElement, EntryFacts> _facts = new();

        public PricingCache(string? pointsId) => _pointsId = pointsId;

        public Dictionary<XElement, int> Contents { get; } = new();

        /// <summary>What one pick of each required group costs (null: nothing to pick).</summary>
        public Dictionary<XElement, long?> Choices { get; } = new();

        public EntryFacts Facts(XElement element, Budget budget)
        {
            if (_facts.TryGetValue(element, out var known))
            {
                return known;
            }
            var (min, max) = FirstBounds(element, budget);
            int? cost = null;
            foreach (var item in Children(element, "costs", "cost"))
            {
                budget.Spend();
                if (cost is null && _pointsId is not null && (Attr(item, "typeId") ?? Attr(item, "costTypeId")) == _pointsId)
                {
                    cost = Int(Attr(item, "value"));
                }
            }
            var facts = new EntryFacts(Attr(element, "type"), Attr(element, "id"), Attr(element, "hidden") == "true", min, max, cost);
            _facts[element] = facts;
            return facts;
        }

        /// <summary>
        /// Min and max selections from the link's or entry's own constraints (scope parent): the link's
        /// own bounds first, then the entry's (read once).
        /// </summary>
        public (int Min, int Max) MinMax(XElement? link, XElement entry, Budget budget)
        {
            var (linkMin, linkMax) = link is null ? (null, null) : FirstBounds(link, budget);
            var facts = Facts(entry, budget);
            var min = linkMin ?? facts.FirstMin ?? 0;
            var max = linkMax ?? facts.FirstMax ?? -1;
            return (Math.Max(min, 0), max < 0 ? Math.Max(min, 1) : max);
        }

        /// <summary>True when the link or the entry has a min or max selection constraint of its own (scope parent).</summary>
        public bool HasBounds(XElement? link, XElement entry, Budget budget)
        {
            var (linkMin, linkMax) = link is null ? (null, null) : FirstBounds(link, budget);
            var facts = Facts(entry, budget);
            return linkMin is not null || linkMax is not null || facts.FirstMin is not null || facts.FirstMax is not null;
        }

        /// <summary>The points the link sets, else the entry's; both read once (a link may carry a cost of its own).</summary>
        public int? Cost(XElement? link, XElement entry, Budget budget) =>
            (link is null ? null : Facts(link, budget).Cost) ?? Facts(entry, budget).Cost;

        /// <summary>The first min and the first max of an element's own selection constraints (scope parent).</summary>
        private static (int? Min, int? Max) FirstBounds(XElement element, Budget budget)
        {
            int? min = null;
            int? max = null;
            foreach (var constraint in Children(element, "constraints", "constraint"))
            {
                budget.Spend();
                if (Attr(constraint, "field") != "selections" || Attr(constraint, "scope") is not ("parent" or null))
                {
                    continue;
                }
                var type = Attr(constraint, "type");
                if (type == "min" && min is null)
                {
                    min = Int(Attr(constraint, "value"));
                }
                else if (type == "max" && max is null)
                {
                    max = Int(Attr(constraint, "value"));
                }
            }
            return (min, max);
        }
    }

    /// <summary>
    /// The visible entries placed in <paramref name="parent"/> directly or through links. Every element
    /// looked at costs budget, also the ones left out (hidden ones, filler a caller filters away).
    /// </summary>
    private static IEnumerable<(XElement? Link, XElement Entry)> RequiredChildren(XElement parent, Index index, Budget budget, PricingCache cache)
    {
        foreach (var entry in Children(parent, "selectionEntries", "selectionEntry"))
        {
            budget.Spend();
            if (Attr(entry, "hidden") != "true")
            {
                yield return (null, entry);
            }
        }
        foreach (var link in Children(parent, "entryLinks", "entryLink"))
        {
            budget.Spend();
            if (Attr(link, "type") == "selectionEntry" && Attr(link, "hidden") != "true"
                && index.Get(Attr(link, "targetId")) is { } target && target.Name.LocalName == "selectionEntry" && !cache.Facts(target, budget).Hidden)
            {
                yield return (link, target);
            }
        }
    }

    /// <summary>The visible groups placed in <paramref name="parent"/> directly or through links; every element looked at costs budget.</summary>
    private static IEnumerable<(XElement? Link, XElement Group)> RequiredGroups(XElement parent, Index index, Budget budget, PricingCache cache)
    {
        foreach (var group in Children(parent, "selectionEntryGroups", "selectionEntryGroup"))
        {
            budget.Spend();
            if (Attr(group, "hidden") != "true")
            {
                yield return (null, group);
            }
        }
        foreach (var link in Children(parent, "entryLinks", "entryLink"))
        {
            budget.Spend();
            if (Attr(link, "type") == "selectionEntryGroup" && Attr(link, "hidden") != "true"
                && index.Get(Attr(link, "targetId")) is { } target && target.Name.LocalName == "selectionEntryGroup" && !cache.Facts(target, budget).Hidden)
            {
                yield return (link, target);
            }
        }
    }

    /// <summary>How often a modifier applies: once, or per so many models; null when it repeats on something else.</summary>
    private static int? Repeats(XElement modifier, int models, Budget budget, IReadOnlySet<string>? modelIds = null)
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
            if (Attr(repeat, "field") != "selections" || !AboutModels(Attr(repeat, "childId"), modelIds))
            {
                return null;
            }
            var per = Math.Max(Int(Attr(repeat, "value")), 1);
            var count = Math.Max(Int(Attr(repeat, "repeats")), 1);
            total += models / per * count;
        }
        return total;
    }

    private static bool CostConditions(XElement holder, string combine, int models, IReadOnlySet<string> primary, int depth, Budget budget, IReadOnlySet<string>? modelIds = null)
    {
        if (depth > MaxConditionDepth)
        {
            return false;
        }
        var results = new List<bool>();
        foreach (var condition in Children(holder, "conditions", "condition"))
        {
            budget.Spend();
            results.Add(CostCondition(condition, models, primary, modelIds));
        }
        foreach (var group in Children(holder, "conditionGroups", "conditionGroup"))
        {
            results.Add(CostConditions(group, Attr(group, "type") ?? "and", models, primary, depth + 1, budget, modelIds));
        }
        if (results.Count == 0)
        {
            return true; // a modifier without conditions always applies
        }
        return combine == "or" ? results.Any(r => r) : results.All(r => r);
    }

    private static bool CostCondition(XElement condition, int models, IReadOnlySet<string> primary, IReadOnlySet<string>? modelIds = null)
    {
        var type = Attr(condition, "type");
        var scope = Attr(condition, "scope");
        if (scope == "primary-catalogue" && type is "instanceOf" or "notInstanceOf")
        {
            var has = Attr(condition, "childId") is { } id && primary.Contains(id);
            return type == "instanceOf" ? has : !has;
        }
        if (Attr(condition, "field") != "selections" || !AboutModels(Attr(condition, "childId"), modelIds) || scope is "force" or "roster" or "primary-catalogue")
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

    /// <summary>
    /// A condition or repeat counts the unit's models: by "model" (any model), or by the id of the
    /// unit's own model entry (Legions Imperialis: "2 Arlatax cost 35 more").
    /// </summary>
    private static bool AboutModels(string? childId, IReadOnlySet<string>? modelIds) =>
        childId == "model" || (childId is not null && modelIds is not null && modelIds.Contains(childId));

    /// <summary>Walks a unit's entries, groups and links, collecting models, wargear and profiles.</summary>
    private sealed class Walk
    {
        private readonly Index _index;
        // each placement (a link, or an element written in place) is walked once per model: a shared
        // group linked from the sergeant and from the trooper is offered to both, but one reached through
        // many paths under the same model is walked once (walking every path is exponential on crafted data)
        private readonly HashSet<(string Owner, XElement Placement)> _visited = new();
        // the entries on the current path: links that lead back into themselves stop here
        private readonly HashSet<XElement> _path = new();
        private int _visits;
        private readonly HashSet<string> _categories;

        private readonly Budget _budget;
        // bounds and costs of entries reached through many links are read once per resolve, not per link
        private readonly PricingCache _cache;

        public Walk(Index index, HashSet<string> categories, Budget budget, PricingCache cache)
        {
            _budget = budget;
            _cache = cache;
            _index = index;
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
        /// <summary>What one model of each line in <see cref="Models"/> costs (0 in 40k data, where the unit is priced).</summary>
        public List<int> ModelCosts { get; } = new();
        /// <summary>Ids that count the unit's models in price conditions: its model entries and the bounded groups they are chosen in.</summary>
        public HashSet<string> ModelIds { get; } = new(StringComparer.Ordinal);
        private void AddModelId(string? id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                ModelIds.Add(id);
            }
        }

        /// <summary>How many conditionally hidden groups the walk is inside (see <see cref="HiddenUnlessChosen"/>).</summary>
        private int _optional;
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
                _budget.SpendWalkStep();
                if (_index.Get(Attr(info, "targetId")) is { } target)
                {
                    if (target.Name.LocalName == "rule" && !weaponsOnly)
                    {
                        var text = target.Element(Ns(target, "description"))?.Value ?? string.Empty;
                        Abilities.TryAdd(Attr(target, "name") ?? Attr(info, "name") ?? "?", new Ability(Attr(target, "name") ?? "?", Markup(text, "\n").Trim()));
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
                var optional = HiddenUnlessChosen(child.Link, child.Entry);
                if (childType == "model" && _optional == 0 && !optional)
                {
                    var (min, max) = _cache.MinMax(child.Link, child.Entry, _budget);
                    Models.Add(new ModelLine(Attr(child.Entry, "name") ?? "?", min, Math.Max(max, min), EntryPath(child.Link, child.Entry)));
                    ModelCosts.Add(_cache.Cost(child.Link, child.Entry, _budget) ?? 0);
                    AddModelId(Attr(child.Entry, "id"));
                    if (entry.Name.LocalName == "selectionEntryGroup" && _cache.HasBounds(null, entry, _budget))
                    {
                        AddModelId(Attr(entry, "id")); // a group inside a group, counted by its id
                    }
                }
                else if (childType == "upgrade" && type is "unit" or "model")
                {
                    var (min, max) = _cache.MinMax(child.Link, child.Entry, _budget);
                    if (min == 0 && max > 0)
                    {
                        // an optional piece of wargear on its own (a toggle)
                        Groups.Add(new WargearGroup(Attr(child.Link ?? child.Entry, "id") ?? "?", Attr(child.Entry, "name") ?? "?", modelOwner, 0, max, null,
                            new[] { Option(child.Link, child.Entry) }));
                    }
                }
                var modelsBefore = Models.Count;
                if (optional)
                {
                    _optional++;
                }
                try
                {
                    Visit(child.Entry, modelOwner, depth + 1, child.Link ?? child.Entry);
                }
                finally
                {
                    if (optional)
                    {
                        _optional--;
                    }
                }
                if (childType == "upgrade" && type == "unit" && Models.Count > modelsBefore && _cache.MinMax(child.Link, child.Entry, _budget) is { Min: > 0 } bundle)
                {
                    // models bought in fixed bundles ("2 Legion Terminators" for 20, two to four times):
                    // the unit has bundle-count times their models, each costing its share of the bundle
                    var bundleCost = _cache.Cost(child.Link, child.Entry, _budget) ?? 0;
                    for (var i = modelsBefore; i < Models.Count; i++)
                    {
                        var line = Models[i];
                        Models[i] = line with { Min = (int)Math.Min((long)line.Min * bundle.Min, MaxModelsInUnit), Max = (int)Math.Min((long)line.Max * Math.Max(bundle.Max, bundle.Min), MaxModelsInUnit) };
                        ModelCosts[i] = bundleCost / Math.Max(line.Max, 1);
                    }
                }
            }
            foreach (var group in ChildGroups(entry))
            {
                if (++_visits > MaxVisits || !_visited.Add((modelOwner, group.Link ?? group.Group)) || _path.Contains(group.Group))
                {
                    continue;
                }
                var optional = HiddenUnlessChosen(group.Link, group.Group);
                if (optional)
                {
                    _optional++;
                }
                try
                {
                    VisitGroup(group, modelOwner, depth);
                }
                finally
                {
                    if (optional)
                    {
                        _optional--;
                    }
                }
            }
        }

        /// <summary>
        /// A group the data hides under conditions about the rest of the army (Legions Imperialis
        /// "Dedicated Transports"): its models are not the unit's own, so they are not counted in its size.
        /// </summary>
        private bool HiddenUnlessChosen(XElement? link, XElement group) =>
            new[] { link, group }.Any(e => e is not null && Children(e, "modifiers", "modifier")
                .Any(m =>
                {
                    _budget.Spend(); // an entry reached through many links is read once per link
                    return Attr(m, "field") == "hidden" && Attr(m, "type") == "set" && Attr(m, "value") == "true";
                }));

        private void VisitGroup((XElement? Link, XElement Group) group, string modelOwner, int depth)
        {
            var options = new List<WargearOption>();
            var groupModels = 0;
            var modelsBefore = Models.Count;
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
                else if (Attr(option.Entry, "type") == "model" && _optional == 0)
                {
                    var (min, max) = _cache.MinMax(option.Link, option.Entry, _budget);
                    Models.Add(new ModelLine(Attr(option.Entry, "name") ?? "?", min, Math.Max(max, min), EntryPath(option.Link, option.Entry)));
                    ModelCosts.Add(_cache.Cost(option.Link, option.Entry, _budget) ?? 0);
                    AddModelId(Attr(option.Entry, "id"));
                    groupModels++;
                }
                Visit(option.Entry, modelOwner, depth + 1, option.Link ?? option.Entry);
            }
            if (groupModels > 0 && ModelGroup is null && _cache.HasBounds(group.Link, group.Group, _budget))
            {
                ModelGroup = _cache.MinMax(group.Link, group.Group, _budget);
            }
            if (options.Count > 0)
            {
                var (min, max) = _cache.MinMax(group.Link, group.Group, _budget);
                var defaultId = Attr(group.Group, "defaultSelectionEntryId");
                Groups.Add(new WargearGroup(Attr(group.Link ?? group.Group, "id") ?? "?", Attr(group.Group, "name") ?? "?", modelOwner, min, Math.Max(max, min), defaultId, options,
                    EntryPath(group.Link, group.Group)));
            }
            // groups inside groups (rare): walked for their models and wargear too
            foreach (var inner in ChildGroups(group.Group))
            {
                Visit(inner.Group, modelOwner, depth + 1, inner.Link ?? inner.Group);
            }
            if (Models.Count > modelsBefore && _cache.HasBounds(group.Link, group.Group, _budget))
            {
                // the models are in a group inside this one (Legions Imperialis: "Models" > "Contemptor Dreadnoughts")
                ModelGroup ??= _cache.MinMax(group.Link, group.Group, _budget);
                AddModelId(Attr(group.Group, "id"));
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
            new(Attr(link ?? entry, "id") ?? "?", Attr(link ?? entry, "name") ?? Attr(entry, "name") ?? "?", _cache.Cost(link, entry, _budget) ?? 0,
                EntryPath(link, entry));

        private void ReadProfiles(XElement entry, bool weaponsOnly)
        {
            foreach (var profile in Children(entry, "profiles", "profile"))
            {
                _budget.SpendWalkStep();
                ReadProfile(profile, weaponsOnly);
            }
        }

        private void ReadProfile(XElement profile, bool weaponsOnly)
        {
            var typeName = Attr(profile, "typeName") ?? _index.ProfileTypeName(Attr(profile, "profileTypeId")) ?? string.Empty;
            var name = Attr(profile, "name") ?? "?";
            var values = Children(profile, "characteristics", "characteristic")
                .Select(c =>
                {
                    _budget.SpendWalkStep();
                    return (Attr(c, "name") ?? "?", Markup(c.Value.Trim() is { Length: > 0 } text ? text : Attr(c, "value") ?? string.Empty, " / ").Trim());
                })
                .ToList();
            if (typeName.Contains("Weapon", StringComparison.OrdinalIgnoreCase))
            {
                Weapons.TryAdd(name, new StatLine(name, values));
            }
            else if (weaponsOnly)
            {
                return;
            }
            else if (StatTypes.Contains(typeName))
            {
                Stats.TryAdd(name, new StatLine(name, values));
            }
            else if (typeName.Contains("Abilit", StringComparison.OrdinalIgnoreCase) || typeName.Contains("Special Rule", StringComparison.OrdinalIgnoreCase))
            {
                Abilities.TryAdd(name, new Ability(name, string.Join(" ", values.Select(v => v.Item2))));
            }
        }

        /// <summary>The visible entries placed in <paramref name="parent"/>; every element looked at is a walk step, also the ones left out.</summary>
        private IEnumerable<(XElement? Link, XElement Entry)> ChildEntries(XElement parent)
        {
            foreach (var entry in Children(parent, "selectionEntries", "selectionEntry"))
            {
                _budget.SpendWalkStep();
                if (Attr(entry, "hidden") != "true")
                {
                    yield return (null, entry);
                }
            }
            foreach (var link in Children(parent, "entryLinks", "entryLink"))
            {
                _budget.SpendWalkStep();
                if (Attr(link, "type") == "selectionEntry" && Attr(link, "hidden") != "true"
                    && _index.Get(Attr(link, "targetId")) is { } target && target.Name.LocalName == "selectionEntry" && Attr(target, "hidden") != "true")
                {
                    yield return (link, target);
                }
            }
        }

        /// <summary>The visible groups placed in <paramref name="parent"/>; every element looked at is a walk step.</summary>
        private IEnumerable<(XElement? Link, XElement Group)> ChildGroups(XElement parent)
        {
            foreach (var group in Children(parent, "selectionEntryGroups", "selectionEntryGroup"))
            {
                _budget.SpendWalkStep();
                if (Attr(group, "hidden") != "true")
                {
                    yield return (null, group);
                }
            }
            foreach (var link in Children(parent, "entryLinks", "entryLink"))
            {
                _budget.SpendWalkStep();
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

    private static int? Cost(XElement? element, string? pointsId)
    {
        if (element is null || pointsId is null)
        {
            return null;
        }
        var cost = Children(element, "costs", "cost").FirstOrDefault(c => (Attr(c, "typeId") ?? Attr(c, "costTypeId")) == pointsId);
        return cost is null ? null : Int(Attr(cost, "value"));
    }

    /// <summary>Profile types that are a unit's stat line: "Unit" in most data, others in Epic-scale games.</summary>
    private static readonly HashSet<string> StatTypes = new(StringComparer.OrdinalIgnoreCase) { "Unit", "War Engine", "Structure", "Detachment" };

    /// <summary>The category an older file names in the entry's (or link's) "categoryEntryId".</summary>
    private static IEnumerable<string?> OldCategories(XElement? link, XElement entry) =>
        new[] { link, entry }
            .Select(e => e is null ? null : Attr(e, "categoryEntryId"))
            .Where(id => !string.IsNullOrEmpty(id) && id != "(No Category)");

    /// <summary>A cost type's name without spaces and invisible marks, lower case (LI writes "points" after direction marks).</summary>
    private static string PlainName(string? name) =>
        new string((name ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray())
            .ToLowerInvariant();

    private static readonly Regex LineBreakTag = new(@"<\s*br\s*/?\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex FormatTag = new(@"</?\s*(b|i|u|em|strong|small|big|p|font|span)\b[^<>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Text without the HTML some data writes in values and rules ("Claws&lt;BR&gt;Cannon", "&lt;B&gt;Rule&lt;/B&gt;").</summary>
    private static string Markup(string text, string lineBreak)
    {
        if (!text.Contains('<'))
        {
            return text;
        }
        try
        {
            return FormatTag.Replace(LineBreakTag.Replace(text, lineBreak), string.Empty);
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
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
