using System.Numerics;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Kitbash;

/// <summary>Where a slide stopped: how far along the direction, and how the part meets its neighbours there.</summary>
/// <param name="Distance">Millimetres moved along the direction.</param>
/// <param name="Contact">Sample points lying on a neighbour's surface (within <see cref="KitFitter.TouchMm"/>).</param>
/// <param name="Inside">Sample points sunk deeper than <see cref="KitFitter.DeepMm"/> into a neighbour.</param>
/// <param name="Touched">How many different neighbours the part touches there.</param>
public sealed record SlideResult(float Distance, int Contact, int Inside, int Touched);

/// <summary>
/// Moves a part along one direction to where it sits best against the other parts of the build:
/// the position with the most surface contact, less a penalty for sinking in. Measured on the real
/// library, this is where kit designers put parts: a misplaced Malum Caedo arm lands 9.5 mm along
/// −X, where the hand meets the chainsword and the shoulder meets the pauldron (hand-measured: 9 mm).
/// The part keeps its orientation; only the distance along the direction is chosen, and it stops
/// where the part would sink into another (more than one in twenty sample points deep inside).
/// </summary>
public static class KitFitter
{
    /// <summary>Size of a distance-field cell for figure-sized parts; bigger regions use bigger cells.</summary>
    public const float CellMm = 0.4f;
    /// <summary>The field never holds more cells than this (about 130 MB): a 150 mm part gets coarser cells instead.</summary>
    public const int MaxCells = 16_000_000;
    /// <summary>A point this close to a surface touches it.</summary>
    public const float TouchMm = 0.4f;
    /// <summary>
    /// A point deeper than this inside a neighbour has sunk in. Kit parts overlap their neighbours a
    /// little where they were designed to meet, so this is not zero; the price is that a neighbour
    /// thinner than about 1.2 mm (a plate, a cloak edge) can be slid through.
    /// </summary>
    public const float DeepMm = 0.6f;
    /// <summary>The field is only filled this close to surfaces; further away counts as free space.</summary>
    public const float BandMm = 1.2f;
    /// <summary>Weight of a sunk-in point against a touching one.</summary>
    public const int InsidePenalty = 4;
    private const float StepMm = 0.1f;
    private const int MaxNeighbourPoints = 80_000;

    /// <summary>
    /// Slides <paramref name="moving"/> (sample points in build space) along <paramref name="direction"/>
    /// up to <paramref name="maxMm"/>; null when it touches nothing on the way.
    /// </summary>
    /// <param name="targets">The other parts: mesh and build-space transform each.</param>
    public static SlideResult? Slide(IReadOnlyList<Vector3> moving, IReadOnlyList<(MeshData Mesh, Matrix4x4 World)> targets, Vector3 direction, float maxMm = 25f, CancellationToken cancel = default)
    {
        if (moving.Count == 0 || targets.Count == 0 || direction.LengthSquared() < 1e-12f || !(maxMm > 0) || !float.IsFinite(maxMm))
        {
            return null;
        }
        var dir = Vector3.Normalize(direction);
        var field = DistanceField.Around(moving, dir * maxMm, targets, cancel);
        SlideResult? best = null;
        var bestScore = int.MinValue;
        var sunkLimit = Math.Max(20, moving.Count / 20);
        for (var step = 0; step * StepMm <= maxMm + 1e-4f; step++)
        {
            cancel.ThrowIfCancellationRequested();
            var t = step * StepMm;
            var (contact, inside, touched) = field.Score(moving, dir * t);
            if (inside > sunkLimit)
            {
                break; // parts don't pass through each other: what lies beyond is out of reach
            }
            if (touched == 0)
            {
                continue;
            }
            var score = contact - InsidePenalty * inside;
            if (score > bestScore)
            {
                bestScore = score;
                best = new SlideResult(t, contact, inside, touched);
            }
        }
        return best;
    }

    /// <summary>Up to <paramref name="max"/> vertices of a mesh, spread evenly, moved into build space.</summary>
    public static Vector3[] Sample(MeshData mesh, Matrix4x4 world, int max = 3000)
    {
        var count = mesh.Vertices.Length;
        if (count == 0 || max <= 0)
        {
            return Array.Empty<Vector3>();
        }
        var step = Math.Max(1, count / max);
        var result = new Vector3[(count + step - 1) / step];
        for (int i = 0, j = 0; i < count; i += step, j++)
        {
            result[j] = Vector3.Transform(mesh.Vertices[i], world);
        }
        return result;
    }

    /// <summary>
    /// Signed distance to the nearest neighbour surface (outside +, inside −) near the surfaces only,
    /// with the neighbour each cell is closest to. Signs come from the face normals.
    /// </summary>
    private sealed class DistanceField
    {
        private readonly Vector3 _min;
        private readonly float _cell;
        private readonly int _nx, _ny, _nz;
        private readonly float[] _distance;
        private readonly int[] _owner;

        private DistanceField(Vector3 min, float cell, int nx, int ny, int nz)
        {
            _min = min;
            _cell = cell;
            _nx = nx;
            _ny = ny;
            _nz = nz;
            _distance = new float[nx * ny * nz];
            _owner = new int[nx * ny * nz];
            Array.Fill(_distance, float.MaxValue);
        }

        public static DistanceField Around(IReadOnlyList<Vector3> moving, Vector3 travel, IReadOnlyList<(MeshData Mesh, Matrix4x4 World)> targets, CancellationToken cancel)
        {
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var p in moving)
            {
                lo = Vector3.Min(lo, Vector3.Min(p, p + travel));
                hi = Vector3.Max(hi, Vector3.Max(p, p + travel));
            }
            // big regions (a 150 mm walker part, a long slide) get bigger cells, so memory stays bounded
            var extent = hi - lo + new Vector3(2 * (BandMm + CellMm));
            var cell = MathF.Max(CellMm, MathF.Cbrt(extent.X * extent.Y * extent.Z / MaxCells) * 1.01f);
            lo -= new Vector3(BandMm + cell);
            hi += new Vector3(BandMm + cell);
            var size = (hi - lo) / cell;
            var nx = Math.Max((int)size.X + 1, 1);
            var ny = Math.Max((int)size.Y + 1, 1);
            var nz = Math.Max((int)size.Z + 1, 1);
            var field = new DistanceField(lo, cell, nx, ny, nz);
            var reach = (int)MathF.Ceiling(BandMm / cell) + 1;
            for (var k = 0; k < targets.Count; k++)
            {
                cancel.ThrowIfCancellationRequested();
                var (mesh, world) = targets[k];
                // triangles, not just vertices: a coarse mesh (a flat face of two triangles) has
                // surface far from any vertex; big triangles are sampled across, small ones at their centre
                var step = Math.Max(1, mesh.TriangleCount / MaxNeighbourPoints);
                for (var t = 0; t < mesh.TriangleCount; t += step)
                {
                    var a = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3]], world);
                    var b = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3 + 1]], world);
                    var c = Vector3.Transform(mesh.Vertices[mesh.Indices[t * 3 + 2]], world);
                    var tmin = Vector3.Min(a, Vector3.Min(b, c));
                    var tmax = Vector3.Max(a, Vector3.Max(b, c));
                    if (tmax.X < lo.X - BandMm || tmax.Y < lo.Y - BandMm || tmax.Z < lo.Z - BandMm || tmin.X > hi.X + BandMm || tmin.Y > hi.Y + BandMm || tmin.Z > hi.Z + BandMm)
                    {
                        continue;
                    }
                    var cross = Vector3.Cross(b - a, c - a);
                    if (cross.LengthSquared() < 1e-12f)
                    {
                        continue;
                    }
                    var normal = Vector3.Normalize(cross);
                    var longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                    var n = Math.Clamp((int)MathF.Ceiling(longest / (BandMm / 2)), 1, 200);
                    if (n == 1)
                    {
                        field.Splat((a + b + c) / 3, normal, k, reach);
                        continue;
                    }
                    for (var i = 0; i <= n; i++)
                    {
                        for (var j = 0; j <= n - i; j++)
                        {
                            field.Splat(a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n), normal, k, reach);
                        }
                    }
                }
            }
            return field;
        }

        private void Splat(Vector3 q, Vector3 normal, int owner, int reach)
        {
            var c = (q - _min) / _cell;
            int cx = (int)c.X, cy = (int)c.Y, cz = (int)c.Z;
            for (var z = Math.Max(0, cz - reach); z <= Math.Min(_nz - 1, cz + reach); z++)
            {
                for (var y = Math.Max(0, cy - reach); y <= Math.Min(_ny - 1, cy + reach); y++)
                {
                    for (var x = Math.Max(0, cx - reach); x <= Math.Min(_nx - 1, cx + reach); x++)
                    {
                        var p = _min + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * _cell;
                        var d = Vector3.Distance(p, q);
                        var index = (z * _ny + y) * _nx + x;
                        if (d <= BandMm && d < MathF.Abs(_distance[index]))
                        {
                            _distance[index] = Vector3.Dot(p - q, normal) < 0 ? -d : d;
                            _owner[index] = owner;
                        }
                    }
                }
            }
        }

        public (int Contact, int Inside, int Touched) Score(IReadOnlyList<Vector3> moving, Vector3 shift)
        {
            int contact = 0, inside = 0;
            var touched = new HashSet<int>();
            foreach (var p in moving)
            {
                var c = (p + shift - _min) / _cell;
                if (c.X < 0 || c.Y < 0 || c.Z < 0)
                {
                    continue;
                }
                int x = (int)c.X, y = (int)c.Y, z = (int)c.Z;
                if (x >= _nx || y >= _ny || z >= _nz)
                {
                    continue;
                }
                var index = (z * _ny + y) * _nx + x;
                var d = _distance[index];
                if (MathF.Abs(d) <= TouchMm)
                {
                    contact++;
                    touched.Add(_owner[index]);
                }
                else if (d < -DeepMm && d > -BandMm - 1)
                {
                    inside++;
                }
            }
            return (contact, inside, touched.Count);
        }
    }
}
