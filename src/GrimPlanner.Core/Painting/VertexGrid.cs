using System.Numerics;

namespace GrimPlanner.Core.Painting;

/// <summary>
/// A uniform grid over a point set for nearest-point and radius queries: carries paint from the
/// working mesh to the (differently reduced) display mesh, and finds the vertices under the brush.
/// </summary>
public sealed class VertexGrid
{
    private readonly Vector3[] _points;
    private readonly Dictionary<(int, int, int), List<int>> _cells = new();
    private readonly float _cell;
    private readonly Vector3 _origin;
    private readonly float _extent;
    private readonly Vector3 _max;

    public VertexGrid(Vector3[] points)
    {
        _points = points;
        if (points.Length == 0)
        {
            _cell = 1f;
            return;
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        _origin = min;
        _max = max;
        var size = max - min;
        _extent = size.Length();
        var volume = Math.Max(size.X, 1e-3f) * Math.Max(size.Y, 1e-3f) * Math.Max(size.Z, 1e-3f);
        // about two points per cell
        _cell = Math.Max(MathF.Cbrt(volume / Math.Max(points.Length / 2f, 1f)), 1e-3f);
        for (var i = 0; i < points.Length; i++)
        {
            var key = Key(points[i]);
            if (!_cells.TryGetValue(key, out var list))
            {
                _cells[key] = list = new List<int>(4);
            }
            list.Add(i);
        }
    }

    public int Count => _points.Length;

    /// <summary>
    /// Index of the nearest point, or -1 for an empty grid, or when no point lies within
    /// <paramref name="maxDistance"/> (a bounded search stops there: it never scans far away).
    /// </summary>
    public int Nearest(Vector3 p, float maxDistance = float.MaxValue)
    {
        if (_points.Length == 0 || !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
        {
            return -1;
        }
        var (cx, cy, cz) = Key(p);
        var best = -1;
        var bestDistance = float.MaxValue;
        // far enough to reach every point from wherever p is
        var maxRing = (int)Math.Min(MathF.Ceiling((Vector3.Distance(p, _origin) + _extent) / _cell) + 1, 100_000);
        var bounded = maxDistance < float.MaxValue;
        if (bounded)
        {
            maxRing = (int)Math.Min(maxRing, MathF.Ceiling(MathF.Max(maxDistance, 0) / _cell) + 1);
        }
        var outside = Vector3.Distance(p, Vector3.Clamp(p, _origin, _max));
        if (bounded && outside > maxDistance)
        {
            return -1;
        }
        // far outside the grid the rings are empty for a long way: a plain scan is quicker and exact
        if (outside > 4 * _cell && maxDistance > 16 * _cell)
        {
            for (var i = 0; i < _points.Length; i++)
            {
                var d = Vector3.DistanceSquared(_points[i], p);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }
            return bounded && bestDistance > maxDistance * maxDistance ? -1 : best;
        }
        for (var ring = 0; ring <= maxRing; ring++)
        {
            for (var x = -ring; x <= ring; x++)
            {
                for (var y = -ring; y <= ring; y++)
                {
                    // only the shell of this ring; the inside was searched already
                    var onSide = Math.Abs(x) == ring || Math.Abs(y) == ring;
                    for (var z = -ring; z <= ring; z += onSide || ring == 0 ? 1 : 2 * ring)
                    {
                        if (!_cells.TryGetValue((cx + x, cy + y, cz + z), out var list))
                        {
                            continue;
                        }
                        foreach (var i in list)
                        {
                            var d = Vector3.DistanceSquared(_points[i], p);
                            if (d < bestDistance)
                            {
                                bestDistance = d;
                                best = i;
                            }
                        }
                    }
                }
            }
            // every unsearched cell is at least ring*cell away
            if (best >= 0 && MathF.Sqrt(bestDistance) <= ring * _cell)
            {
                break;
            }
        }
        return bounded && bestDistance > maxDistance * maxDistance ? -1 : best;
    }

    /// <summary>Indices of the points within <paramref name="radius"/> of <paramref name="p"/>.</summary>
    public List<int> Within(Vector3 p, float radius)
    {
        var found = new List<int>();
        if (_points.Length == 0 || radius <= 0 || !float.IsFinite(radius))
        {
            return found;
        }
        var reach = (int)MathF.Ceiling(radius / _cell);
        if (reach > 64)
        {
            reach = 64; // a brush bigger than this is the fill tool's job
        }
        var (cx, cy, cz) = Key(p);
        var r2 = radius * radius;
        for (var x = cx - reach; x <= cx + reach; x++)
        {
            for (var y = cy - reach; y <= cy + reach; y++)
            {
                for (var z = cz - reach; z <= cz + reach; z++)
                {
                    if (_cells.TryGetValue((x, y, z), out var list))
                    {
                        found.AddRange(list.Where(i => Vector3.DistanceSquared(_points[i], p) <= r2));
                    }
                }
            }
        }
        return found;
    }

    private (int, int, int) Key(Vector3 p)
    {
        var q = (p - _origin) / _cell;
        return ((int)MathF.Floor(Clamp(q.X)), (int)MathF.Floor(Clamp(q.Y)), (int)MathF.Floor(Clamp(q.Z)));
    }

    private static float Clamp(float value) => float.IsFinite(value) ? Math.Clamp(value, -1e6f, 1e6f) : 0f;
}
