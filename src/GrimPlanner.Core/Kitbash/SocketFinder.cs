using System.Numerics;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Kitbash;

/// <summary>A proposed socket with the size of the flat face it was found on.</summary>
public sealed record SocketProposal(Socket Socket, float AreaMm2, float RadiusMm);

/// <summary>
/// Proposes sockets from the flat cut faces kit parts are split along (neck, shoulders, waist,
/// wrists). Sculpted surfaces are curved, so large, roughly round flat regions are almost always
/// such cuts. The user confirms or corrects the proposals once per part.
/// </summary>
public static class SocketFinder
{
    private const float AngleToleranceDegrees = 3f;
    private const float PlaneToleranceMm = 0.08f;
    private const float MinAreaMm2 = 2f;
    private const float MinRoundness = 0.3f;
    private const int MaxTriangles = 80_000;
    /// <summary>How far out a face must sit along its own normal (0 = centre, 1 = the outer edge).</summary>
    private const float MinOuterness = 0.45f;

    public static IReadOnlyList<SocketProposal> Propose(MeshData mesh, PartType type, string partName, int maxSockets = 6, CancellationToken cancel = default)
    {
        var work = mesh.TriangleCount > MaxTriangles ? MeshReducer.Reduce(mesh, MaxTriangles) : mesh;
        cancel.ThrowIfCancellationRequested();
        var (min, max) = work.Bounds();
        var centre = (min + max) / 2;
        var halfSize = Vector3.Max((max - min) / 2, new Vector3(1e-3f));
        // cut faces sit on the outside of a part, facing away from it; steps of pegs and holes
        // inside the part, and flats in the middle of a sculpt, do not
        var candidates = FlatRegions(work, cancel)
            .Where(r => r.Area >= MinAreaMm2 && r.Roundness >= MinRoundness && Outerness(r, centre, halfSize) >= MinOuterness)
            .OrderByDescending(r => r.Area)
            .ToList();
        var regions = new List<Region>();
        foreach (var region in candidates)
        {
            // keep one face per spot: nearby faces looking the same way are the same joint
            if (regions.Any(kept => Vector3.Dot(kept.Normal, region.Normal) > 0.9f
                                    && Vector3.Distance(kept.Centroid, region.Centroid) < MathF.Max(kept.Radius, region.Radius) * 1.5f))
            {
                continue;
            }
            regions.Add(region);
            if (regions.Count == maxSockets)
            {
                break;
            }
        }
        var proposals = Label(regions, type, partName, centre);
        if (type == PartType.Head && proposals.All(p => p.Socket.Kind != SocketKind.Neck))
        {
            // many helmets end in a hollow neck with no flat face: assume the file stands upright
            // and put the neck under the middle of the head, facing down
            var radius = MathF.Min(halfSize.X, halfSize.Y) * 0.5f;
            var neck = new Socket(SocketKind.Neck, new Vector3(centre.X, centre.Y, min.Z), -Vector3.UnitZ, -Vector3.UnitY, "estimated").Normalized();
            proposals.Insert(0, new SocketProposal(neck, MathF.PI * radius * radius, radius));
        }
        return proposals;
    }

    internal sealed record Region(float Area, Vector3 Centroid, Vector3 Normal, float Radius, float Roundness);

    /// <summary>Position of a face along its normal, relative to the part's half size in that direction.</summary>
    private static float Outerness(Region region, Vector3 centre, Vector3 halfSize)
    {
        var n = region.Normal;
        var reach = MathF.Abs(n.X) * halfSize.X + MathF.Abs(n.Y) * halfSize.Y + MathF.Abs(n.Z) * halfSize.Z;
        return reach <= 0 ? 0 : Vector3.Dot(region.Centroid - centre, n) / reach;
    }

    internal static List<Region> FlatRegions(MeshData mesh, CancellationToken cancel = default)
    {
        var count = mesh.TriangleCount;
        var normals = new Vector3[count];
        var areas = new float[count];
        var centroids = new Vector3[count];
        for (var t = 0; t < count; t++)
        {
            var (a, b, c) = Corners(mesh, t);
            var cross = Vector3.Cross(b - a, c - a);
            var length = cross.Length();
            areas[t] = length * 0.5f;
            normals[t] = length > 1e-12f ? cross / length : Vector3.Zero;
            centroids[t] = (a + b + c) / 3f;
        }

        var neighbours = Neighbours(mesh);
        var visited = new bool[count];
        var order = Enumerable.Range(0, count).OrderByDescending(t => areas[t]).ToArray();
        var cosTolerance = MathF.Cos(AngleToleranceDegrees * MathF.PI / 180f);
        var regions = new List<Region>();
        var queue = new Queue<int>();
        var members = new List<int>();

        foreach (var seed in order)
        {
            if (visited[seed] || areas[seed] <= 0)
            {
                continue;
            }
            if (regions.Count % 64 == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
            var planeNormal = normals[seed];
            var planePoint = centroids[seed];
            members.Clear();
            queue.Enqueue(seed);
            visited[seed] = true;
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                members.Add(t);
                foreach (var n in neighbours[t])
                {
                    if (visited[n] || areas[n] <= 0
                        || Vector3.Dot(normals[n], planeNormal) < cosTolerance
                        || MathF.Abs(Vector3.Dot(centroids[n] - planePoint, planeNormal)) > PlaneToleranceMm)
                    {
                        continue;
                    }
                    visited[n] = true;
                    queue.Enqueue(n);
                }
            }

            var area = 0f;
            var weighted = Vector3.Zero;
            foreach (var t in members)
            {
                area += areas[t];
                weighted += centroids[t] * areas[t];
            }
            if (area < MinAreaMm2)
            {
                continue;
            }
            var centroid = weighted / area;
            var radius = 0f;
            foreach (var t in members)
            {
                var (a, b, c) = Corners(mesh, t);
                radius = MathF.Max(radius, MathF.Max(Vector3.Distance(a, centroid), MathF.Max(Vector3.Distance(b, centroid), Vector3.Distance(c, centroid))));
            }
            var roundness = radius > 0 ? area / (MathF.PI * radius * radius) : 0f;
            regions.Add(new Region(area, centroid, planeNormal, radius, roundness));
        }
        return regions;
    }

    /// <summary>
    /// Names the faces by what usually joins there. A figure faces -Y (towards the viewer of a
    /// front view), so its right side is -X. Anything unclear stays Custom for the user to name.
    /// </summary>
    internal static List<SocketProposal> Label(List<Region> regions, PartType type, string partName, Vector3 centre)
    {
        var tokens = new HashSet<string>(TextTokens.Split(partName));
        var nameSide = tokens.Contains("l") || tokens.Contains("left") ? SocketKind.ShoulderLeft
            : tokens.Contains("r") || tokens.Contains("right") ? SocketKind.ShoulderRight
            : (SocketKind?)null;

        var result = new List<SocketProposal>();
        var used = new HashSet<SocketKind>();
        for (var i = 0; i < regions.Count; i++)
        {
            var region = regions[i];
            var n = region.Normal;
            var kind = type switch
            {
                PartType.Head => n.Z < -0.6f ? SocketKind.Neck : SocketKind.Custom, // a neck looks down
                PartType.Backpack => i == 0 ? SocketKind.Back : SocketKind.Custom,
                PartType.Weapon or PartType.Shield => i == 0 ? SocketKind.Hand : SocketKind.Custom,
                PartType.Arm => i == 0 ? nameSide ?? SideFromPosition(region.Centroid, centre) : SocketKind.Hand,
                PartType.Body or PartType.FullModel => FromDirection(n, up: SocketKind.Neck, down: SocketKind.Waist, back: SocketKind.Back, sidesAreShoulders: true),
                PartType.Legs => FromDirection(n, up: SocketKind.Waist, down: SocketKind.Base, back: SocketKind.Custom, sidesAreShoulders: false),
                PartType.Base => n.Z > 0.7f ? SocketKind.Base : SocketKind.Custom,
                _ => SocketKind.Custom,
            };
            // each named joint once (the largest face wins); repeats become Custom
            if (kind != SocketKind.Custom && !used.Add(kind))
            {
                kind = SocketKind.Custom;
            }
            result.Add(new SocketProposal(new Socket(kind, region.Centroid, n, UpFor(n)).Normalized(), region.Area, region.Radius));
        }
        return result;
    }

    private static SocketKind FromDirection(Vector3 n, SocketKind up, SocketKind down, SocketKind back, bool sidesAreShoulders)
    {
        if (n.Z > 0.7f) return up;
        if (n.Z < -0.7f) return down;
        if (sidesAreShoulders && n.X > 0.7f) return SocketKind.ShoulderLeft;
        if (sidesAreShoulders && n.X < -0.7f) return SocketKind.ShoulderRight;
        if (n.Y > 0.7f) return back;
        return SocketKind.Custom;
    }

    private static SocketKind SideFromPosition(Vector3 point, Vector3 centre) =>
        point.X >= centre.X ? SocketKind.ShoulderLeft : SocketKind.ShoulderRight;

    /// <summary>Up across the face: world up projected onto it, or the figure's front (-Y) for level faces.</summary>
    private static Vector3 UpFor(Vector3 normal) =>
        MathF.Abs(normal.Z) > 0.9f ? -Vector3.UnitY : Vector3.UnitZ;

    private static (Vector3, Vector3, Vector3) Corners(MeshData mesh, int triangle) => (
        mesh.Vertices[mesh.Indices[triangle * 3]],
        mesh.Vertices[mesh.Indices[triangle * 3 + 1]],
        mesh.Vertices[mesh.Indices[triangle * 3 + 2]]);

    private static List<int>[] Neighbours(MeshData mesh)
    {
        var count = mesh.TriangleCount;
        var byEdge = new Dictionary<long, int>(count * 2);
        var neighbours = new List<int>[count];
        for (var t = 0; t < count; t++)
        {
            neighbours[t] = new List<int>(3);
        }
        for (var t = 0; t < count; t++)
        {
            for (var e = 0; e < 3; e++)
            {
                var a = mesh.Indices[t * 3 + e];
                var b = mesh.Indices[t * 3 + (e + 1) % 3];
                var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (byEdge.Remove(key, out var other))
                {
                    neighbours[t].Add(other);
                    neighbours[other].Add(t);
                }
                else
                {
                    byEdge[key] = t;
                }
            }
        }
        return neighbours;
    }
}
