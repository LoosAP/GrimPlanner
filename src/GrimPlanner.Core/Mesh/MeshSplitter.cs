using System.Numerics;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Splits a mesh into its separate parts: groups of triangles joined through shared corners, with
/// shells whose boxes touch kept together (a helmet and its separately modelled crest). Some
/// files hold a whole print plate (each "Custom 1-18 Helmets" lot holds four or five helmets), so
/// a single helmet can only be used once the file is split. Small loose bits (seams, a stray
/// support stub) join the nearest bigger body, so the pieces match what a person sees as parts.
/// A figure made of many touching shells stays one body. The order is stable for the same file:
/// by position, left to right, then front to back, then bottom to top.
/// </summary>
public static class MeshSplitter
{
    // Changing MinShare, BitTriangles, MaxBodies, TouchMm or the ordering renumbers the parts of a
    // file: saved builds name parts by number (BuildNode.Body), so such a change remaps their pieces.

    /// <summary>A body with fewer triangles than this share of the whole mesh, and fewer than <see cref="BitTriangles"/>, is a loose bit, not a part.</summary>
    public const float MinShare = 0.01f;
    /// <summary>Upper bound for a loose bit, so a big plate doesn't swallow small but real parts.</summary>
    public const int BitTriangles = 3000;
    /// <summary>More bodies than this is not a plate of parts (a sculpt made of thousands of shells); stop.</summary>
    public const int MaxBodies = 512;
    /// <summary>Boxes closer than this are touching.</summary>
    private const float TouchMm = 0.3f;

    /// <summary>The separate bodies, each as its own mesh with its own vertex list; one entry for a single-body mesh.</summary>
    public static IReadOnlyList<MeshData> Split(MeshData mesh, CancellationToken cancel = default)
    {
        var groups = Groups(mesh, cancel);
        if (groups.Count <= 1)
        {
            return new[] { mesh };
        }
        return groups.Select(g => Extract(mesh, g)).ToList();
    }

    /// <summary>How many bodies <see cref="Split"/> would return (1 for a single part).</summary>
    public static int CountBodies(MeshData mesh, CancellationToken cancel = default) => Math.Max(1, Groups(mesh, cancel).Count);

    /// <summary>Body <paramref name="index"/> of <see cref="Split"/>; throws when there is no such body.</summary>
    public static MeshData Body(MeshData mesh, int index, CancellationToken cancel = default)
    {
        var bodies = Split(mesh, cancel);
        if (index < 0 || index >= bodies.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"the mesh has {bodies.Count} bodies");
        }
        return bodies[index];
    }

    /// <summary>Triangle indices per body, loose bits merged, in the stable order.</summary>
    private static List<List<int>> Groups(MeshData mesh, CancellationToken cancel)
    {
        var count = mesh.TriangleCount;
        if (count == 0)
        {
            return new List<List<int>>();
        }
        var parent = new int[mesh.Vertices.Length];
        for (var i = 0; i < parent.Length; i++)
        {
            parent[i] = i;
        }
        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }
        for (var t = 0; t < count; t++)
        {
            if ((t & 0xFFFF) == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
            var a = Find(mesh.Indices[t * 3]);
            var b = Find(mesh.Indices[t * 3 + 1]);
            var c = Find(mesh.Indices[t * 3 + 2]);
            parent[b] = a;
            parent[Find(c)] = a;
        }
        var byRoot = new Dictionary<int, List<int>>();
        for (var t = 0; t < count; t++)
        {
            var root = Find(mesh.Indices[t * 3]);
            if (!byRoot.TryGetValue(root, out var list))
            {
                if (byRoot.Count >= MaxBodies * 8)
                {
                    return new List<List<int>> { Enumerable.Range(0, count).ToList() }; // a shell soup, not a plate
                }
                byRoot[root] = list = new List<int>();
            }
            list.Add(t);
        }
        var bodies = byRoot.Values.ToList();
        if (bodies.Count <= 1)
        {
            return bodies;
        }
        var bitLimit = Math.Min(count * MinShare, BitTriangles);
        var big = bodies.Where(b => b.Count >= bitLimit).ToList();
        if (big.Count == 0)
        {
            return new List<List<int>> { Enumerable.Range(0, count).ToList() };
        }
        if (big.Count > MaxBodies)
        {
            return new List<List<int>> { Enumerable.Range(0, count).ToList() };
        }
        var boxes = big.Select(b => Box(mesh, b)).ToList();
        foreach (var bit in bodies.Where(b => b.Count < bitLimit))
        {
            // a loose bit belongs to the big body whose box is nearest to it
            var (min, max) = Box(mesh, bit);
            var centre = (min + max) / 2;
            var nearest = 0;
            var best = float.MaxValue;
            for (var i = 0; i < big.Count; i++)
            {
                var d = Vector3.Distance(Vector3.Clamp(centre, boxes[i].Min, boxes[i].Max), centre);
                if (d < best)
                {
                    best = d;
                    nearest = i;
                }
            }
            big[nearest].AddRange(bit);
        }
        // shells whose boxes touch are one part: a helmet and its separately modelled crest and laurels
        // ("Custom 1-18 Helmets Lot A": 44 shells, 5 helmets)
        var cluster = new int[big.Count];
        for (var i = 0; i < cluster.Length; i++)
        {
            cluster[i] = i;
        }
        int Root(int i) => cluster[i] == i ? i : cluster[i] = Root(cluster[i]);
        var grown = big.Select(b => Box(mesh, b)).ToList();
        for (var i = 0; i < big.Count; i++)
        {
            for (var j = i + 1; j < big.Count; j++)
            {
                if (Overlap(grown[i], grown[j], TouchMm))
                {
                    cluster[Root(i)] = Root(j);
                }
            }
        }
        var parts = Enumerable.Range(0, big.Count).GroupBy(Root).Select(g => g.SelectMany(i => big[i]).ToList()).ToList();
        if (parts.Count <= 1)
        {
            return parts;
        }
        return parts
            .Select(b => (Triangles: b, Box: Box(mesh, b)))
            .OrderBy(x => MathF.Round((x.Box.Min.X + x.Box.Max.X) / 2, 1))
            .ThenBy(x => MathF.Round((x.Box.Min.Y + x.Box.Max.Y) / 2, 1))
            .ThenBy(x => MathF.Round((x.Box.Min.Z + x.Box.Max.Z) / 2, 1))
            .Select(x => { x.Triangles.Sort(); return x.Triangles; })
            .ToList();
    }

    private static bool Overlap((Vector3 Min, Vector3 Max) a, (Vector3 Min, Vector3 Max) b, float tolerance) =>
        a.Min.X - tolerance <= b.Max.X && b.Min.X - tolerance <= a.Max.X
        && a.Min.Y - tolerance <= b.Max.Y && b.Min.Y - tolerance <= a.Max.Y
        && a.Min.Z - tolerance <= b.Max.Z && b.Min.Z - tolerance <= a.Max.Z;

    private static (Vector3 Min, Vector3 Max) Box(MeshData mesh, List<int> triangles)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in triangles)
        {
            for (var k = 0; k < 3; k++)
            {
                var v = mesh.Vertices[mesh.Indices[t * 3 + k]];
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        }
        return (min, max);
    }

    private static MeshData Extract(MeshData mesh, List<int> triangles)
    {
        var map = new Dictionary<int, int>();
        var vertices = new List<Vector3>();
        var indices = new int[triangles.Count * 3];
        var n = 0;
        foreach (var t in triangles)
        {
            for (var k = 0; k < 3; k++)
            {
                var old = mesh.Indices[t * 3 + k];
                if (!map.TryGetValue(old, out var index))
                {
                    index = vertices.Count;
                    map[old] = index;
                    vertices.Add(mesh.Vertices[old]);
                }
                indices[n++] = index;
            }
        }
        return new MeshData(vertices.ToArray(), indices);
    }
}
