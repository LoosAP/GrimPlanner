using System.Numerics;

namespace GrimPlanner.Core.Kitbash;

/// <summary>How a kit's designer exported its parts, which decides what can be assembled automatically.</summary>
public enum KitLayout
{
    /// <summary>Parts are spread out for printing; they need sockets or hand placement.</summary>
    PrintLayout,
    /// <summary>Parts sit where they belong on the finished figure; loading them is assembling them.</summary>
    AssembledPose,
}

/// <summary>A part's box in its own file coordinates.</summary>
public sealed record PartBounds(string Name, Vector3 Min, Vector3 Max)
{
    public Vector3 Size => Max - Min;
    public float Diagonal => Size.Length();

    public bool Touches(PartBounds other, float tolerance) =>
        Min.X - tolerance <= other.Max.X && other.Min.X - tolerance <= Max.X
        && Min.Y - tolerance <= other.Max.Y && other.Min.Y - tolerance <= Max.Y
        && Min.Z - tolerance <= other.Max.Z && other.Min.Z - tolerance <= Max.Z;

    public bool Contains(Vector3 point, float tolerance) =>
        point.X >= Min.X - tolerance && point.X <= Max.X + tolerance
        && point.Y >= Min.Y - tolerance && point.Y <= Max.Y + tolerance
        && point.Z >= Min.Z - tolerance && point.Z <= Max.Z + tolerance;

    /// <summary>Overlap volume divided by the union volume (1 = the same box).</summary>
    public float OverlapRatio(PartBounds other)
    {
        var low = Vector3.Max(Min, other.Min);
        var high = Vector3.Min(Max, other.Max);
        var overlap = Vector3.Max(high - low, Vector3.Zero);
        var shared = overlap.X * overlap.Y * overlap.Z;
        var union = Volume(this) + Volume(other) - shared;
        return union <= 0 ? 0 : shared / union;
    }

    private static float Volume(PartBounds b) => MathF.Max(b.Size.X, 0) * MathF.Max(b.Size.Y, 0) * MathF.Max(b.Size.Z, 0);
}

public static class KitLayoutDetector
{
    private const float TouchToleranceMm = 1.5f;

    /// <summary>
    /// Assembled pose when nearly all parts touch each other and together are not much bigger than
    /// the largest part; otherwise a print layout. Measured on the real library: assembled kits
    /// overlap tightly, print layouts spread parts tens of millimetres apart. Parts that are each
    /// centred on the origin also count as a print layout: they carry no placement at all.
    /// Run it per loadout (a kit's subfolder), since loadouts can be exported in different places.
    /// </summary>
    public static KitLayout Detect(IReadOnlyList<PartBounds> parts)
    {
        if (parts.Count < 2)
        {
            return KitLayout.AssembledPose;
        }
        var centred = parts.Count(p => MathF.Abs((p.Min.X + p.Max.X) / 2) < TouchToleranceMm && MathF.Abs((p.Min.Y + p.Max.Y) / 2) < TouchToleranceMm);
        if (parts.Count >= 3 && centred == parts.Count)
        {
            return KitLayout.PrintLayout;
        }

        var largest = parts.Max(p => p.Diagonal);
        var unionMin = parts.Aggregate(new Vector3(float.MaxValue), (m, p) => Vector3.Min(m, p.Min));
        var unionMax = parts.Aggregate(new Vector3(float.MinValue), (m, p) => Vector3.Max(m, p.Max));
        var compact = (unionMax - unionMin).Length() <= largest * 1.6f;
        var connected = LargestGroup(parts) >= parts.Count * 0.8;
        return compact && connected ? KitLayout.AssembledPose : KitLayout.PrintLayout;
    }

    /// <summary>
    /// Which parts of a loadout to put into a new build automatically: just the main part when it is
    /// the complete figure, all non-duplicate parts when the loadout is in assembled pose, nothing
    /// else (print layouts are assembled by hand). Index 0 must be the main part.
    /// </summary>
    public static IReadOnlyList<int> AutoPlace(IReadOnlyList<PartBounds> loadout, bool mainIsCompleteFigure)
    {
        if (loadout.Count == 0)
        {
            return Array.Empty<int>();
        }
        if (mainIsCompleteFigure)
        {
            return new[] { 0 };
        }
        return Detect(loadout) == KitLayout.AssembledPose ? PartsToPlace(loadout) : new[] { 0 };
    }

    /// <summary>
    /// For an assembled-pose kit: which parts to place, skipping alternatives that occupy the same
    /// space as a part already chosen (kits often ship several versions of a torso or a head).
    /// The first part should be the model's main part.
    /// </summary>
    public static IReadOnlyList<int> PartsToPlace(IReadOnlyList<PartBounds> parts, double sameSpaceRatio = 0.8)
    {
        var chosen = new List<int>();
        for (var i = 0; i < parts.Count; i++)
        {
            if (chosen.All(c => parts[c].OverlapRatio(parts[i]) < sameSpaceRatio))
            {
                chosen.Add(i);
            }
        }
        return chosen;
    }

    /// <summary>
    /// For a loadout that is not in assembled pose as a whole: the largest group of touching parts
    /// around the anchor (index 0), if that group is itself an assembled figure of at least three
    /// parts. Measured on the real library: 28 of 130 loadouts fail the whole-loadout test only
    /// because one to three parts were exported elsewhere (Malum Caedo's left arm sits 9 mm off;
    /// "RG Studded Pad" alternatives lie beside the figure). Null when there is no such group.
    /// </summary>
    public static IReadOnlyList<int>? CoreGroup(IReadOnlyList<PartBounds> parts)
    {
        if (parts.Count < 3)
        {
            return null;
        }
        var group = new int[parts.Count];
        for (var i = 0; i < group.Length; i++)
        {
            group[i] = i;
        }
        int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                if (parts[i].Touches(parts[j], TouchToleranceMm))
                {
                    group[Find(i)] = Find(j);
                }
            }
        }
        var root = Find(0);
        var core = Enumerable.Range(0, parts.Count).Where(i => Find(i) == root).ToList();
        if (core.Count < 3 || core.Count == parts.Count)
        {
            return null;
        }
        return Detect(core.Select(i => parts[i]).ToList()) == KitLayout.AssembledPose ? core : null;
    }

    private static int LargestGroup(IReadOnlyList<PartBounds> parts)
    {
        var group = new int[parts.Count];
        for (var i = 0; i < group.Length; i++)
        {
            group[i] = i;
        }
        int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                if (parts[i].Touches(parts[j], TouchToleranceMm))
                {
                    group[Find(i)] = Find(j);
                }
            }
        }
        return Enumerable.Range(0, parts.Count).GroupBy(Find).Max(g => g.Count());
    }
}
