using System.Reflection;
using System.Text.Json;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Rules that turn a folder path inside a library root into tags (section, faction, chapter, ...).
/// A pattern is a '/'-separated list of segments: a literal ("Universal"), a capture ("{chapter}"),
/// or a capture restricted to a named list ("{category:chapterCategory}"). The last segment of a
/// matching path is the model itself (a folder or a single file). A scale folder ("Epic 6mm") may
/// stand where a rule's faction folder starts: "Epic 6mm/Tyranids/Carnifex" is the model "Carnifex"
/// of the faction "Tyranids" with the tag scale=epic. A scale folder is never a faction itself.
/// </summary>
public sealed class LibraryLayout
{
    public const string ModelKey = "model";

    private readonly List<LayoutRule> _rules;
    /// <summary>Scale folder name (any case) → value of the scale tag.</summary>
    private readonly Dictionary<string, string> _scales;

    private LibraryLayout(List<LayoutRule> rules, Dictionary<string, string> scales)
    {
        _rules = rules;
        _scales = scales;
    }

    public IReadOnlyList<LayoutRule> Rules => _rules;

    /// <summary>Scale folder names (any case) and the scale tag value each one gives.</summary>
    public IReadOnlyDictionary<string, string> Scales => _scales;

    /// <summary>The deepest path a rule can match, counting the optional scale folder.</summary>
    public int MaxDepth => _rules.Count == 0 ? 0 : _rules.Max(r => r.Segments.Count + (_scales.Count > 0 && r.ScaleSlot >= 0 ? 1 : 0));

    public static LibraryLayout Default()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GrimPlanner.Core.default-layout.json")
            ?? throw new InvalidOperationException("default-layout.json resource missing");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static LibraryLayout Parse(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };
        var file = JsonSerializer.Deserialize<LayoutFile>(json, options) ?? throw new FormatException("empty layout file");
        var lists = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in file.Lists ?? new())
        {
            if (values is null || !lists.TryAdd(name, new HashSet<string>(values.Where(v => v is not null), StringComparer.OrdinalIgnoreCase)))
            {
                throw new FormatException($"list '{name}' is null or defined twice (names ignore case)");
            }
        }
        var scales = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (scale, folders) in file.Scales ?? new())
        {
            foreach (var folder in folders ?? new())
            {
                if (string.IsNullOrWhiteSpace(folder) || !scales.TryAdd(folder, scale))
                {
                    throw new FormatException($"scale folder '{folder}' is empty or listed twice (names ignore case)");
                }
            }
        }
        var rules = new List<LayoutRule>();
        foreach (var rule in file.Rules ?? new())
        {
            rules.Add(LayoutRule.Create(rule.Pattern ?? throw new FormatException("rule without pattern"), rule.Tags ?? new(), lists));
        }
        return new LibraryLayout(rules, scales);
    }

    /// <summary>First rule (in file order) that matches the path segments, or null.</summary>
    public LayoutMatch? Match(IReadOnlyList<string> segments)
    {
        foreach (var rule in _rules)
        {
            var tags = rule.TryMatch(segments, _scales);
            if (tags is not null)
            {
                return new LayoutMatch(rule, tags);
            }
        }
        return null;
    }

    private sealed class LayoutFile
    {
        public Dictionary<string, List<string>>? Lists { get; set; }
        /// <summary>Scale tag value → folder names that mean it, e.g. "epic": ["Epic 6mm", "Epic"].</summary>
        public Dictionary<string, List<string>>? Scales { get; set; }
        public List<RuleDto>? Rules { get; set; }
    }

    private sealed class RuleDto
    {
        public string? Pattern { get; set; }
        public Dictionary<string, string>? Tags { get; set; }
    }
}

public sealed record LayoutMatch(LayoutRule Rule, IReadOnlyDictionary<string, string> Tags);

public sealed class LayoutRule
{
    private LayoutRule(string pattern, IReadOnlyList<Segment> segments, IReadOnlyDictionary<string, string> fixedTags)
    {
        Pattern = pattern;
        Segments = segments;
        FixedTags = fixedTags;
        ScaleSlot = FindScaleSlot();
    }

    public string Pattern { get; }
    internal IReadOnlyList<Segment> Segments { get; }
    public IReadOnlyDictionary<string, string> FixedTags { get; }

    /// <summary>
    /// Where a scale folder may stand: at the "{faction}" capture, or at the literal folder that names
    /// the rule's fixed faction ("Space Marines/{chapter}/{model}"); -1 for rules without a faction.
    /// </summary>
    internal int ScaleSlot { get; }

    private int FindScaleSlot()
    {
        for (var i = 0; i < Segments.Count; i++)
        {
            if (string.Equals(Segments[i].Capture, TagKeys.Faction, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        if (FixedTags.TryGetValue(TagKeys.Faction, out var faction))
        {
            for (var i = 0; i < Segments.Count; i++)
            {
                if (string.Equals(Segments[i].Literal, faction, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }
        return -1;
    }

    internal static LayoutRule Create(string pattern, Dictionary<string, string> tags, Dictionary<string, HashSet<string>> lists)
    {
        var segments = new List<Segment>();
        foreach (var raw in pattern.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.StartsWith('{') && raw.EndsWith('}'))
            {
                var inner = raw[1..^1];
                var colon = inner.IndexOf(':');
                var name = colon < 0 ? inner : inner[..colon];
                HashSet<string>? allowed = null;
                if (colon >= 0)
                {
                    var listName = inner[(colon + 1)..];
                    if (!lists.TryGetValue(listName, out allowed))
                    {
                        throw new FormatException($"pattern '{pattern}' uses unknown list '{listName}'");
                    }
                }
                segments.Add(new Segment(null, name, allowed));
            }
            else
            {
                segments.Add(new Segment(raw, null, null));
            }
        }
        if (segments.Count == 0)
        {
            throw new FormatException("empty pattern");
        }
        return new LayoutRule(pattern, segments, new Dictionary<string, string>(tags, StringComparer.OrdinalIgnoreCase));
    }

    /// <param name="scales">Scale folder name → scale tag value (see <see cref="LibraryLayout.Scales"/>).</param>
    internal Dictionary<string, string>? TryMatch(IReadOnlyList<string> path, IReadOnlyDictionary<string, string> scales)
    {
        if (ScaleSlot < 0 || scales.Count == 0)
        {
            return TryMatch(path);
        }
        if (path.Count == Segments.Count)
        {
            // "Epic 6mm/Tyranids" is not the model "Tyranids" of the faction "Epic 6mm"
            return scales.ContainsKey(path[ScaleSlot]) ? null : TryMatch(path);
        }
        if (path.Count == Segments.Count + 1 && scales.TryGetValue(path[ScaleSlot], out var scale))
        {
            var tags = TryMatch(path.Where((_, i) => i != ScaleSlot).ToList());
            if (tags is not null)
            {
                tags[TagKeys.Scale] = scale;
            }
            return tags;
        }
        return null;
    }

    internal Dictionary<string, string>? TryMatch(IReadOnlyList<string> path)
    {
        if (path.Count != Segments.Count)
        {
            return null;
        }
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < path.Count; i++)
        {
            var segment = Segments[i];
            if (segment.Literal is not null)
            {
                if (!string.Equals(segment.Literal, path[i], StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                continue;
            }
            if (segment.Allowed is not null && !segment.Allowed.Contains(path[i]))
            {
                return null;
            }
            tags[segment.Capture!] = path[i];
        }
        foreach (var (key, value) in FixedTags)
        {
            tags[key] = value;
        }
        return tags;
    }

    internal sealed record Segment(string? Literal, string? Capture, HashSet<string>? Allowed);
}
