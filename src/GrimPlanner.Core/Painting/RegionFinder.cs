using System.Numerics;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Painting;

/// <summary>
/// Splits a part into painting regions: faces are joined across smooth edges and kept apart at
/// creases (the grooves between armour plates, the edge of a trim band), then slivers are merged
/// into the neighbour they share the longest border with. Each region gets a first guess at its
/// role from the part type and its shape; the user corrects the guesses once per part.
/// </summary>
public static class RegionFinder
{
    /// <summary>Edges bent more than this separate regions.</summary>
    public const float CreaseDegrees = 35f;
    /// <summary>Regions smaller than this share of the part's area are merged into a neighbour.</summary>
    public const float MinAreaShare = 0.004f;

    public static PartRegions Find(MeshData mesh, PartType type, CancellationToken cancel = default)
    {
        var faces = mesh.TriangleCount;
        if (faces == 0)
        {
            return new PartRegions
            {
                VertexCount = mesh.Vertices.Length,
                VertexRegion = new ushort[mesh.Vertices.Length],
                Regions = new List<PaintRegion> { new(DefaultRole(type), 0, Vector3.Zero, Vector3.UnitZ) },
            };
        }

        var normals = new Vector3[faces];
        var areas = new float[faces];
        var centers = new Vector3[faces];
        for (var f = 0; f < faces; f++)
        {
            var (a, b, c) = Corners(mesh, f);
            var cross = Vector3.Cross(b - a, c - a);
            var length = cross.Length();
            areas[f] = length * 0.5f;
            normals[f] = length > 1e-12f ? cross / length : Vector3.UnitZ;
            centers[f] = (a + b + c) / 3f;
        }

        // faces sharing an edge, with the edge length
        var firstFace = new Dictionary<long, int>(faces * 2);
        var pairs = new List<(int A, int B, float Length)>(faces * 3 / 2);
        var openEdge = new float[faces];
        for (var f = 0; f < faces; f++)
        {
            for (var e = 0; e < 3; e++)
            {
                var u = mesh.Indices[f * 3 + e];
                var v = mesh.Indices[f * 3 + (e + 1) % 3];
                var key = u < v ? (long)u << 32 | (uint)v : (long)v << 32 | (uint)u;
                if (firstFace.Remove(key, out var other))
                {
                    pairs.Add((other, f, Vector3.Distance(mesh.Vertices[u], mesh.Vertices[v])));
                }
                else
                {
                    firstFace[key] = f;
                }
            }
            if (f % 65536 == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
        }
        foreach (var (key, f) in firstFace)
        {
            openEdge[f] += Vector3.Distance(mesh.Vertices[(int)(key >> 32)], mesh.Vertices[(int)(key & 0xFFFFFFFF)]);
        }

        // 1. join faces across smooth edges
        var parent = new int[faces];
        for (var f = 0; f < faces; f++)
        {
            parent[f] = f;
        }
        var smooth = MathF.Cos(CreaseDegrees * MathF.PI / 180f);
        foreach (var (a, b, _) in pairs)
        {
            if (Vector3.Dot(normals[a], normals[b]) >= smooth)
            {
                Union(parent, a, b);
            }
        }

        // 2. region areas, borders between regions, open borders
        var area = new Dictionary<int, float>();
        var perimeter = new Dictionary<int, float>();
        var borders = new Dictionary<int, Dictionary<int, float>>();
        for (var f = 0; f < faces; f++)
        {
            var root = Find(parent, f);
            area[root] = area.GetValueOrDefault(root) + areas[f];
            perimeter[root] = perimeter.GetValueOrDefault(root) + openEdge[f];
        }
        foreach (var (a, b, length) in pairs)
        {
            var ra = Find(parent, a);
            var rb = Find(parent, b);
            if (ra != rb)
            {
                AddBorder(borders, ra, rb, length);
                AddBorder(borders, rb, ra, length);
                perimeter[ra] += length;
                perimeter[rb] += length;
            }
        }
        cancel.ThrowIfCancellationRequested();

        // 3. merge slivers (and the smallest regions while there are too many)
        var total = area.Values.Sum();
        var minArea = total * MinAreaShare;
        var queue = new SortedSet<(float Area, int Id)>(area.Select(kv => (kv.Value, kv.Key)));
        var loose = new List<(float Area, int Id)>(); // separate shells kept as regions of their own
        while (queue.Count > 1)
        {
            var (smallArea, small) = queue.Min;
            if (smallArea >= minArea && queue.Count + loose.Count <= PartRegions.MaxRegions)
            {
                break;
            }
            queue.Remove(queue.Min);
            if (!borders.TryGetValue(small, out var neighbours) || neighbours.Count == 0)
            {
                if (smallArea >= minArea * 0.25f && queue.Count + loose.Count + 1 <= PartRegions.MaxRegions)
                {
                    loose.Add((smallArea, small));
                    continue;
                }
                // nothing touches it: give it to the biggest region
                var biggest = queue.Max.Id;
                MergeInto(small, biggest, parent, area, perimeter, borders, queue);
                continue;
            }
            var target = neighbours.MaxBy(kv => kv.Value).Key;
            MergeInto(small, target, parent, area, perimeter, borders, queue);
        }
        cancel.ThrowIfCancellationRequested();

        // 4. number the regions, biggest first
        var roots = queue.Concat(loose).OrderByDescending(r => r.Area).Select(r => r.Id).Take(PartRegions.MaxRegions).ToList();
        var number = new Dictionary<int, int>();
        for (var i = 0; i < roots.Count; i++)
        {
            number[roots[i]] = i;
        }
        var faceRegion = new int[faces];
        var regionArea = new float[roots.Count];
        var regionCentroid = new Vector3[roots.Count];
        var regionNormal = new Vector3[roots.Count];
        for (var f = 0; f < faces; f++)
        {
            var r = number.GetValueOrDefault(Find(parent, f), 0);
            faceRegion[f] = r;
            regionArea[r] += areas[f];
            regionCentroid[r] += centers[f] * areas[f];
            regionNormal[r] += normals[f] * areas[f];
        }

        // a vertex takes the region of its largest face
        var vertexRegion = new ushort[mesh.Vertices.Length];
        var best = new float[mesh.Vertices.Length];
        for (var f = 0; f < faces; f++)
        {
            for (var e = 0; e < 3; e++)
            {
                var v = mesh.Indices[f * 3 + e];
                if (areas[f] >= best[v])
                {
                    best[v] = areas[f];
                    vertexRegion[v] = (ushort)faceRegion[f];
                }
            }
        }

        var regions = new List<PaintRegion>(roots.Count);
        var perimeters = new float[roots.Count];
        for (var i = 0; i < roots.Count; i++)
        {
            var a = regionArea[i];
            var n = regionNormal[i];
            regions.Add(new PaintRegion(DefaultRole(type), a, a > 0 ? regionCentroid[i] / a : Vector3.Zero,
                n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ));
            perimeters[i] = perimeter.GetValueOrDefault(roots[i]);
        }
        var (min, max) = mesh.Bounds();
        GuessRoles(regions, perimeters, type, min, max);
        return new PartRegions { VertexCount = mesh.Vertices.Length, VertexRegion = vertexRegion, Regions = regions };
    }

    /// <summary>The role most of a part of this type is painted as.</summary>
    public static RegionRole DefaultRole(PartType type) => type switch
    {
        PartType.Weapon => RegionRole.Weapon,
        PartType.Base => RegionRole.Base,
        PartType.Decoration => RegionRole.Detail,
        _ => RegionRole.Armour,
    };

    /// <summary>
    /// First guesses from shape: thin bands are trim, small round front-facing spots on a head are
    /// lenses, the raised badge in the middle of a pauldron is its icon, small bits of a weapon are metal.
    /// </summary>
    private static void GuessRoles(List<PaintRegion> regions, float[] perimeters, PartType type, Vector3 min, Vector3 max)
    {
        if (type == PartType.Base || regions.Count < 2)
        {
            return;
        }
        var total = regions.Sum(r => r.Area);
        if (total <= 0)
        {
            return;
        }
        var height = Math.Max(max.Z - min.Z, 1e-3f);
        var diagonal = Math.Max(Vector3.Distance(min, max), 1e-3f);
        var lenses = new List<(int Index, float Score)>();
        for (var i = 1; i < regions.Count; i++) // region 0, the biggest, keeps the part's main role
        {
            var region = regions[i];
            var share = region.Area / total;
            var compact = perimeters[i] > 0 ? 4f * MathF.PI * region.Area / (perimeters[i] * perimeters[i]) : 1f;
            if (type == PartType.Head && share < 0.03f && region.Normal.Y < -0.45f && compact > 0.25f
                && region.Centroid.Z > min.Z + height * 0.35f)
            {
                lenses.Add((i, -region.Normal.Y * compact));
                continue;
            }
            if (type == PartType.Weapon && share < 0.02f && compact < 0.12f)
            {
                // weapons fall apart into many pieces: only thin bands (blade edges, rails) are metal
                regions[i] = region with { Role = RegionRole.Metal };
                continue;
            }
            if (share < 0.05f && compact < 0.12f)
            {
                regions[i] = region with { Role = RegionRole.Trim };
            }
        }
        foreach (var (index, _) in lenses.OrderByDescending(l => l.Score).Take(2))
        {
            regions[index] = regions[index] with { Role = RegionRole.Lens };
        }
        if (type == PartType.Pauldron)
        {
            var face = regions[0];
            var icon = Enumerable.Range(1, regions.Count - 1)
                .Where(i => regions[i].Area / total is >= 0.01f and <= 0.25f
                    && Vector3.Dot(regions[i].Normal, face.Normal) > 0.6f
                    && Vector3.Distance(regions[i].Centroid, face.Centroid) < diagonal * 0.35f)
                .OrderByDescending(i => regions[i].Area)
                .Cast<int?>()
                .FirstOrDefault();
            if (icon is { } found)
            {
                regions[found] = regions[found] with { Role = RegionRole.Icon };
            }
        }
    }

    private static void MergeInto(int small, int target, int[] parent, Dictionary<int, float> area, Dictionary<int, float> perimeter,
        Dictionary<int, Dictionary<int, float>> borders, SortedSet<(float Area, int Id)> queue)
    {
        queue.Remove((area[target], target));
        parent[small] = target; // roots are face indices, so this re-points every face of the small region
        area[target] += area[small];
        var shared = 0f;
        if (borders.Remove(small, out var smallBorders))
        {
            foreach (var (other, length) in smallBorders)
            {
                borders[other].Remove(small);
                if (other == target)
                {
                    shared = length;
                    continue;
                }
                AddBorder(borders, target, other, length);
                AddBorder(borders, other, target, length);
            }
        }
        perimeter[target] += perimeter[small] - 2 * shared;
        area.Remove(small);
        perimeter.Remove(small);
        queue.Add((area[target], target));
    }

    private static void AddBorder(Dictionary<int, Dictionary<int, float>> borders, int from, int to, float length)
    {
        if (!borders.TryGetValue(from, out var map))
        {
            borders[from] = map = new Dictionary<int, float>();
        }
        map[to] = map.GetValueOrDefault(to) + length;
    }

    private static (Vector3, Vector3, Vector3) Corners(MeshData mesh, int face) =>
        (mesh.Vertices[mesh.Indices[face * 3]], mesh.Vertices[mesh.Indices[face * 3 + 1]], mesh.Vertices[mesh.Indices[face * 3 + 2]]);

    private static int Find(int[] parent, int x)
    {
        while (parent[x] != x)
        {
            parent[x] = parent[parent[x]];
            x = parent[x];
        }
        return x;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra != rb)
        {
            parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
        }
    }
}
