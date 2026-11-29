using System.Numerics;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Makes a lighter copy of a mesh for previews on weak machines (vertex clustering): corners that
/// fall into the same grid cell are merged into their average, and triangles that collapse are
/// dropped. Fast and predictable; the shape stays recognisable, fine detail goes first.
/// </summary>
public static class MeshReducer
{
    /// <summary>Returns the mesh itself when it is already within the budget.</summary>
    public static MeshData Reduce(MeshData mesh, int targetTriangles)
    {
        if (targetTriangles <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetTriangles));
        }
        if (mesh.TriangleCount <= targetTriangles)
        {
            return mesh;
        }

        var (min, max) = mesh.Bounds();
        var size = Vector3.Max(max - min, new Vector3(1e-6f));

        // Triangle count scales roughly with the square of the grid resolution; search the
        // resolution that lands closest to the target without going over it.
        const int probe = 256;
        var probed = Cluster(mesh, min, size, probe);
        var estimate = probed.TriangleCount == 0
            ? probe
            : (int)(probe * MathF.Sqrt(targetTriangles / (float)probed.TriangleCount));
        // Bisect the whole range, but take the estimate as the first guess: it is usually close,
        // and when it is not (fine meshes saturate the probe) the search still converges.
        var low = 2;
        var high = Math.Clamp(estimate * 2, 4, 4096);
        MeshData? best = probed.TriangleCount <= targetTriangles ? probed : null;
        var first = true;
        for (var step = 0; step < 16 && low <= high; step++)
        {
            var resolution = first ? Math.Clamp(estimate, low, high) : (low + high) / 2;
            first = false;
            var candidate = Cluster(mesh, min, size, resolution);
            if (candidate.TriangleCount > targetTriangles)
            {
                high = resolution - 1;
            }
            else
            {
                if (best is null || candidate.TriangleCount > best.TriangleCount)
                {
                    best = candidate;
                }
                low = resolution + 1;
            }
        }
        return best ?? Cluster(mesh, min, size, 2);
    }

    private static MeshData Cluster(MeshData mesh, Vector3 min, Vector3 size, int resolution)
    {
        var longest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        var cell = longest / resolution;
        var cellOf = new int[mesh.Vertices.Length];
        var cells = new Dictionary<(int, int, int), int>();
        var sums = new List<Vector3>();
        var counts = new List<int>();

        for (var i = 0; i < mesh.Vertices.Length; i++)
        {
            var p = (mesh.Vertices[i] - min) / cell;
            var key = ((int)p.X, (int)p.Y, (int)p.Z);
            if (!cells.TryGetValue(key, out var index))
            {
                index = sums.Count;
                cells[key] = index;
                sums.Add(Vector3.Zero);
                counts.Add(0);
            }
            sums[index] += mesh.Vertices[i];
            counts[index]++;
            cellOf[i] = index;
        }

        var vertices = new Vector3[sums.Count];
        for (var i = 0; i < vertices.Length; i++)
        {
            vertices[i] = sums[i] / counts[i];
        }

        var seen = new HashSet<(int, int, int)>();
        var indices = new List<int>(mesh.Indices.Length / 2);
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            int a = cellOf[mesh.Indices[i]], b = cellOf[mesh.Indices[i + 1]], c = cellOf[mesh.Indices[i + 2]];
            if (a == b || b == c || a == c)
            {
                continue;
            }
            if (!seen.Add(Canonical(a, b, c)))
            {
                continue; // the same triangle twice
            }
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }
        return Compact(vertices, indices);
    }

    // same three corners in the same winding, whatever corner comes first
    private static (int, int, int) Canonical(int a, int b, int c)
    {
        if (a < b && a < c) return (a, b, c);
        if (b < a && b < c) return (b, c, a);
        return (c, a, b);
    }

    /// <summary>Drops vertices no triangle uses any more.</summary>
    private static MeshData Compact(Vector3[] vertices, List<int> indices)
    {
        var remap = new int[vertices.Length];
        Array.Fill(remap, -1);
        var kept = new List<Vector3>();
        var result = new int[indices.Count];
        for (var i = 0; i < indices.Count; i++)
        {
            var old = indices[i];
            if (remap[old] < 0)
            {
                remap[old] = kept.Count;
                kept.Add(vertices[old]);
            }
            result[i] = remap[old];
        }
        return new MeshData(kept.ToArray(), result);
    }
}
