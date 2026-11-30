namespace GrimPlanner.Core.Library;

/// <summary>What a part is used for when building a model.</summary>
public enum PartType
{
    Other,
    FullModel,
    Body,
    Legs,
    Head,
    Arm,
    Weapon,
    Shield,
    Backpack,
    Pauldron,
    Base,
    Decoration,
    Vehicle,
}

/// <summary>The role of one file inside a part's group of versions.</summary>
public enum VariantKind
{
    Standard,
    Supported,
    Headless,
    /// <summary>A copy at another size ("80%", "_RESIZED") of a file that also exists at the original size.</summary>
    Scaled,
}

public enum FileKind
{
    Model,
    Slicer,
    Image,
    Document,
    Other,
}

/// <summary>Well-known tag keys produced by the library layout.</summary>
public static class TagKeys
{
    public const string Section = "section";
    public const string Faction = "faction";
    public const string Chapter = "chapter";
    public const string Category = "category";
    public const string Character = "character";
    public const string Variant = "variant";
    public const string Model = "model";
    public const string Scale = "scale";
}

/// <summary>Sections a model can belong to (values of the "section" tag).</summary>
public static class Sections
{
    public const string Named = "named";
    public const string Universal = "universal";
    public const string Chapter = "chapter";
    public const string Faction = "faction";
    public const string Tools = "tools";
    public const string Unsorted = "unsorted";
}

/// <summary>One file of a part (e.g. the supported or the headless version).</summary>
public sealed record PartFile(string Path, VariantKind Kind, long SizeBytes);

/// <summary>A printable piece: one or more files that are versions of the same thing.</summary>
public sealed class PartEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required PartType Type { get; init; }
    /// <summary>Folder inside the model, '/'-separated, empty for the model root.</summary>
    public required string SubFolder { get; init; }
    public required IReadOnlyList<PartFile> Files { get; init; }
    /// <summary>Weapon words found in the name (e.g. "bolter", "sword"), lower case.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = Array.Empty<string>();
    public ModelEntry Model { get; internal set; } = null!;

    /// <summary>The file to show and assemble: the plain version if there is one.</summary>
    public PartFile PreferredFile =>
        Files.FirstOrDefault(f => f.Kind == VariantKind.Standard) ?? Files[0];
}

/// <summary>A model as it sits in the library: a folder (or a single file) with its parts.</summary>
public sealed class ModelEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string RootPath { get; init; }
    /// <summary>Path relative to the library root, '/'-separated.</summary>
    public required string RelativePath { get; init; }
    public required string FullPath { get; init; }
    public required bool IsSingleFile { get; init; }
    public required IReadOnlyDictionary<string, string> Tags { get; init; }
    public required IReadOnlyList<PartEntry> Parts { get; init; }
    public IReadOnlyList<string> Images { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Attachments { get; init; } = Array.Empty<string>();

    public string Section => Tag(TagKeys.Section) ?? Sections.Unsorted;

    public string? Tag(string key) => Tags.TryGetValue(key, out var value) ? value : null;

    public long TotalBytes => Parts.Sum(p => p.Files.Sum(f => f.SizeBytes));

    /// <summary>
    /// The part that stands for the whole model in thumbnails and the first preview: a part marked
    /// as the complete miniature, otherwise the biggest body, otherwise the biggest file the preview
    /// can open (STL, OBJ, 3MF). In kits the biggest file is often a weapon arm, so size alone picks badly.
    /// </summary>
    public PartEntry? MainPart =>
        Parts.FirstOrDefault(p => p.Type == PartType.FullModel && IsStl(p))
        ?? Parts.Where(p => p.Type == PartType.Body && IsStl(p)).MaxBy(p => p.PreferredFile.SizeBytes)
        ?? Parts.Where(IsStl).MaxBy(p => p.PreferredFile.SizeBytes)
        ?? Parts.FirstOrDefault();

    private static bool IsStl(PartEntry part) => VariantGrouper.IsPreviewable(part.PreferredFile.Path);
}

/// <summary>Everything found in the configured library roots.</summary>
public sealed class Catalog
{
    public Catalog(IReadOnlyList<ModelEntry> models, IReadOnlyList<string> warnings)
    {
        Models = models;
        Warnings = warnings;
        Parts = models.SelectMany(m => m.Parts).ToList();
    }

    public IReadOnlyList<ModelEntry> Models { get; }
    public IReadOnlyList<PartEntry> Parts { get; }
    public IReadOnlyList<string> Warnings { get; }

    public static Catalog Empty { get; } = new(Array.Empty<ModelEntry>(), Array.Empty<string>());

    /// <summary>The part one of whose files is at <paramref name="path"/>, if it is in the library.</summary>
    public PartEntry? FindPart(string? path) =>
        path is null ? null : Parts.FirstOrDefault(p => p.Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Distinct values of a tag, sorted, with the number of models carrying each.</summary>
    public IReadOnlyList<(string Value, int Count)> TagValues(string key, Func<ModelEntry, bool>? where = null) =>
        Models.Where(m => where is null || where(m))
            .Select(m => m.Tag(key))
            .Where(v => !string.IsNullOrEmpty(v))
            .GroupBy(v => v!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count()))
            .OrderBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
