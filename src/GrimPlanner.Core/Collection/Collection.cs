using GrimPlanner.Core.Army;
using GrimPlanner.Core.Painting;

namespace GrimPlanner.Core.Collection;

/// <summary>How far a model has come, from wanting it to a painted miniature on the shelf.</summary>
public enum CollectionStatus
{
    Planned,
    Printed,
    Built,
    Painted,
}

/// <summary>Where one unit of a list stands, and what it still needs.</summary>
/// <param name="Next">"model" (no library model stands for it yet), "print", "build", "paint", or null when painted.</param>
public sealed record UnitProgress(Guid UnitId, string Unit, CollectionStatus? Status, string? Next);

/// <summary>What an army list still needs: models to choose, print, build and paint.</summary>
public static class ArmyProgress
{
    /// <param name="modelStatus">The collection status of a library model, or null when it has none.</param>
    /// <param name="modelOfBuild">The library model a saved build was started from, if any.</param>
    public static IReadOnlyList<UnitProgress> For(ArmyList list, Func<string, CollectionStatus?> modelStatus, Func<Guid, string?>? modelOfBuild = null)
    {
        var progress = new List<UnitProgress>();
        foreach (var unit in list.Units)
        {
            // the unit's own status wins (ten Intercessors may be further along than the one sculpt
            // that stands for them); otherwise the linked model's, or the model its build came from
            var model = unit.ModelId ?? (unit.BuildId is { } build ? modelOfBuild?.Invoke(build) : null);
            var status = unit.Status ?? (model is not null ? modelStatus(model) ?? CollectionStatus.Planned : null);
            var next = status switch
            {
                null => "model",
                CollectionStatus.Planned => "print",
                CollectionStatus.Printed => "build",
                CollectionStatus.Built => "paint",
                _ => null,
            };
            progress.Add(new UnitProgress(unit.Id, unit.Name, status, next));
        }
        return progress;
    }

    /// <summary>Painted units out of all units.</summary>
    public static (int Painted, int Total) Summary(IReadOnlyList<UnitProgress> progress) =>
        (progress.Count(p => p.Status == CollectionStatus.Painted), progress.Count);
}

/// <summary>A paint to buy, or a paint id the catalogue no longer knows.</summary>
public sealed record ShoppingItem(string PaintId, Paint? Paint);

/// <summary>Paints the guides need that are not in the user's inventory.</summary>
public static class ShoppingList
{
    public static IReadOnlyList<ShoppingItem> For(IEnumerable<string> needed, IReadOnlySet<string> owned, PaintCatalog catalog) =>
        needed
            .Where(id => !string.IsNullOrEmpty(id) && !owned.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .Select(id => new ShoppingItem(id, catalog.Find(id)))
            .OrderBy(item => item.Paint is null)
            .ThenBy(item => item.Paint?.Brand, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Paint?.Name ?? item.PaintId, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
