using System.Numerics;

namespace GrimPlanner.Core.Mesh;

/// <summary>An indexed triangle mesh in the file's own coordinates (STL: millimetres, Z up).</summary>
public sealed class MeshData
{
    public MeshData(Vector3[] vertices, int[] indices)
    {
        if (indices.Length % 3 != 0)
        {
            throw new ArgumentException("index count must be a multiple of 3", nameof(indices));
        }
        Vertices = vertices;
        Indices = indices;
    }

    public Vector3[] Vertices { get; }
    public int[] Indices { get; }
    public int TriangleCount => Indices.Length / 3;

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        if (Vertices.Length == 0)
        {
            return (Vector3.Zero, Vector3.Zero);
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in Vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
        return (min, max);
    }

    /// <summary>Area-weighted vertex normals (smooth shading reads better than facets on miniatures).</summary>
    public Vector3[] ComputeNormals()
    {
        var normals = new Vector3[Vertices.Length];
        for (var i = 0; i < Indices.Length; i += 3)
        {
            int a = Indices[i], b = Indices[i + 1], c = Indices[i + 2];
            var faceNormal = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]); // length = 2x area
            normals[a] += faceNormal;
            normals[b] += faceNormal;
            normals[c] += faceNormal;
        }
        for (var i = 0; i < normals.Length; i++)
        {
            var length = normals[i].Length();
            normals[i] = length > 1e-12f ? normals[i] / length : Vector3.UnitZ;
        }
        return normals;
    }

    /// <summary>Z-up (STL, slicers) to Y-up (Godot, glTF): (x, y, z) -> (x, z, -y).</summary>
    public MeshData ToYUp()
    {
        var converted = new Vector3[Vertices.Length];
        for (var i = 0; i < Vertices.Length; i++)
        {
            var v = Vertices[i];
            converted[i] = new Vector3(v.X, v.Z, -v.Y);
        }
        return new MeshData(converted, Indices);
    }
}
