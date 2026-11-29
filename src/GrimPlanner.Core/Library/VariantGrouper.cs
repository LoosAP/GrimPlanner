using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Groups the files of a model into parts: "Grisk Warboss body.stl" and
/// "Grisk Warboss body Supported.stl" are one part with two versions; slicer files
/// (.lys, .chitubox, ...) and pictures are kept aside as attachments.
/// </summary>
public static class VariantGrouper
{
    private static readonly HashSet<string> ModelExtensions = new(StringComparer.OrdinalIgnoreCase) { ".stl", ".obj", ".3mf" };
    private static readonly HashSet<string> SlicerExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".lys", ".chitubox", ".ctb", ".cbddlp", ".goo", ".photon", ".pwmx", ".pwma", ".prz", ".gcode", ".bgcode" };
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp" };
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".txt", ".md", ".html", ".htm", ".rtf" };

    private static readonly HashSet<string> SupportedWords = new(StringComparer.Ordinal)
        { "supported", "sup", "presupported", "prs", "ps", "supports" };
    /// <summary>Words that mean "plain version" on their own; dropped from the grouping key.</summary>
    private static readonly HashSet<string> UnsupportedWords = new(StringComparer.Ordinal)
        { "unsupported", "nonsupported", "unsup" };
    /// <summary>"non"/"no" only mean "plain version" next to a supported word ("Non-supported").</summary>
    private static readonly HashSet<string> NotSupportedWords = new(StringComparer.Ordinal) { "non", "no" };
    private static readonly HashSet<string> HeadlessWords = new(StringComparer.Ordinal) { "headless", "hless" };
    private static readonly HashSet<string> FolderNoise = new(StringComparer.Ordinal)
        { "stl", "stls", "files", "file", "lys", "chitubox", "parts", "pre" };

    public static FileKind KindOf(string path)
    {
        var extension = Path.GetExtension(path);
        if (ModelExtensions.Contains(extension)) return FileKind.Model;
        if (SlicerExtensions.Contains(extension)) return FileKind.Slicer;
        if (ImageExtensions.Contains(extension)) return FileKind.Image;
        if (DocumentExtensions.Contains(extension)) return FileKind.Document;
        return FileKind.Other;
    }

    public static bool IsModelFile(string path) => KindOf(path) == FileKind.Model;

    /// <summary>Files the 3D preview can open (STL, OBJ, 3MF).</summary>
    public static bool IsPreviewable(string path) => GrimPlanner.Core.Mesh.MeshFiles.CanRead(path);

    /// <param name="modelRoot">Folder of the model (or the folder holding a single-file model).</param>
    /// <param name="files">Model files with their sizes, full paths.</param>
    /// <param name="idPrefix">Prefix for part ids (the model id).</param>
    /// <param name="modelName">The model's name, a hint for parts whose own name says nothing.</param>
    /// <param name="category">The model's library category tag, if any (see <see cref="PartClassifier.Classify"/>).</param>
    public static List<PartEntry> Group(string modelRoot, IEnumerable<(string Path, long Size)> files, string idPrefix, string modelName = "", string category = "")
    {
        var groups = new Dictionary<string, List<(string Path, long Size, VariantKind Kind, string SubFolder)>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (path, size) in files)
        {
            if (!IsModelFile(path))
            {
                continue;
            }
            var subFolder = RelativeFolder(modelRoot, path);
            var (key, kind) = KeyOf(path, subFolder);
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = new();
                order.Add(key);
            }
            list.Add((path, size, kind, subFolder));
        }

        var parts = new List<PartEntry>();
        foreach (var key in order)
        {
            var members = groups[key]
                .OrderBy(m => m.Kind)
                .ThenBy(m => m.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var main = members[0];
            var (type, keywords) = PartClassifier.Classify(Path.GetFileName(main.Path), main.SubFolder, modelName, category);
            parts.Add(new PartEntry
            {
                Id = $"{idPrefix}#{key}",
                Name = DisplayName(main.Path),
                Type = type,
                SubFolder = main.SubFolder,
                Files = members.Select(m => new PartFile(m.Path, m.Kind, m.Size)).ToList(),
                Keywords = keywords,
            });
        }
        return parts;
    }

    public static string DisplayName(string path)
    {
        var stem = Tidy(Path.GetFileNameWithoutExtension(path));
        return stem.Length == 0 ? Path.GetFileName(path) : stem;
    }

    /// <summary>"Hound_Plasma+Cannon  R" -> "Hound Plasma Cannon R".</summary>
    public static string Tidy(string text)
    {
        var tidy = text.Replace('_', ' ').Replace('+', ' ').Trim();
        while (tidy.Contains("  ", StringComparison.Ordinal))
        {
            tidy = tidy.Replace("  ", " ", StringComparison.Ordinal);
        }
        return tidy;
    }

    internal static string RelativeFolder(string modelRoot, string path)
    {
        var folder = Path.GetDirectoryName(path) ?? modelRoot;
        var relative = Path.GetRelativePath(modelRoot, folder).Replace('\\', '/');
        return relative == "." ? string.Empty : relative;
    }

    /// <summary>Grouping key with the version words removed, and the version kind.</summary>
    internal static (string Key, VariantKind Kind) KeyOf(string path, string subFolder)
    {
        var kind = VariantKind.Standard;
        var folderParts = new List<string>();
        foreach (var folder in subFolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var tokens = TextTokens.Split(folder);
            var mentionsSupport = tokens.Any(SupportedWords.Contains);
            var negated = mentionsSupport && tokens.Any(NotSupportedWords.Contains);
            if (mentionsSupport && !negated)
            {
                kind = VariantKind.Supported;
            }
            var kept = tokens.Where(t => !SupportedWords.Contains(t)
                                         && !UnsupportedWords.Contains(t)
                                         && !(negated && NotSupportedWords.Contains(t))
                                         && !FolderNoise.Contains(t)).ToList();
            if (kept.Count > 0)
            {
                folderParts.Add(string.Join(' ', kept));
            }
        }

        var nameTokens = TextTokens.Split(Path.GetFileNameWithoutExtension(path));
        var nameNegated = nameTokens.Any(NotSupportedWords.Contains) && nameTokens.Any(SupportedWords.Contains);
        if (!nameNegated && nameTokens.Any(SupportedWords.Contains))
        {
            kind = VariantKind.Supported;
        }
        if (kind == VariantKind.Standard && nameTokens.Any(HeadlessWords.Contains))
        {
            kind = VariantKind.Headless;
        }
        var nameKept = nameTokens.Where(t => !SupportedWords.Contains(t) && !HeadlessWords.Contains(t)
                                             && !UnsupportedWords.Contains(t)
                                             && !(nameNegated && NotSupportedWords.Contains(t))).ToList();
        var key = string.Join('/', folderParts.Append(string.Join(' ', nameKept)));
        return (key, kind);
    }
}
