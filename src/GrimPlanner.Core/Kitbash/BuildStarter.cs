using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// Starts a build from a library model. Kits often hold several loadouts in subfolders (bolter,
/// melta, ...), and loadouts may be exported in different places, so each loadout is judged on its
/// own: the first one in assembled pose is put together automatically; otherwise the build starts
/// with the main part alone and the rest is snapped on by hand.
/// </summary>
public static class BuildStarter
{
    public sealed record Result(Build Build, string Loadout, KitLayout Layout);

    /// <param name="boundsOf">Reads a part file's bounds (slow: loads the mesh).</param>
    /// <param name="keyOf">Computes a part file's <see cref="PartIdentity"/> key.</param>
    public static Result Start(ModelEntry model, Func<string, PartBounds> boundsOf, Func<string, string> keyOf, CancellationToken cancel = default)
    {
        var main = model.MainPart ?? throw new InvalidOperationException($"model '{model.Name}' has no parts");
        var loadouts = model.Parts
            .Where(p => VariantGrouper.IsPreviewable(p.PreferredFile.Path))
            .GroupBy(LoadoutOf)
            .OrderByDescending(g => g.Contains(main))          // the main part's loadout first
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var loadout in loadouts)
        {
            cancel.ThrowIfCancellationRequested();
            var anchor = loadout.Contains(main) ? main : AnchorOf(loadout);
            if (anchor is null)
            {
                continue;
            }
            // a part that can't be read is left out instead of stopping the whole start
            var readable = new List<(PartEntry Part, PartBounds Bounds)>();
            foreach (var part in loadout.OrderByDescending(p => p == anchor))
            {
                try
                {
                    readable.Add((part, boundsOf(part.PreferredFile.Path)));
                }
                catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException or NotSupportedException)
                {
                    if (part == anchor)
                    {
                        break;
                    }
                }
            }
            if (readable.Count == 0 || readable[0].Part != anchor)
            {
                continue;
            }
            var parts = readable.Select(r => r.Part).ToList();
            var bounds = readable.Select(r => r.Bounds).ToList();
            var place = KitLayoutDetector.AutoPlace(bounds, anchor.Type == PartType.FullModel);
            if (place.Count > 1 || anchor.Type == PartType.FullModel)
            {
                return new Result(Assemble(model, parts, place, keyOf), loadout.Key, KitLayout.AssembledPose);
            }
        }
        return new Result(Assemble(model, new List<PartEntry> { main }, new[] { 0 }, keyOf), LoadoutOf(main), KitLayout.PrintLayout);
    }

    /// <summary>The top subfolder of a part inside its model ("" for the model root).</summary>
    public static string LoadoutOf(PartEntry part) => part.SubFolder.Split('/')[0];

    /// <summary>The part a loadout is built around: a complete figure, else its biggest body.</summary>
    private static PartEntry? AnchorOf(IEnumerable<PartEntry> loadout)
    {
        var parts = loadout.ToList();
        return parts.FirstOrDefault(p => p.Type == PartType.FullModel)
               ?? parts.Where(p => p.Type == PartType.Body).MaxBy(p => p.PreferredFile.SizeBytes);
    }

    private static Build Assemble(ModelEntry model, IReadOnlyList<PartEntry> parts, IReadOnlyList<int> place, Func<string, string> keyOf)
    {
        var build = new Build { Name = model.Name, ModelId = model.Id };
        BuildNode? root = null;
        foreach (var index in place)
        {
            var part = parts[index];
            var path = part.PreferredFile.Path;
            // assembled-pose parts share one coordinate space: identity keeps them where they are
            var node = build.Add(keyOf(path), path, part.Name, root);
            root ??= node;
        }
        return build;
    }
}
