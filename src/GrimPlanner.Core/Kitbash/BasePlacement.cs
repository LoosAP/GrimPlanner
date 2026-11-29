using System.Numerics;

namespace GrimPlanner.Core.Kitbash;

/// <summary>Stands a figure on a base: the base goes under the middle of the figure's footprint, its top at the figure's lowest point.</summary>
public static class BasePlacement
{
    /// <summary>
    /// How far to move the base (build space) so its top centre meets the bottom centre of the figure.
    /// Both boxes are in build space.
    /// </summary>
    public static Vector3 ShiftFor(PartBounds figure, PartBounds baseBounds)
    {
        var target = new Vector3((figure.Min.X + figure.Max.X) / 2, (figure.Min.Y + figure.Max.Y) / 2, figure.Min.Z);
        var top = new Vector3((baseBounds.Min.X + baseBounds.Max.X) / 2, (baseBounds.Min.Y + baseBounds.Max.Y) / 2, baseBounds.Max.Z);
        return target - top;
    }

    /// <summary>Points this close above the lowest point count as standing on the ground.</summary>
    public const float GroundMm = 3f;

    /// <summary>
    /// The figure's footprint as a box: the points within <see cref="GroundMm"/> of its lowest
    /// point, so a spear tip or a cloak edge higher up doesn't move the centre.
    /// </summary>
    public static PartBounds Footprint(IReadOnlyCollection<Vector3> figure)
    {
        var lowest = figure.Min(p => p.Z);
        return Union(figure.Where(p => p.Z <= lowest + GroundMm).Select(p => new PartBounds("", p, p)), "footprint");
    }

    /// <summary>The build-space box of a part box moved by a node's world transform (all eight corners).</summary>
    public static PartBounds WorldBounds(PartBounds local, Matrix4x4 world)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? local.Min.X : local.Max.X, (i & 2) == 0 ? local.Min.Y : local.Max.Y, (i & 4) == 0 ? local.Min.Z : local.Max.Z);
            var p = Vector3.Transform(corner, world);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return new PartBounds(local.Name, min, max);
    }

    /// <summary>One box around several.</summary>
    public static PartBounds Union(IEnumerable<PartBounds> boxes, string name = "")
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var b in boxes)
        {
            min = Vector3.Min(min, b.Min);
            max = Vector3.Max(max, b.Max);
        }
        return new PartBounds(name, min, max);
    }
}
