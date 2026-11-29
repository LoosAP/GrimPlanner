using GrimPlanner.Core.Library;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Search;

/// <summary>What the user is looking for. Empty fields don't filter.</summary>
public sealed record CatalogQuery
{
    public string Text { get; init; } = string.Empty;
    public string? Section { get; init; }
    public string? Faction { get; init; }
    public string? Chapter { get; init; }
    public string? Category { get; init; }
    public string? Character { get; init; }
    /// <summary>Only parts of these types (bit search); models qualify if they contain one.</summary>
    public IReadOnlySet<PartType>? PartTypes { get; init; }
}

/// <summary>
/// In-memory search over a catalog. Every word of the query must be the start of a word in the
/// item's name, tags or folder path (accents and case ignored); name hits rank first.
/// </summary>
public sealed class CatalogSearch
{
    private readonly List<(ModelEntry Model, string[] NameTokens, HashSet<string> AllTokens)> _models;
    private readonly Dictionary<PartEntry, (string[] NameTokens, HashSet<string> AllTokens)> _parts;

    public CatalogSearch(Catalog catalog)
    {
        _models = catalog.Models.Select(m =>
        {
            var name = TextTokens.Split(m.Name).ToArray();
            var all = new HashSet<string>(name);
            foreach (var value in m.Tags.Values) all.UnionWith(TextTokens.Split(value));
            all.UnionWith(TextTokens.Split(m.RelativePath));
            return (m, name, all);
        }).ToList();

        _parts = new Dictionary<PartEntry, (string[], HashSet<string>)>();
        foreach (var (model, _, modelTokens) in _models)
        {
            foreach (var part in model.Parts)
            {
                var name = TextTokens.Split(part.Name).ToArray();
                var all = new HashSet<string>(modelTokens);
                all.UnionWith(name);
                all.UnionWith(TextTokens.Split(part.SubFolder));
                all.Add(part.Type.ToString().ToLowerInvariant());
                _parts[part] = (name, all);
            }
        }
    }

    public IReadOnlyList<ModelEntry> FindModels(CatalogQuery query)
    {
        var words = TextTokens.Split(query.Text);
        return _models
            .Where(m => MatchesTags(m.Model, query))
            .Where(m => query.PartTypes is null || m.Model.Parts.Any(p => query.PartTypes.Contains(p.Type)))
            .Select(m => (m.Model, Score: Score(words, m.NameTokens, m.AllTokens)))
            .Where(r => r.Score >= 0)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Model.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Model)
            .ToList();
    }

    public IReadOnlyList<PartEntry> FindParts(CatalogQuery query)
    {
        var words = TextTokens.Split(query.Text);
        return _parts
            .Where(p => MatchesTags(p.Key.Model, query))
            .Where(p => query.PartTypes is null || query.PartTypes.Contains(p.Key.Type))
            .Select(p => (Part: p.Key, Score: Score(words, p.Value.NameTokens, p.Value.AllTokens)))
            .Where(r => r.Score >= 0)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Part.Model.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Part.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Part)
            .ToList();
    }

    private static bool MatchesTags(ModelEntry model, CatalogQuery query) =>
        Same(model.Tag(TagKeys.Section), query.Section)
        && Same(model.Tag(TagKeys.Faction), query.Faction)
        && Same(model.Tag(TagKeys.Chapter), query.Chapter)
        && Same(model.Tag(TagKeys.Category), query.Category)
        && Same(model.Tag(TagKeys.Character), query.Character);

    private static bool Same(string? value, string? wanted) =>
        string.IsNullOrEmpty(wanted) || string.Equals(value, wanted, StringComparison.OrdinalIgnoreCase);

    /// <summary>-1 when a word is missing; otherwise 2 points per word found in the name, 1 elsewhere.</summary>
    private static int Score(List<string> words, string[] nameTokens, HashSet<string> allTokens)
    {
        var score = 0;
        foreach (var word in words)
        {
            if (nameTokens.Any(t => t.StartsWith(word, StringComparison.Ordinal)))
            {
                score += 2;
            }
            else if (allTokens.Any(t => t.StartsWith(word, StringComparison.Ordinal)))
            {
                score += 1;
            }
            else
            {
                return -1;
            }
        }
        return score;
    }
}
