using System.Numerics;

namespace GrimPlanner.Core.Painting;

/// <summary>
/// An image projected onto a part (a chapter badge on a plain pauldron). Position, normal and up
/// are in the part's file space; the image is a file in the app's decal folder, named here without
/// any folder.
/// </summary>
public sealed record Decal(string Image, Vector3 Position, Vector3 Normal, Vector3 Up, float Size);

/// <summary>
/// How one placed part is painted. With <see cref="Auto"/> on, regions take their paint from the
/// build's chapter scheme by role; fills and brush strokes override that. Turning auto off leaves
/// only the fills and strokes ("un-autopaint" a part).
/// </summary>
public sealed class NodePaint
{
    /// <summary>Most brush-painted vertices a part keeps (working meshes have ~40k vertices).</summary>
    public const int MaxVertexPaints = 200_000;
    public const int MaxDecals = 4;

    public bool Auto { get; set; } = true;
    /// <summary>Region index → paint id, set with the fill tool.</summary>
    public Dictionary<int, string> Regions { get; set; } = new();
    /// <summary>Working-mesh vertex → paint id, set with the brush.</summary>
    public Dictionary<int, string> Vertices { get; set; } = new();
    public List<Decal> Decals { get; set; } = new();

    public bool IsEmpty => Auto && Regions.Count == 0 && Vertices.Count == 0 && Decals.Count == 0;

    /// <summary>Checks paint read from disk or a unit file; indices are checked again when used.</summary>
    public void Validate()
    {
        if (Regions is null || Vertices is null || Decals is null)
        {
            throw new FormatException("part paint: missing lists");
        }
        if (Regions.Count > PartRegions.MaxRegions || Vertices.Count > MaxVertexPaints || Decals.Count > MaxDecals)
        {
            throw new FormatException("part paint: too many entries");
        }
        if (Regions.Any(kv => kv.Key < 0 || !IsPaintId(kv.Value)) || Vertices.Any(kv => kv.Key < 0 || !IsPaintId(kv.Value)))
        {
            throw new FormatException("part paint: bad index or paint id");
        }
        foreach (var decal in Decals)
        {
            if (decal is null || !IsPlainFileName(decal.Image) || !float.IsFinite(decal.Size) || decal.Size <= 0 || decal.Size > 1000
                || !IsFinite(decal.Position) || !IsFinite(decal.Normal) || !IsFinite(decal.Up))
            {
                throw new FormatException("part paint: bad decal");
            }
        }
    }

    private static bool IsPaintId(string? id) => id is { Length: > 0 and <= 120 } && !id.Any(char.IsControl);

    /// <summary>A bare file name: no folders, no "..", nothing a path could escape with.</summary>
    public static bool IsPlainFileName(string? name) =>
        name is { Length: > 0 and <= 120 }
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0
        && name != "." && name != ".."
        && Path.GetFileName(name) == name;

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
