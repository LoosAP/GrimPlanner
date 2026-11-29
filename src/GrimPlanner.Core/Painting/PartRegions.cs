using System.Numerics;

namespace GrimPlanner.Core.Painting;

/// <summary>What a painted area of a part is; a chapter scheme gives each role its paints.</summary>
public enum RegionRole
{
    Armour,
    Trim,
    Lens,
    Metal,
    Weapon,
    Cloth,
    Leather,
    Skin,
    Hair,
    Gem,
    Icon,
    Base,
    Detail,
}

/// <summary>One area of a part, found by <see cref="RegionFinder"/>.</summary>
public sealed record PaintRegion(RegionRole Role, float Area, Vector3 Centroid, Vector3 Normal);

/// <summary>
/// The painting regions of one part file: a region index for every vertex of the part's working
/// mesh (the reduced copy the builder keeps for clicking) and a role per region. Saved per part key,
/// like sockets, so roles fixed once apply in every build.
/// </summary>
public sealed class PartRegions
{
    /// <summary>Most regions a part can have; small ones are merged until it fits.</summary>
    public const int MaxRegions = 96;

    public required int VertexCount { get; init; }
    /// <summary>Region index per working-mesh vertex.</summary>
    public required ushort[] VertexRegion { get; init; }
    public required List<PaintRegion> Regions { get; init; }

    /// <summary>
    /// Stand-in regions for a part that was never split: one region with the given role. Enough for
    /// a painting guide or a shopping list; not for colouring a mesh (it has no vertices).
    /// </summary>
    public static PartRegions Single(RegionRole role) => new()
    {
        VertexCount = 0,
        VertexRegion = Array.Empty<ushort>(),
        Regions = new List<PaintRegion> { new(role, 1, Vector3.Zero, Vector3.UnitZ) },
    };

    /// <summary>True when the regions were made for a working mesh with this many vertices.</summary>
    public bool Fits(int vertexCount) => VertexCount == vertexCount && VertexRegion.Length == vertexCount;

    public PartRegions WithRole(int region, RegionRole role)
    {
        var regions = Regions.ToList();
        regions[region] = regions[region] with { Role = role };
        return new PartRegions { VertexCount = VertexCount, VertexRegion = VertexRegion, Regions = regions };
    }

    /// <summary>Checks data read from disk or a unit file before it is used as indices.</summary>
    public void Validate()
    {
        if (VertexRegion is null || Regions is null || VertexRegion.Length != VertexCount)
        {
            throw new FormatException("part regions: vertex count does not match");
        }
        if (Regions.Count is 0 or > MaxRegions)
        {
            throw new FormatException($"part regions: {Regions.Count} regions (1..{MaxRegions} allowed)");
        }
        foreach (var region in VertexRegion)
        {
            if (region >= Regions.Count)
            {
                throw new FormatException($"part regions: vertex points to region {region}, but there are {Regions.Count}");
            }
        }
        if (Regions.Any(r => r is null || !Enum.IsDefined(r.Role)))
        {
            throw new FormatException("part regions: unknown role");
        }
    }
}
