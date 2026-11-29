using GrimPlanner.Core.Mesh;
using Godot;

namespace GrimPlanner.App.Viewer;

/// <summary>A mesh ready to hand to Godot: Y-up, normals computed, indices in Godot's winding.</summary>
public sealed record PreparedMesh(Godot.Vector3[] Vertices, Godot.Vector3[] Normals, int[] Indices, int SourceTriangles, Aabb Bounds)
{
    public int Triangles => Indices.Length / 3;

    /// <param name="colors">Per-vertex colours (painted parts), or null.</param>
    /// <param name="uv2">Per-vertex extra data for the paint shader (x = metal), or null.</param>
    public ArrayMesh ToArrayMesh(Color[]? colors = null, Vector2[]? uv2 = null)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Vertices;
        arrays[(int)Mesh.ArrayType.Normal] = Normals;
        arrays[(int)Mesh.ArrayType.Index] = Indices;
        if (colors is not null)
        {
            arrays[(int)Mesh.ArrayType.Color] = colors;
        }
        if (uv2 is not null)
        {
            arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
        }
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}

/// <summary>Reads and prepares meshes off the main thread (file IO and reduction are the slow parts).</summary>
public static class MeshLoader
{
    public static bool CanPreview(string path) => GrimPlanner.Core.Library.VariantGrouper.IsPreviewable(path);

    /// <param name="triangleLimit">Reduce to at most this many triangles; null keeps full detail.</param>
    /// <param name="maxUnpackedBytes">Cap on what a 3MF may unpack to; null uses the reader's own limit.</param>
    public static Task<PreparedMesh> LoadAsync(string path, int? triangleLimit, CancellationToken cancel, long? maxUnpackedBytes = null) =>
        Task.Run(() => Prepare(path, triangleLimit, cancel, maxUnpackedBytes), cancel);

    public static PreparedMesh Prepare(string path, int? triangleLimit, CancellationToken cancel = default, long? maxUnpackedBytes = null) =>
        FromMesh(MeshFiles.Read(path, cancel, maxUnpackedBytes), triangleLimit, cancel);

    /// <summary>Prepares a mesh that is already in memory (file space, Z up).</summary>
    public static PreparedMesh FromMesh(MeshData source, int? triangleLimit, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        var mesh = triangleLimit is { } limit ? MeshReducer.Reduce(source, limit) : source;
        cancel.ThrowIfCancellationRequested();
        mesh = mesh.ToYUp();
        var normals = mesh.ComputeNormals();

        var vertices = new Godot.Vector3[mesh.Vertices.Length];
        var godotNormals = new Godot.Vector3[normals.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = mesh.Vertices[i];
            vertices[i] = new Godot.Vector3(v.X, v.Y, v.Z);
            var n = normals[i];
            godotNormals[i] = new Godot.Vector3(n.X, n.Y, n.Z);
        }

        // STL triangles are counter-clockwise seen from outside; Godot treats clockwise as front.
        var indices = new int[mesh.Indices.Length];
        for (var i = 0; i < indices.Length; i += 3)
        {
            indices[i] = mesh.Indices[i];
            indices[i + 1] = mesh.Indices[i + 2];
            indices[i + 2] = mesh.Indices[i + 1];
        }

        var (min, max) = mesh.Bounds();
        var bounds = new Aabb(new Godot.Vector3(min.X, min.Y, min.Z), new Godot.Vector3(max.X - min.X, max.Y - min.Y, max.Z - min.Z));
        return new PreparedMesh(vertices, godotNormals, indices, source.TriangleCount, bounds);
    }
}
