using System.Reflection;
using System.Text.Json;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Rules that turn a folder path inside a library root into tags (section, faction, chapter, ...).
/// A pattern is a '/'-separated list of segments: a literal ("Universal"), a capture ("{chapter}"),
/// or a capture restricted to a named list ("{category:chapterCategory}"). The last segment of a
/// matching path is the model itself (a folder or a single file).
/// </summary>
public sealed class LibraryLayout
{
    public const string ModelKey = "model";

    private readonly List<LayoutRule> _rules;

    private LibraryLayout(List<LayoutRule> rules) => _rules = rules;

    public IReadOnlyList<LayoutRule> Rules => _rules;

    public int MaxDepth => _rules.Count == 0 ? 0 : _rules.Max(r => r.Segments.Count);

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
        var rules = new List<LayoutRule>();
        foreach (var rule in file.Rules ?? new())
        {
            rules.Add(LayoutRule.Create(rule.Pattern ?? throw new FormatException("rule without pattern"), rule.Tags ?? new(), lists));
        }
        return new LibraryLayout(rules);
    }

    /// <summary>First rule (in file order) that matches the path segments, or null.</summary>
    public LayoutMatch? Match(IReadOnlyList<string> segments)
    {
        foreach (var rule in _rules)
        {
            var tags = rule.TryMatch(segments);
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
    }

    public string Pattern { get; }
    internal IReadOnlyList<Segment> Segments { get; }
    public IReadOnlyDictionary<string, string> FixedTags { get; }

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
