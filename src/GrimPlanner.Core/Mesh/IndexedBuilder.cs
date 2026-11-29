using System.Numerics;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Collects triangles given by their corner positions and turns them into an indexed mesh. Corners at
/// exactly the same position share one vertex, so smooth normals work across triangles even when the
/// file stores every corner separately (STL always does, OBJ and 3MF parts often do at seams).
/// Triangles that collapse to a line or a point are dropped.
/// </summary>
internal sealed class IndexedBuilder
{
    private readonly Dictionary<Vector3, int> _lookup;
    private readonly List<Vector3> _vertices;
    private readonly List<int> _indices;

    public IndexedBuilder(int triangles)
    {
        _lookup = new Dictionary<Vector3, int>(Math.Max(16, triangles / 2));
        _vertices = new List<Vector3>(Math.Max(16, triangles / 2));
        _indices = new List<int>(triangles * 3);
    }

    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c))
        {
            throw new FormatException("the mesh has a corner that is not a finite number");
        }
        int ia = IndexOf(a), ib = IndexOf(b), ic = IndexOf(c);
        if (ia == ib || ib == ic || ia == ic)
        {
            return; // degenerate
        }
        _indices.Add(ia);
        _indices.Add(ib);
        _indices.Add(ic);
    }

    private int IndexOf(Vector3 v)
    {
        if (!_lookup.TryGetValue(v, out var index))
        {
            index = _vertices.Count;
            _vertices.Add(v);
            _lookup[v] = index;
        }
        return index;
    }

    public MeshData Build() => new(_vertices.ToArray(), _indices.ToArray());

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
