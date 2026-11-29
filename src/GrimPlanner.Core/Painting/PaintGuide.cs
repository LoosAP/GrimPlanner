using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Painting;

/// <summary>One line of a painting guide: a role painted from the scheme, or a paint picked by hand.</summary>
public sealed record GuideEntry(RegionRole? Role, RoleRecipe? Recipe, string? PaintId, IReadOnlyList<string> Parts);

/// <summary>What to paint how for a whole build, from its scheme and the fills and strokes on its parts.</summary>
public static class PaintGuide
{
    /// <param name="regionsOf">Regions of a part key, or null when the part was never split into regions.</param>
    public static IReadOnlyList<GuideEntry> For(Build build, Func<string, PartRegions?> regionsOf, ChapterScheme scheme)
    {
        var roles = new Dictionary<RegionRole, SortedSet<string>>();
        var manual = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var node in build.Nodes)
        {
            var paint = node.Paint;
            var name = string.IsNullOrWhiteSpace(node.Name) ? Path.GetFileNameWithoutExtension(node.FilePath) : node.Name;
            if (regionsOf(node.PartKey) is { } regions)
            {
                for (var r = 0; r < regions.Regions.Count; r++)
                {
                    if (paint is not null && paint.Regions.TryGetValue(r, out var fill))
                    {
                        Add(manual, fill, name);
                    }
                    else if (paint?.Auto ?? true)
                    {
                        Add(roles, regions.Regions[r].Role, name);
                    }
                }
            }
            foreach (var id in paint?.Vertices.Values.Distinct() ?? Enumerable.Empty<string>())
            {
                Add(manual, id, name);
            }
        }
        var entries = roles
            .OrderBy(kv => kv.Key)
            .Select(kv => new GuideEntry(kv.Key, scheme.For(kv.Key), null, kv.Value.ToList()))
            .ToList();
        entries.AddRange(manual.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new GuideEntry(null, null, kv.Key, kv.Value.ToList())));
        return entries;
    }

    /// <summary>
    /// The guide from regions as far as they are known: a part never split into regions counts with its
    /// main role (from its part type), so a guide or shopping list covers every part.
    /// </summary>
    public static IReadOnlyList<GuideEntry> ForKnown(Build build, ChapterScheme scheme, Func<string, PartRegions?> regionsOf, Func<BuildNode, Library.PartType> typeOf) =>
        For(build, key => regionsOf(key) ?? PartRegions.Single(RegionFinder.DefaultRole(typeOf(build.Nodes.First(n => n.PartKey == key)))), scheme);

    /// <summary>Every paint the guide uses, without repeats, in guide order.</summary>
    public static IReadOnlyList<string> PaintsUsed(IEnumerable<GuideEntry> guide) =>
        guide.SelectMany(e => e.Recipe?.PaintIds ?? (e.PaintId is { } id ? new[] { id } : Array.Empty<string>()))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static void Add<TKey>(Dictionary<TKey, SortedSet<string>> map, TKey key, string part) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var parts))
        {
            map[key] = parts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        parts.Add(part);
    }
}
