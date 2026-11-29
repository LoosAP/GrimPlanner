using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrimPlanner.Core.Painting;

/// <summary>
/// How one role is painted: a base coat, then optionally a shade, a layer and an edge highlight.
/// The preview shows the base coat; the painting guide lists all four.
/// </summary>
public sealed record RoleRecipe(string? Base, string? Shade = null, string? Layer = null, string? Highlight = null)
{
    [JsonIgnore]
    public IEnumerable<string> PaintIds => new[] { Base, Shade, Layer, Highlight }.Where(p => p is not null)!;
}

/// <summary>
/// A chapter's palette: a recipe per region role. Built-in schemes ship with the app; the user can
/// copy and change them or make new ones.
/// </summary>
public sealed class ChapterScheme
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    /// <summary>Library chapter or faction names this scheme is picked for automatically.</summary>
    public List<string> Chapters { get; set; } = new();
    public Dictionary<RegionRole, RoleRecipe> Roles { get; set; } = new();

    [JsonIgnore]
    public bool BuiltIn { get; init; }

    public RoleRecipe? For(RegionRole role) => Roles.TryGetValue(role, out var recipe) ? recipe : null;

    /// <summary>A user copy that can be edited and saved.</summary>
    public ChapterScheme CopyAs(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Chapters = Chapters.ToList(),
        Roles = Roles.ToDictionary(kv => kv.Key, kv => kv.Value),
    };

    public const int MaxNameLength = 80;

    /// <summary>Checks a scheme read from disk or a unit file.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 100 || string.IsNullOrWhiteSpace(Name) || Name.Length > MaxNameLength)
        {
            throw new FormatException("paint scheme: missing or overlong id or name");
        }
        if (Roles is null || Chapters is null || Chapters.Count > 50 || Roles.Keys.Any(r => !Enum.IsDefined(r)) || Roles.Values.Any(r => r is null))
        {
            throw new FormatException($"paint scheme {Id}: bad roles or chapters");
        }
    }
}

/// <summary>The built-in schemes and the choice of a scheme for a library model.</summary>
public static class SchemeLibrary
{
    public const string DefaultId = "default";
    private static readonly Lazy<IReadOnlyList<ChapterScheme>> Bundled = new(LoadBundled);

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Built-in schemes, "default" first; every one has a recipe for every role.</summary>
    public static IReadOnlyList<ChapterScheme> BuiltIn => Bundled.Value;

    /// <summary>A build's scheme: the one it was given, else the one for its library model's tags.</summary>
    public static ChapterScheme ForBuild(Kitbash.Build build, IReadOnlyList<ChapterScheme> schemes, Func<string, IEnumerable<string?>> tagsOfModel) =>
        build.SchemeId is { } id && schemes.FirstOrDefault(s => s.Id == id) is { } chosen
            ? chosen
            : ForTags(schemes, build.ModelId is { } modelId ? tagsOfModel(modelId) : Enumerable.Empty<string?>());

    /// <summary>The scheme for a model with these tags (chapter, faction, ...), or the default one.</summary>
    public static ChapterScheme ForTags(IEnumerable<ChapterScheme> schemes, IEnumerable<string?> tagValues)
    {
        var list = schemes.ToList();
        var values = tagValues.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).ToList();
        // user schemes win over built-in ones for the same chapter
        foreach (var scheme in list.OrderBy(s => s.BuiltIn))
        {
            if (scheme.Chapters.Any(c => values.Contains(c, StringComparer.OrdinalIgnoreCase)))
            {
                return scheme;
            }
        }
        return list.FirstOrDefault(s => s.Id == DefaultId) ?? BuiltIn[0];
    }

    private sealed class SchemeFile
    {
        public List<ChapterScheme> Schemes { get; set; } = new();
    }

    private static IReadOnlyList<ChapterScheme> LoadBundled()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GrimPlanner.Core.schemes.json")
            ?? throw new InvalidOperationException("scheme resource missing");
        var file = JsonSerializer.Deserialize<SchemeFile>(stream, Json) ?? new SchemeFile();
        var defaults = file.Schemes.First(s => s.Id == DefaultId);
        return file.Schemes.Select(s => new ChapterScheme
        {
            Id = s.Id,
            Name = s.Name,
            Chapters = s.Chapters,
            // every role the chapter doesn't set comes from the default scheme
            Roles = Enum.GetValues<RegionRole>().ToDictionary(r => r, r => s.For(r) ?? defaults.For(r)!),
            BuiltIn = true,
        }).ToList();
    }
}
