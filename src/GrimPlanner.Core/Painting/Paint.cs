using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrimPlanner.Core.Painting;

/// <summary>One paint pot. Built-in paints come from the bundled catalogue; users can add their own.</summary>
public sealed record Paint
{
    /// <summary>"citadel/macragge-blue-base"; user paints start with "custom/".</summary>
    public required string Id { get; init; }
    public required string Brand { get; init; }
    public required string Name { get; init; }
    /// <summary>Product range ("Base", "Layer", "Model Air", ...).</summary>
    public string Range { get; init; } = string.Empty;
    public string? Code { get; init; }
    /// <summary>"#RRGGBB".</summary>
    public required string Hex { get; init; }
    public bool Metallic { get; init; }

    public const string CustomPrefix = "custom/";

    [JsonIgnore]
    public bool IsCustom => Id.StartsWith(CustomPrefix, StringComparison.Ordinal);

    /// <summary>The colour as 0..1 sRGB components; a malformed hex gives mid grey.</summary>
    [JsonIgnore]
    public Vector3 Color => TryParseHex(Hex, out var color) ? color : new Vector3(0.5f);

    [JsonIgnore]
    public string DisplayName => string.IsNullOrEmpty(Range) ? $"{Name} ({Brand})" : $"{Name} ({Brand} {Range})";

    /// <summary>A user paint read from a file or the database: custom id, sane lengths, a real colour, no nulls.</summary>
    public static bool IsValidCustom(Paint? paint) =>
        paint is not null
        && paint.Id is { Length: > 0 and <= 120 } && paint.IsCustom && !paint.Id.Any(char.IsControl)
        && paint.Name is { Length: <= 120 } && !string.IsNullOrWhiteSpace(paint.Name)
        && paint.Brand is { Length: <= 120 }
        && (paint.Range is null || paint.Range.Length <= 120)
        && (paint.Code is null || paint.Code.Length <= 60)
        && TryParseHex(paint.Hex, out _);

    /// <summary>The same paint with missing optional text as empty (JSON may carry nulls).</summary>
    public Paint Normalized() => Range is null ? this with { Range = string.Empty } : this;

    public static bool TryParseHex(string? hex, out Vector3 color)
    {
        color = default;
        if (hex is not { Length: 7 } || hex[0] != '#'
            || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }
        color = new Vector3((value >> 16 & 0xFF) / 255f, (value >> 8 & 0xFF) / 255f, (value & 0xFF) / 255f);
        return true;
    }

    public static string ToHex(Vector3 color)
    {
        static int Channel(float c) => Math.Clamp((int)MathF.Round(c * 255f), 0, 255);
        return $"#{Channel(color.X):X2}{Channel(color.Y):X2}{Channel(color.Z):X2}";
    }
}

/// <summary>
/// The paints the app knows: the bundled catalogue (Citadel, Vallejo, The Army Painter, AK
/// Interactive) plus the user's own. Read-only after construction; build a new one to add paints.
/// </summary>
public sealed class PaintCatalog
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Lazy<IReadOnlyList<Paint>> Bundled = new(LoadBundled);
    private readonly Dictionary<string, Paint> _byId;

    public PaintCatalog(IEnumerable<Paint> paints)
    {
        _byId = new Dictionary<string, Paint>(StringComparer.Ordinal);
        foreach (var paint in paints)
        {
            _byId[paint.Id] = paint; // a user paint with the same id replaces the bundled one
        }
        All = _byId.Values.OrderBy(p => p.Brand, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Brands = All.Select(p => p.Brand).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The bundled catalogue plus <paramref name="custom"/> paints.</summary>
    public static PaintCatalog WithBuiltIn(IEnumerable<Paint>? custom = null) => new(Bundled.Value.Concat(custom ?? Array.Empty<Paint>()));

    public IReadOnlyList<Paint> All { get; }
    public IReadOnlyList<string> Brands { get; }

    public Paint? Find(string? id) => id is not null && _byId.TryGetValue(id, out var paint) ? paint : null;

    /// <summary>Paints whose name, range or code contain every word of <paramref name="text"/>.</summary>
    public IReadOnlyList<Paint> Search(string? text, string? brand = null, int limit = 200)
    {
        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return All
            .Where(p => brand is null || string.Equals(p.Brand, brand, StringComparison.OrdinalIgnoreCase))
            .Where(p => words.All(w =>
                p.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                || (p.Range?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
                || (p.Code?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)))
            .Take(limit)
            .ToList();
    }

    private static IReadOnlyList<Paint> LoadBundled()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GrimPlanner.Core.paints.json")
            ?? throw new InvalidOperationException("paint catalogue resource missing");
        return JsonSerializer.Deserialize<List<Paint>>(stream, Json) ?? new List<Paint>();
    }
}
