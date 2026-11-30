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
    public sealed record Result(Build Build, string Loadout, KitLayout Layout)
    {
        /// <summary>
        /// Parts of the loadout that were not placed: alternatives ("CAPE B"), optional extras, parts
        /// sharing the space of a placed one, or parts lying away from the figure. The builder names
        /// them so the user can add them.
        /// </summary>
        public IReadOnlyList<string> LeftOut { get; init; } = Array.Empty<string>();
    }

    /// <summary>
    /// The loadouts (top sub-folders) a build can start from, in the order <see cref="Start"/> tries
    /// them: the main part's loadout first, then by name. A folder counts only when it holds a
    /// figure to build around (the main part, a complete figure or a body): "Arms", "Weapons" or
    /// a folder of helmets are parts to add, not loadouts.
    /// </summary>
    public static IReadOnlyList<string> Loadouts(ModelEntry model) =>
        LoadoutGroups(model).Where(g => (model.MainPart is { } main && g.Contains(main)) || AnchorOf(g) is not null).Select(g => g.Key).ToList();

    private static List<IGrouping<string, PartEntry>> LoadoutGroups(ModelEntry model)
    {
        var main = model.MainPart;
        return model.Parts
            .Where(p => VariantGrouper.IsPreviewable(p.PreferredFile.Path))
            .GroupBy(LoadoutOf)
            .OrderByDescending(g => main is not null && g.Contains(main))          // the main part's loadout first
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <param name="boundsOf">Reads a part file's bounds (slow: loads the mesh).</param>
    /// <param name="keyOf">Computes a part file's <see cref="PartIdentity"/> key.</param>
    /// <param name="onlyLoadout">Start from this loadout only (one of <see cref="Loadouts"/>); null tries them all in order.</param>
    public static Result Start(ModelEntry model, Func<string, PartBounds> boundsOf, Func<string, string> keyOf, CancellationToken cancel = default, string? onlyLoadout = null)
    {
        var main = model.MainPart ?? throw new InvalidOperationException($"model '{model.Name}' has no parts");
        var loadouts = LoadoutGroups(model);
        if (onlyLoadout is not null)
        {
            if (!Loadouts(model).Contains(onlyLoadout))
            {
                throw new ArgumentException($"model '{model.Name}' has no loadout '{onlyLoadout}'", nameof(onlyLoadout));
            }
            loadouts = loadouts.Where(g => g.Key == onlyLoadout).ToList();
            // a chosen loadout that is not in assembled pose starts with its own anchor, not the model's main part
            main = loadouts[0].Contains(main) ? main : AnchorOf(loadouts[0])!;
        }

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
                // alternatives and optional parts stay out; the builder names them
                var skipped = place.Count > 1 ? parts.Where((_, i) => !place.Contains(i)).Select(p => p.Name).ToList() : new List<string>();
                return new Result(Assemble(model, parts, place, keyOf), loadout.Key, KitLayout.AssembledPose) { LeftOut = skipped };
            }
            // most of the loadout in place, a few parts elsewhere: build the figure, name the rest
            if (KitLayoutDetector.CoreGroup(bounds) is { } core)
            {
                var coreParts = core.Select(i => parts[i]).ToList();
                var corePlace = KitLayoutDetector.PartsToPlace(core.Select(i => bounds[i]).ToList());
                var leftOut = parts.Where((_, i) => !core.Contains(i)).Select(p => p.Name).ToList();
                return new Result(Assemble(model, coreParts, corePlace, keyOf), loadout.Key, KitLayout.AssembledPose) { LeftOut = leftOut };
            }
        }
        return new Result(Assemble(model, new List<PartEntry> { main }, new[] { 0 }, keyOf), LoadoutOf(main), KitLayout.PrintLayout);
    }

    /// <summary>
    /// The top subfolder of a part inside its model ("" for the model root). Version folders
    /// ("Presuport", "Non-supported STLs", "80%") are skipped: they hold copies, not a loadout.
    /// </summary>
    public static string LoadoutOf(PartEntry part) =>
        part.SubFolder.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(f => !VariantGrouper.IsVersionFolder(f)) ?? string.Empty;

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
