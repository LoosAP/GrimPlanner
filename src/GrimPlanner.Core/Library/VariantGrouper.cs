using System.Text.RegularExpressions;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Library;

/// <summary>
/// Groups the files of a model into parts: "Grisk Warboss body.stl" and
/// "Grisk Warboss body Supported.stl" are one part with two versions; slicer files
/// (.lys, .chitubox, ...) and pictures are kept aside as attachments. Version folders
/// ("Presuport", "Pre-supported STLs", "80%") are not part of the name: a file in one joins the
/// file of the same name outside it.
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
        { "supported", "sup", "presupported", "prs", "ps", "supports", "pres" };
    /// <summary>Words that mean "plain version" on their own; dropped from the grouping key.</summary>
    private static readonly HashSet<string> UnsupportedWords = new(StringComparer.Ordinal)
        { "unsupported", "nonsupported", "unsup" };
    /// <summary>"non"/"no" only mean "plain version" next to a supported word ("Non-supported").</summary>
    private static readonly HashSet<string> NotSupportedWords = new(StringComparer.Ordinal) { "non", "no" };
    private static readonly HashSet<string> HeadlessWords = new(StringComparer.Ordinal) { "headless", "hless" };
    private static readonly HashSet<string> FolderNoise = new(StringComparer.Ordinal)
        { "stl", "stls", "files", "file", "lys", "chitubox", "parts", "pre" };
    /// <summary>
    /// Words that mark a copy at another size: in a folder anywhere ("Heads Resized"), in a file name only
    /// as its last word ("Legs_1A_RESIZED", "abattoir_reduced", not "Scaled Cloak").
    /// </summary>
    private static readonly HashSet<string> ScaleWords = new(StringComparer.Ordinal) { "scaled", "rescaled", "reduced", "resized" };
    /// <summary>Words a scale folder may hold besides its percentage: "Original 100%", "Scale 80%".</summary>
    private static readonly HashSet<string> ScaleFolderWords = new(StringComparer.Ordinal) { "original", "scale", "size" };
    /// <summary>A percentage: "100%", "80 %", "80percent"; not the "3%" of a URL-encoded "%C3%A9".</summary>
    private static readonly Regex Percent = new(@"(?<![\p{L}\p{N}])\d+\s?(%|percent)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// "supported", "PRES", and the misspellings found in real libraries: "Presuport", "PRESUPPORT",
    /// "presupports" (any word starting with "presup").
    /// </summary>
    private static bool IsSupportedWord(string token) =>
        SupportedWords.Contains(token) || token.StartsWith("presup", StringComparison.Ordinal);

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
    /// <param name="section">The model's section tag, if any: tools get no part types, and neither tools
    /// nor unsorted files are read as complete figures.</param>
    public static List<PartEntry> Group(string modelRoot, IEnumerable<(string Path, long Size)> files, string idPrefix, string modelName = "", string category = "", string section = "")
    {
        var found = new List<(string Path, long Size, string SubFolder, VersionKey Version)>();
        var folders = new Dictionary<string, FolderReading>(StringComparer.Ordinal);
        foreach (var (path, size) in files)
        {
            if (IsModelFile(path))
            {
                var subFolder = RelativeFolder(modelRoot, path);
                found.Add((path, size, subFolder, VersionOf(path, subFolder, folders)));
            }
        }
        // a supported file in "PRESUPPORT free" joins its plain partner at the model root, but only
        // when no plain file sits under the folder's other words ("free")
        var plainKeys = found.Where(f => f.Version.Kind != VariantKind.Supported).Select(f => f.Version.Key).ToHashSet(StringComparer.Ordinal);

        var groups = new Dictionary<string, List<(string Path, long Size, VariantKind Kind, string SubFolder, bool ScaleMarked)>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (path, size, subFolder, version) in found)
        {
            var key = version.Kind == VariantKind.Supported && !plainKeys.Contains(version.Key) && plainKeys.Contains(version.LooseKey)
                ? version.LooseKey
                : version.Key;
            if (!groups.TryGetValue(key, out var list))
            {
                groups[key] = list = new();
                order.Add(key);
            }
            list.Add((path, size, version.Kind, subFolder, version.ScaleMarked));
        }

        var drafts = new List<PartDraft>();
        foreach (var key in order)
        {
            // a scale copy is a version only next to a file at the original size; alone it is the part
            var group = groups[key];
            var hasOriginal = group.Any(m => !m.ScaleMarked);
            var members = group
                .Select(m => new PartFile(m.Path, hasOriginal && m.ScaleMarked ? VariantKind.Scaled : m.Kind, m.Size))
                .OrderBy(m => m.Kind)
                .ThenBy(m => m.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var main = members[0];
            var subFolder = group.First(m => m.Path == main.Path).SubFolder;
            var fileName = Path.GetFileName(main.Path);
            var (type, keywords) = PartClassifier.Classify(fileName, subFolder, modelName, category, section);
            var ownType = PartClassifier.Classify(fileName, string.Empty).Type;
            drafts.Add(new PartDraft(key, subFolder, members, type, keywords, ownType));
        }

        if (section is not (Sections.Tools or Sections.Unsorted))
        {
            // complete figures say nothing in their names ("1.stl" .. "8.stl" next to "torso2.stl", "head1.stl"):
            // a nameless file at least twice the size of every figure part that names itself is a whole
            // miniature, and so is the only file of a model. Bases are no yardstick: a nameless file next to
            // "base 32mm" says nothing. Nor is a model with a vehicle part: next to "AB_Bike_r" and its
            // rider, a big nameless "Sidecar_And_HB" is more vehicle, not a figure.
            var hasVehicle = drafts.Any(d => d.OwnType == PartType.Vehicle);
            var largestNamed = hasVehicle ? 0 : drafts.Where(d => FigurePartTypes.Contains(d.OwnType) && IsPreviewable(d.Files[0].Path)).Select(d => d.Files[0].SizeBytes).DefaultIfEmpty(0).Max();
            for (var i = 0; i < drafts.Count; i++)
            {
                var draft = drafts[i];
                if (draft.Type != PartType.Other || !IsPreviewable(draft.Files[0].Path))
                {
                    continue;
                }
                var dwarfsTheNamed = largestNamed > 0 && draft.Files[0].SizeBytes >= 2 * largestNamed;
                if (dwarfsTheNamed || drafts.Count == 1)
                {
                    drafts[i] = draft with { Type = PartType.FullModel };
                }
            }
        }

        return drafts.Select(d => new PartEntry
        {
            Id = $"{idPrefix}#{d.Key}",
            Name = DisplayName(d.Files[0].Path),
            Type = d.Type,
            SubFolder = d.SubFolder,
            Files = d.Files,
            Keywords = d.Keywords,
        }).ToList();
    }

    /// <param name="OwnType">The type the file name alone gives.</param>
    private sealed record PartDraft(string Key, string SubFolder, List<PartFile> Files, PartType Type, IReadOnlyList<string> Keywords, PartType OwnType);

    /// <summary>Parts of a figure, the yardstick for a nameless complete figure.</summary>
    private static readonly HashSet<PartType> FigurePartTypes = new()
        { PartType.Head, PartType.Body, PartType.Legs, PartType.Arm, PartType.Weapon, PartType.Backpack, PartType.Pauldron };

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

    /// <summary>
    /// True for a folder that only says which version its files are: "Supported", "Presuport",
    /// "Pre-supported STLs", "Non-supported STLs", "100%", "Original 100%". Such a folder is not a
    /// loadout, and its files join the files of the same name outside it.
    /// </summary>
    public static bool IsVersionFolder(string folder)
    {
        var reading = ReadFolder(folder);
        return reading.Marked && reading.Kept.Count == 0;
    }

    /// <param name="Key">Grouping key: the folders and the name without version words.</param>
    /// <param name="LooseKey">The key with supported folders left out whole: "PRESUPPORT free/PRES_torso" gives "torso".</param>
    /// <param name="Kind">The version the words say (a scale copy is decided per group, see <see cref="Group"/>).</param>
    /// <param name="ScaleMarked">The name or a folder marks a copy at another size.</param>
    private sealed record VersionKey(string Key, string LooseKey, VariantKind Kind, bool ScaleMarked);

    /// <param name="Kept">The folder's words that are not version words.</param>
    /// <param name="Supported">The folder holds supported files ("Presuport", not "Alts no presupports").</param>
    /// <param name="Scaled">The folder holds copies at another size ("80%", "Original 100%", "Heads 80%").</param>
    /// <param name="Marked">The folder names a version of any kind.</param>
    private sealed record FolderReading(List<string> Kept, bool Supported, bool Scaled, bool Marked);

    private static FolderReading ReadFolder(string folder)
    {
        var percent = Percent.IsMatch(folder);
        var tokens = TextTokens.Split(Percent.Replace(folder, " "));
        var mentionsSupport = tokens.Any(IsSupportedWord);
        var mentionsPlain = tokens.Any(UnsupportedWords.Contains);
        var negated = mentionsSupport && tokens.Any(NotSupportedWords.Contains);
        var scaled = percent || tokens.Any(ScaleWords.Contains);
        var kept = tokens.Where(t => !IsSupportedWord(t)
                                     && !UnsupportedWords.Contains(t)
                                     && !ScaleWords.Contains(t)
                                     && !(negated && NotSupportedWords.Contains(t))
                                     && !FolderNoise.Contains(t)).ToList();
        // "80%", "Original 100%": the whole folder is about size, so it names nothing else;
        // "Heads 80%" still names the heads
        if (scaled && kept.All(ScaleFolderWords.Contains))
        {
            kept.Clear();
        }
        return new FolderReading(kept, mentionsSupport && !negated, scaled, mentionsSupport || mentionsPlain || scaled);
    }

    /// <param name="folders">Readings of the folder names seen so far in this model.</param>
    private static VersionKey VersionOf(string path, string subFolder, Dictionary<string, FolderReading> folders)
    {
        var kind = VariantKind.Standard;
        var scaled = false;
        var folderParts = new List<string>();
        var looseParts = new List<string>();
        foreach (var folder in subFolder.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!folders.TryGetValue(folder, out var reading))
            {
                folders[folder] = reading = ReadFolder(folder);
            }
            if (reading.Supported)
            {
                kind = VariantKind.Supported;
            }
            scaled |= reading.Scaled;
            if (reading.Kept.Count > 0)
            {
                folderParts.Add(string.Join(' ', reading.Kept));
                if (!reading.Supported)
                {
                    looseParts.Add(string.Join(' ', reading.Kept));
                }
            }
        }

        var stem = Path.GetFileNameWithoutExtension(path);
        var nameTokens = TextTokens.Split(Percent.Replace(stem, " "));
        var nameNegated = nameTokens.Any(NotSupportedWords.Contains) && nameTokens.Any(IsSupportedWord);
        // the name's last word, past version words ("Legs_1A_RESIZED_supported"), marks a scale copy,
        // unless it is the whole name ("Resized.stl")
        bool IsNameWord(string t) => !IsSupportedWord(t) && !HeadlessWords.Contains(t) && !UnsupportedWords.Contains(t)
                                     && !(nameNegated && NotSupportedWords.Contains(t));
        var last = nameTokens.FindLastIndex(IsNameWord);
        var scaleWord = last >= 0 && ScaleWords.Contains(nameTokens[last]) && nameTokens.Count(IsNameWord) > 1 ? last : -1;
        scaled |= Percent.IsMatch(stem) || scaleWord >= 0;
        if (!nameNegated && nameTokens.Any(IsSupportedWord))
        {
            kind = VariantKind.Supported;
        }
        if (kind == VariantKind.Standard && nameTokens.Any(HeadlessWords.Contains))
        {
            kind = VariantKind.Headless;
        }
        var nameKept = nameTokens.Where((t, i) => !IsSupportedWord(t) && !HeadlessWords.Contains(t)
                                                  && !UnsupportedWords.Contains(t)
                                                  && i != scaleWord
                                                  && !(nameNegated && NotSupportedWords.Contains(t))).ToList();
        var name = string.Join(' ', nameKept);
        return new VersionKey(string.Join('/', folderParts.Append(name)), string.Join('/', looseParts.Append(name)), kind, scaled);
    }
}
