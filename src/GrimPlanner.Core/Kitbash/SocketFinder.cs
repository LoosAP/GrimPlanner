using System.Numerics;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Text;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// A proposed socket with the size of the flat face it was found on. An estimated socket (no flat
/// face, placed from the part's outline) has <see cref="AreaMm2"/> 0 and the label "estimated".
/// </summary>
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
    /// <summary>
    /// A body this tall stands on its own feet: its lowest flat face is the base and it has no waist
    /// cut. Terminator torsos reach 33 mm, so a name saying torso without legs vetoes it.
    /// </summary>
    private const float FullBodyMinHeightMm = 30f;
    /// <summary>How close to the lowest point a full body's down-facing face must be to count as its feet.</summary>
    private const float FeetToleranceMm = 1.5f;
    /// <summary>
    /// A separate hand is small; a part named for its hand or fist that is longer than this is a
    /// whole arm ("PowerFist", 18-20 mm) or a hand holding a weapon, and keeps the arm rules.
    /// </summary>
    private const float MaxHandLengthMm = 12.5f;
    /// <summary>Thickness of the top or bottom layer of vertices an estimated neck or waist is centred on.</summary>
    private const float BodySliceMm = 1.5f;
    /// <summary>
    /// A small legs face (under <see cref="LegsWaistMinAreaMm2"/>) this far below the part's top is
    /// not the waist cut but the top of a hip plate beside a rising hip ball (the Primaris Builder
    /// legs): the torso sits on the legs' top. Seating it on the plate tipped it over or left the
    /// hip ball showing. Real waist cuts in the library are 17 mm² and larger.
    /// </summary>
    private const float LegsWaistBelowTopMm = 1.0f;
    private const float LegsWaistMinAreaMm2 = 15f;
    /// <summary>Thickness of the bottom layer of vertices an estimated wrist is centred on.</summary>
    private const float WristSliceMm = 1f;
    /// <summary>Cosine within which an arm face counts as looking straight at the body (about 25 degrees).</summary>
    private const float StraightCos = 0.9f;
    /// <summary>The label of a socket placed from the part's outline rather than found on a flat face.</summary>
    public const string EstimatedLabel = "estimated";

    // Not PartClassifier's arm words: those include "arm" and lack "grip".
    private static readonly HashSet<string> HandWords = new(StringComparer.Ordinal) { "hand", "hands", "fist", "gauntlet", "grip" };
    private static readonly HashSet<string> TorsoWords = new(StringComparer.Ordinal) { "torso", "torsos", "chest", "breastplate", "carapace" };
    private static readonly HashSet<string> LegWords = new(StringComparer.Ordinal) { "leg", "legs", "foot", "feet", "greaves" };

    public static IReadOnlyList<SocketProposal> Propose(MeshData mesh, PartType type, string partName, int maxSockets = 6, CancellationToken cancel = default)
    {
        // a part named an arm is labelled as an arm even when the shield it holds made it a Shield
        // (Custodes "armL_1 _shield"), so it gets a shoulder to hang from
        if (type is PartType.Shield or PartType.Weapon && AutoSnap.IsNamedArm(partName))
        {
            type = PartType.Arm;
        }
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
        var proposals = Label(regions, type, partName, centre, min, max);
        AddEstimates(proposals, work, type, partName, min, max);
        return proposals;
    }

    /// <summary>
    /// Joints every part of a type has but that were not found as flat faces (ball joints, hollow
    /// necks, sculpted wrists). They assume the file stands upright and sit on the middle of the
    /// part's top or bottom layer of vertices.
    /// </summary>
    private static void AddEstimates(List<SocketProposal> proposals, MeshData mesh, PartType type, string partName, Vector3 min, Vector3 max)
    {
        bool Has(SocketKind kind) => proposals.Any(p => p.Socket.Kind == kind);
        switch (type)
        {
            case PartType.Head when !Has(SocketKind.Neck):
                // many helmets end in a hollow neck with no flat face
                proposals.Insert(0, Estimate(mesh, SocketKind.Neck, top: false, BodySliceMm, min, max));
                break;
            case PartType.Body:
                if (!Has(SocketKind.Neck))
                {
                    proposals.Add(Estimate(mesh, SocketKind.Neck, top: true, BodySliceMm, min, max));
                }
                // a full figure stands on its feet and has no waist cut
                if (!Has(SocketKind.Waist) && !IsFullBody(Tokens(partName), type, min, max))
                {
                    proposals.Add(Estimate(mesh, SocketKind.Waist, top: false, BodySliceMm, min, max));
                }
                break;
            case PartType.Legs:
                // a small face below the legs' top is a hip plate, not the waist: the waist is on the
                // top. Legs with no waist face keep none (a torso added to them is set aside).
                var waist = proposals.FindIndex(p => p.Socket.Kind == SocketKind.Waist);
                if (waist >= 0 && proposals[waist].AreaMm2 < LegsWaistMinAreaMm2
                               && max.Z - proposals[waist].Socket.Position.Z > LegsWaistBelowTopMm)
                {
                    proposals[waist] = proposals[waist] with { Socket = proposals[waist].Socket with { Kind = SocketKind.Custom } };
                    proposals.Add(Estimate(mesh, SocketKind.Waist, top: true, BodySliceMm, min, max));
                }
                break;
            case PartType.Arm when !Has(SocketKind.Hand) && !IsHand(Tokens(partName), type, min, max):
                proposals.Add(Estimate(mesh, SocketKind.Hand, top: false, WristSliceMm, min, max));
                break;
        }
    }

    /// <summary>
    /// An estimated socket on the middle (bounding box centre) of the vertices within
    /// <paramref name="sliceMm"/> of the part's top or bottom, at the part's top or bottom height,
    /// facing straight up or down.
    /// </summary>
    private static SocketProposal Estimate(MeshData mesh, SocketKind kind, bool top, float sliceMm, Vector3 min, Vector3 max)
    {
        var limit = top ? max.Z - sliceMm : min.Z + sliceMm;
        var low = new Vector2(float.MaxValue);
        var high = new Vector2(float.MinValue);
        foreach (var index in mesh.Indices)
        {
            var v = mesh.Vertices[index];
            if (top ? v.Z >= limit : v.Z <= limit)
            {
                low = Vector2.Min(low, new Vector2(v.X, v.Y));
                high = Vector2.Max(high, new Vector2(v.X, v.Y));
            }
        }
        if (low.X > high.X)
        {
            // no triangles at all: fall back to the box
            low = new Vector2(min.X, min.Y);
            high = new Vector2(max.X, max.Y);
        }
        var middle = (low + high) / 2;
        var radius = MathF.Max(MathF.Min(high.X - low.X, high.Y - low.Y) / 2, 0.5f);
        var normal = top ? Vector3.UnitZ : -Vector3.UnitZ;
        var socket = new Socket(kind, new Vector3(middle.X, middle.Y, top ? max.Z : min.Z), normal, UpFor(normal), EstimatedLabel).Normalized();
        return new SocketProposal(socket, 0f, radius);
    }

    /// <summary>The largest face (after the wrist, index 0) standing across the wrist's direction, or -1.</summary>
    private static int GripIndex(List<Region> regions)
    {
        for (var i = 1; i < regions.Count; i++)
        {
            if (MathF.Abs(Vector3.Dot(regions[i].Normal, regions[0].Normal)) < 0.5f)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>A separate hand ("Hand_grip", "bolt pistol hand"): named for a hand but not for an arm.</summary>
    private static bool IsHand(HashSet<string> tokens, PartType type, Vector3 min, Vector3 max)
    {
        var size = max - min;
        return type is PartType.Arm or PartType.Weapon or PartType.Other
               && tokens.Overlaps(HandWords) && !tokens.Contains("arm") && !tokens.Contains("arms")
               && MathF.Max(size.X, MathF.Max(size.Y, size.Z)) <= MaxHandLengthMm;
    }

    /// <summary>A whole figure from the feet up, not a torso: tall enough, and not named a torso without legs.</summary>
    private static bool IsFullBody(HashSet<string> tokens, PartType type, Vector3 min, Vector3 max) =>
        type is PartType.Body or PartType.FullModel
        && max.Z - min.Z >= FullBodyMinHeightMm
        && !(tokens.Overlaps(TorsoWords) && !tokens.Overlaps(LegWords));

    private static HashSet<string> Tokens(string partName) => new(TextTokens.Split(partName));

    /// <summary>The shoulder a part's name asks for ("Arm_L", "left pauldron"), or null when it doesn't say.</summary>
    public static SocketKind? SideFromName(string partName) => SideFromTokens(Tokens(partName));

    private static SocketKind? SideFromTokens(HashSet<string> tokens) =>
        tokens.Contains("l") || tokens.Contains("left") ? SocketKind.ShoulderLeft
        : tokens.Contains("r") || tokens.Contains("right") ? SocketKind.ShoulderRight
        : null;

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
    /// <paramref name="min"/> and <paramref name="max"/> are the part's bounds.
    /// </summary>
    internal static List<SocketProposal> Label(List<Region> regions, PartType type, string partName, Vector3 centre, Vector3 min, Vector3 max)
    {
        var tokens = Tokens(partName);
        var nameSide = SideFromTokens(tokens);
        var hand = IsHand(tokens, type, min, max);
        var (shoulderIndex, handIndex) = type == PartType.Arm ? ArmJoints(regions, nameSide) : (-1, -1);
        var fullBody = IsFullBody(tokens, type, min, max);

        var result = new List<SocketProposal>();
        var used = new HashSet<SocketKind>();
        for (var i = 0; i < regions.Count; i++)
        {
            var region = regions[i];
            var n = region.Normal;
            // a separate hand joins an arm at its largest face, whatever its type says; the largest face
            // across from that wrist is where it holds a weapon (Primaris "Hand_grip": wrist -X, grip on top)
            var kind = hand ? (i == 0 ? SocketKind.Hand : i == GripIndex(regions) ? SocketKind.Grip : SocketKind.Custom) : type switch
            {
                PartType.Head => n.Z < -0.6f ? SocketKind.Neck : SocketKind.Custom, // a neck looks down
                PartType.Backpack => i == 0 ? SocketKind.Back : SocketKind.Custom,
                PartType.Weapon or PartType.Shield => i == 0 ? SocketKind.Hand : SocketKind.Custom,
                PartType.Arm => i == shoulderIndex ? nameSide ?? SideFromPosition(region.Centroid, centre)
                    : i == handIndex ? SocketKind.Hand : SocketKind.Custom,
                PartType.Body or PartType.FullModel => FromDirection(n, up: SocketKind.Neck, down: SocketKind.Waist, back: SocketKind.Back, sidesAreShoulders: true),
                PartType.Legs => FromDirection(n, up: SocketKind.Waist, down: SocketKind.Base, back: SocketKind.Custom, sidesAreShoulders: false),
                PartType.Base => n.Z > 0.7f ? SocketKind.Base : SocketKind.Custom,
                _ => SocketKind.Custom,
            };
            // a full figure's feet stand on the base; its waist is not cut, so other faces looking down
            // (under a cape, a raised foot) are left for the user to name
            if (kind == SocketKind.Waist && fullBody)
            {
                kind = region.Centroid.Z - min.Z <= FeetToleranceMm ? SocketKind.Base : SocketKind.Custom;
            }
            // each named joint once (the largest face wins); repeats become Custom
            if (kind != SocketKind.Custom && !used.Add(kind))
            {
                kind = SocketKind.Custom;
            }
            result.Add(new SocketProposal(new Socket(kind, region.Centroid, n, UpFor(n)).Normalized(), region.Area, region.Radius));
        }
        return result;
    }

    /// <summary>
    /// Which faces of an arm are the shoulder and the wrist (-1 for none). With a side in the name,
    /// the shoulder is the largest face looking towards the body (a left arm hangs on the +X side,
    /// so its shoulder looks -X), preferring faces that look straight at it; otherwise, or if no
    /// face does, the largest face. The wrist is the lowest face looking down, or else the largest
    /// other face not looking towards the body; with neither, an estimated wrist is added later.
    /// </summary>
    private static (int Shoulder, int Hand) ArmJoints(List<Region> regions, SocketKind? nameSide)
    {
        bool TowardsBody(Region r) => nameSide == SocketKind.ShoulderLeft ? r.Normal.X < -0.5f
            : nameSide == SocketKind.ShoulderRight && r.Normal.X > 0.5f;

        if (regions.Count == 0)
        {
            return (-1, -1);
        }
        // a face looking straight at the body beats a larger slanted one (a sleeve edge, a pouch)
        var shoulder = regions.FindIndex(r => TowardsBody(r) && MathF.Abs(r.Normal.X) >= StraightCos);
        if (shoulder < 0)
        {
            shoulder = Math.Max(regions.FindIndex(TowardsBody), 0);
        }
        var hand = -1;
        for (var i = 0; i < regions.Count; i++)
        {
            if (i != shoulder && regions[i].Normal.Z < -0.5f && (hand < 0 || regions[i].Centroid.Z < regions[hand].Centroid.Z))
            {
                hand = i;
            }
        }
        if (hand < 0)
        {
            hand = Enumerable.Range(0, regions.Count).FirstOrDefault(i => i != shoulder && !TowardsBody(regions[i]), -1);
        }
        return (shoulder, hand);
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
