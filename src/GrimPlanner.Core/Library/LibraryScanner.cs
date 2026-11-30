namespace GrimPlanner.Core.Library;

/// <summary>
/// Walks library roots and builds the <see cref="Catalog"/>. A folder becomes a model when a layout
/// rule matches its path and no folder below it matches a deeper rule; "Raven Guard/Weapons" is
/// therefore a category (its children match), while "Ultramarines/Veteran Sergeant v1.1" is a model.
/// Model files that sit outside any model end up in the "unsorted" section, one model per folder.
/// Files are only read for their size; nothing is ever written to the library.
/// </summary>
public sealed class LibraryScanner
{
    private readonly LibraryLayout _layout;
    private readonly int _maxDepth;

    public LibraryScanner(LibraryLayout layout)
    {
        _layout = layout;
        _maxDepth = layout.MaxDepth;
    }

    public Catalog Scan(IEnumerable<string> roots, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var models = new List<ModelEntry>();
        var warnings = new List<string>();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
            {
                warnings.Add($"Library folder not found: {root}");
                continue;
            }
            var result = ScanFolder(Path.GetFullPath(root), Path.GetFullPath(root), new List<string>(), progress, cancel);
            models.AddRange(result.Models);
            foreach (var group in result.Unsorted.GroupBy(f => Path.GetDirectoryName(f.Path) ?? root))
            {
                models.Add(BuildUnsorted(Path.GetFullPath(root), group.Key, group.ToList()));
            }
        }
        models.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase));
        return new Catalog(models, warnings);
    }

    private sealed record FolderResult(List<ModelEntry> Models, List<(string Path, long Size)> Unsorted);

    private FolderResult ScanFolder(string root, string folder, List<string> segments, IProgress<string>? progress, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var models = new List<ModelEntry>();
        var unsorted = new List<(string Path, long Size)>();

        if (segments.Count < _maxDepth)
        {
            foreach (var sub in SafeDirectories(folder))
            {
                var child = ScanFolder(root, sub, Append(segments, Path.GetFileName(sub)), progress, cancel);
                models.AddRange(child.Models);
                unsorted.AddRange(child.Unsorted);
            }
            foreach (var file in SafeFiles(folder))
            {
                if (!VariantGrouper.IsModelFile(file.FullName))
                {
                    continue;
                }
                var fileSegments = Append(segments, Path.GetFileNameWithoutExtension(file.Name));
                var match = _layout.Match(fileSegments);
                if (match is not null)
                {
                    models.Add(BuildFileModel(root, file, fileSegments, match));
                }
                else
                {
                    unsorted.Add((file.FullName, file.Length));
                }
            }
        }

        if (models.Count > 0)
        {
            return new FolderResult(models, unsorted);
        }
        if (segments.Count > 0 && _layout.Match(segments) is { } self)
        {
            progress?.Report(string.Join('/', segments));
            return new FolderResult(new List<ModelEntry> { BuildFolderModel(root, folder, segments, self) }, new());
        }
        if (segments.Count >= _maxDepth)
        {
            // too deep for any rule and not inside a model: list its model files as unsorted
            unsorted.AddRange(SafeFiles(folder, recursive: true)
                .Where(f => VariantGrouper.IsModelFile(f.FullName))
                .Select(f => (f.FullName, f.Length)));
        }
        return new FolderResult(models, unsorted);
    }

    private static ModelEntry BuildFolderModel(string root, string folder, List<string> segments, LayoutMatch match)
    {
        var all = SafeFiles(folder, recursive: true).ToList();
        var relative = string.Join('/', segments);
        var name = ModelName(match.Tags, segments[^1]);
        var parts = VariantGrouper.Group(folder, all.Select(f => (f.FullName, f.Length)), relative, name, CategoryOf(match.Tags), SectionOf(match.Tags));
        return Finish(new ModelEntry
        {
            Id = relative,
            Name = name,
            RootPath = root,
            RelativePath = relative,
            FullPath = folder,
            IsSingleFile = false,
            Tags = match.Tags,
            Parts = parts,
            Images = all.Where(f => VariantGrouper.KindOf(f.FullName) == FileKind.Image).Select(f => f.FullName).ToList(),
            Attachments = all.Where(f => VariantGrouper.KindOf(f.FullName) is FileKind.Slicer or FileKind.Document)
                .Select(f => f.FullName).ToList(),
        });
    }

    private static ModelEntry BuildFileModel(string root, FileInfo file, List<string> segments, LayoutMatch match)
    {
        var relative = string.Join('/', segments.Take(segments.Count - 1).Append(file.Name));
        var name = ModelName(match.Tags, VariantGrouper.DisplayName(file.FullName));
        var parts = VariantGrouper.Group(file.DirectoryName!, new[] { (file.FullName, file.Length) }, relative, name, CategoryOf(match.Tags), SectionOf(match.Tags));
        return Finish(new ModelEntry
        {
            Id = relative,
            Name = name,
            RootPath = root,
            RelativePath = relative,
            FullPath = file.FullName,
            IsSingleFile = true,
            Tags = match.Tags,
            Parts = parts,
        });
    }

    private static ModelEntry BuildUnsorted(string root, string folder, List<(string Path, long Size)> files)
    {
        var relative = Path.GetRelativePath(root, folder).Replace('\\', '/');
        if (relative == ".")
        {
            relative = string.Empty;
        }
        var id = $"unsorted:{relative}";
        var parts = VariantGrouper.Group(folder, files, id, section: Sections.Unsorted);
        return Finish(new ModelEntry
        {
            Id = id,
            Name = relative.Length == 0 ? Path.GetFileName(root) : relative,
            RootPath = root,
            RelativePath = relative,
            FullPath = folder,
            IsSingleFile = false,
            Tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [TagKeys.Section] = Sections.Unsorted },
            Parts = parts,
        });
    }

    private static ModelEntry Finish(ModelEntry model)
    {
        foreach (var part in model.Parts)
        {
            part.Model = model;
        }
        return model;
    }

    private static string CategoryOf(IReadOnlyDictionary<string, string> tags) =>
        tags.TryGetValue(TagKeys.Category, out var category) ? category : string.Empty;

    private static string SectionOf(IReadOnlyDictionary<string, string> tags) =>
        tags.TryGetValue(TagKeys.Section, out var section) ? section : string.Empty;

    /// <summary>Named characters read better as "Character · Variant" than by the variant folder alone.</summary>
    private static string ModelName(IReadOnlyDictionary<string, string> tags, string fallback)
    {
        if (tags.TryGetValue(TagKeys.Character, out var character) && tags.TryGetValue(TagKeys.Variant, out var variant))
        {
            return $"{character} · {variant}";
        }
        return tags.TryGetValue(TagKeys.Model, out var model) ? VariantGrouper.Tidy(model) : fallback;
    }

    private static List<string> Append(List<string> segments, string value) => new(segments) { value };

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<FileInfo> SafeFiles(string folder, bool recursive = false)
    {
        try
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            return new DirectoryInfo(folder).EnumerateFiles("*", option)
                .OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return Array.Empty<FileInfo>();
        }
    }
}
