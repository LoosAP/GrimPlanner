using System.Numerics;

namespace GrimPlanner.Core.Mesh;

/// <summary>Where a ray first hits a mesh, in the mesh's own coordinates.</summary>
public readonly record struct MeshHit(float Distance, Vector3 Point, Vector3 Normal, int Triangle);

/// <summary>
/// Ray casting against a mesh, for clicking parts and placing sockets by hand. Brute force over
/// the triangles is fast enough on the reduced picking meshes the app keeps (≤ 150k triangles).
/// </summary>
public static class MeshPicking
{
    public static MeshHit? Raycast(MeshData mesh, Vector3 origin, Vector3 direction)
    {
        if (direction.LengthSquared() < 1e-12f)
        {
            return null;
        }
        direction = Vector3.Normalize(direction);
        MeshHit? best = null;
        for (var t = 0; t < mesh.TriangleCount; t++)
        {
            var a = mesh.Vertices[mesh.Indices[t * 3]];
            var b = mesh.Vertices[mesh.Indices[t * 3 + 1]];
            var c = mesh.Vertices[mesh.Indices[t * 3 + 2]];
            if (Intersect(origin, direction, a, b, c) is { } distance && (best is null || distance < best.Value.Distance))
            {
                var normal = Vector3.Cross(b - a, c - a);
                best = new MeshHit(distance, origin + direction * distance, normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ, t);
            }
        }
        return best;
    }

    /// <summary>Möller–Trumbore, both faces; returns the distance along the ray.</summary>
    private static float? Intersect(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        const float epsilon = 1e-9f;
        var edge1 = b - a;
        var edge2 = c - a;
        var p = Vector3.Cross(direction, edge2);
        var determinant = Vector3.Dot(edge1, p);
        if (MathF.Abs(determinant) < epsilon)
        {
            return null;
        }
        var inverse = 1f / determinant;
        var s = origin - a;
        var u = Vector3.Dot(s, p) * inverse;
        if (u < 0 || u > 1)
        {
            return null;
        }
        var q = Vector3.Cross(s, edge1);
        var v = Vector3.Dot(direction, q) * inverse;
        if (v < 0 || u + v > 1)
        {
            return null;
        }
        var distance = Vector3.Dot(edge2, q) * inverse;
        return distance > epsilon ? distance : null;
    }
}
