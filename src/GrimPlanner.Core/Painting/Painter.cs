using System.Numerics;

namespace GrimPlanner.Core.Painting;

/// <summary>The paint on one vertex: its colour, whether it shades as metal, and the paint id (null = bare).</summary>
public readonly record struct VertexPaint(Vector3 Color, bool Metallic, string? PaintId);

/// <summary>Works out the paint of every working-mesh vertex of a placed part.</summary>
public static class Painter
{
    /// <summary>The grey of unpainted plastic/resin, as the builder shows bare parts.</summary>
    public static readonly Vector3 Bare = new(0.62f, 0.63f, 0.66f);

    /// <summary>
    /// Paint per vertex: a brush stroke wins, then a region fill, then (with auto on) the scheme's
    /// base coat for the region's role. Unknown paint ids and stale indices are skipped, not fatal.
    /// </summary>
    public static VertexPaint[] Colorize(PartRegions regions, NodePaint? paint, ChapterScheme scheme, PaintCatalog catalog)
    {
        var result = new VertexPaint[regions.VertexCount];
        var auto = paint?.Auto ?? true;
        var roleColor = new Dictionary<int, VertexPaint>();
        for (var r = 0; r < regions.Regions.Count; r++)
        {
            string? id = null;
            if (paint is not null && paint.Regions.TryGetValue(r, out var fill))
            {
                id = fill;
            }
            else if (auto)
            {
                id = scheme.For(regions.Regions[r].Role)?.Base;
            }
            roleColor[r] = Resolve(id, catalog);
        }
        for (var v = 0; v < result.Length; v++)
        {
            result[v] = roleColor.TryGetValue(regions.VertexRegion[v], out var color) ? color : new VertexPaint(Bare, false, null);
        }
        if (paint is not null)
        {
            foreach (var (vertex, id) in paint.Vertices)
            {
                if (vertex >= 0 && vertex < result.Length)
                {
                    result[vertex] = Resolve(id, catalog);
                }
            }
        }
        return result;
    }

    /// <summary>
    /// For every display vertex, the working vertex nearest to it (both in file space). Computed once
    /// per part file and reused for every repaint.
    /// </summary>
    public static int[] MapToWorking(VertexGrid working, Vector3[] displayVertices)
    {
        var map = new int[displayVertices.Length];
        for (var i = 0; i < map.Length; i++)
        {
            map[i] = Math.Max(working.Nearest(displayVertices[i]), 0);
        }
        return map;
    }

    private static VertexPaint Resolve(string? id, PaintCatalog catalog) =>
        catalog.Find(id) is { } paint ? new VertexPaint(paint.Color, paint.Metallic, paint.Id) : new VertexPaint(Bare, false, null);
}
