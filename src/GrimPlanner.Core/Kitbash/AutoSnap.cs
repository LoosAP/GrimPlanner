using System.Numerics;
using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Kitbash;

/// <summary>The joint a newly added part snaps to: a free socket of another part, and the part's own socket that goes there.</summary>
public sealed record SnapChoice(BuildNode Parent, Socket ParentSocket, Socket Own)
{
    /// <summary>
    /// One of the two sockets was placed from the part's outline (<see cref="AutoSnap.IsEstimated"/>):
    /// its direction is a guess, so the part is only moved there, not turned, and then seated.
    /// </summary>
    public bool Loose => AutoSnap.IsEstimated(ParentSocket) || AutoSnap.IsEstimated(Own);
}

/// <summary>
/// Where a part added to a build goes by itself. Learned from building characters out of the
/// user's kits: an arm hangs from its shoulder, never from its wrist (CaptainFinal's right arm
/// snapped its wrist onto the power fist's); a weapon goes into a hand's grip; parts of an
/// assembled kit that already sit where they belong are left there.
/// </summary>
public static class AutoSnap
{
    /// <summary>Within this distance of a part of the same model, a new part counts as already in place.</summary>
    public const float InPlaceToleranceMm = 1.5f;

    /// <summary>A socket <see cref="SocketFinder"/> placed from the part's outline.</summary>
    public static bool IsEstimated(Socket socket) => socket.Label == SocketFinder.EstimatedLabel;

    /// <summary>
    /// The socket kinds a part of this type may hang from. Arms hang from a shoulder; a separate
    /// hand from its wrist (it has a wrist found on a flat face, or a grip); an arm whose shoulder
    /// has no flat face hangs nowhere (Primaris "Arm readyA R": only an estimated wrist) rather
    /// than by its wrist. Weapons and shields hang from a hand; heads from a neck, backpacks from
    /// the back, bodies and legs at the waist. Pauldrons and bases have no joint to hang from
    /// (Slide, Put on base).
    /// </summary>
    public static bool CanHangFrom(PartType type, SocketKind kind, IReadOnlyList<Socket> own, bool namedArm = false) => namedArm
        ? kind is SocketKind.ShoulderLeft or SocketKind.ShoulderRight
        : type switch
    {
        PartType.Arm => own.Any(s => s.Kind is SocketKind.ShoulderLeft or SocketKind.ShoulderRight)
            ? kind is SocketKind.ShoulderLeft or SocketKind.ShoulderRight
            : kind == SocketKind.Hand && IsSeparateHand(own),
        PartType.Weapon or PartType.Shield when IsSeparateHand(own) => kind == SocketKind.Hand,
        PartType.Weapon or PartType.Shield => kind == SocketKind.Hand,
        PartType.Head => kind == SocketKind.Neck,
        PartType.Backpack => kind == SocketKind.Back,
        PartType.Body or PartType.Legs => kind == SocketKind.Waist,
        PartType.Pauldron or PartType.Base or PartType.FullModel => false,
        _ => kind is not SocketKind.Custom and not SocketKind.Grip,
    };

    /// <summary>A separate hand: its wrist was found on a flat face, or it has a grip of its own.</summary>
    public static bool IsSeparateHand(IReadOnlyList<Socket> own) =>
        own.Any(s => s.Kind == SocketKind.Grip) || own.Any(s => s.Kind == SocketKind.Hand && !IsEstimated(s));

    /// <summary>
    /// A part named an arm ("armL_1 _shield", typed Shield because of the shield it holds) is an arm,
    /// whatever its type: it hangs from a shoulder or nowhere, never by its wrist. In the test loop
    /// the Custodes builder's shield arm hung on the sword arm's wrist.
    /// </summary>
    public static bool IsNamedArm(string partName)
    {
        var tokens = Text.TextTokens.Split(partName);
        return tokens.Contains("arm") || tokens.Contains("arms") || tokens.Any(t => t.StartsWith("arm", StringComparison.Ordinal) && t.Length <= 5 && t[3..].All(c => char.IsDigit(c) || c is 'l' or 'r'));
    }

    /// <summary>Own socket kind → parent socket kinds it fits: the same kind, and a weapon's hand socket also into a grip.</summary>
    public static bool Fits(SocketKind own, SocketKind parent, PartType type = PartType.Weapon) =>
        own == parent ? parent != SocketKind.Grip : own == SocketKind.Hand && parent == SocketKind.Grip && type is PartType.Weapon or PartType.Shield;

    /// <summary>
    /// The first free joint for <paramref name="node"/>: its own sockets in proposal order (the
    /// main joint first), each tried against the other parts in build order; a grip is preferred
    /// over a bare wrist for weapons. Null when nothing fits.
    /// </summary>
    /// <param name="socketsOf">The sockets of a part in the build, or null when they are not known yet.</param>
    /// <param name="setAside">Parts put beside the build because nothing fitted: nothing snaps onto them.</param>
    public static SnapChoice? Choose(Build build, BuildNode node, PartType type, Func<BuildNode, IReadOnlyList<Socket>?> socketsOf, Func<BuildNode, bool>? setAside = null)
    {
        if (socketsOf(node) is not { } own)
        {
            return null;
        }
        // a weapon-typed hand ("hand flamer" small enough to be a hand) holds weapons, it never goes into another grip
        var namedArm = IsNamedArm(node.Name);
        var fitsAs = own.Any(s => s.Kind == SocketKind.Grip) || namedArm ? PartType.Arm : type;
        foreach (var mine in own.Where(s => CanHangFrom(type, s.Kind, own, namedArm)))
        {
            SnapChoice? fallback = null;
            foreach (var candidate in build.Nodes.Where(n => n != node && !IsBelow(build, n, node) && setAside?.Invoke(n) != true))
            {
                foreach (var parentSocket in socketsOf(candidate) ?? Array.Empty<Socket>())
                {
                    if (!Fits(mine.Kind, parentSocket.Kind, fitsAs) || Taken(build, candidate, parentSocket))
                    {
                        continue;
                    }
                    if (mine.Kind == SocketKind.Hand && parentSocket.Kind == SocketKind.Hand && fitsAs is PartType.Weapon or PartType.Shield)
                    {
                        fallback ??= new SnapChoice(candidate, parentSocket, mine); // a wrist will do if no hand offers a grip
                        continue;
                    }
                    return new SnapChoice(candidate, parentSocket, mine);
                }
            }
            if (fallback is not null)
            {
                return fallback;
            }
        }
        return null;
    }

    /// <summary>
    /// A loose snap: the part keeps its turn and is moved so its socket lands on the parent's
    /// socket (both in build space). Returns the part's new build-space transform.
    /// </summary>
    public static Matrix4x4 LooseTransform(Matrix4x4 partWorld, Socket own, Socket parentInBuild)
    {
        var ownInBuild = Vector3.Transform(own.Position, partWorld);
        return partWorld * Matrix4x4.CreateTranslation(parentInBuild.Position - ownInBuild);
    }

    /// <summary>
    /// Which way a loosely snapped part is seated: at a waist or neck straight up or down towards the
    /// parent, as a figure stands upright (a torso drops onto the hips, a head into its collar, legs
    /// added under a torso rise into it); any other joint along the parent socket's normal. A walking
    /// pose's hips are cut on a slant (Legs_2A: 28°), and seating along that slant slid foreign torsos
    /// 4–9 mm sideways: in the library sweep 20 of 72 marine torsos sat off the hips, 7 of them loose
    /// snaps that seating straight down puts back on.
    /// </summary>
    public static Vector3 SeatDirection(Socket parentInBuild) =>
        parentInBuild.Kind is SocketKind.Waist or SocketKind.Neck
            ? (parentInBuild.Normal.Z < 0 ? Vector3.UnitZ : -Vector3.UnitZ)
            : -Vector3.Normalize(parentInBuild.Normal);

    /// <summary>
    /// True when a part added from the same model as other parts of the build already touches one
    /// of them where it lies: assembled kits are exported in place, and snapping would move it away.
    /// Only for a loadout in assembled pose (see <see cref="LoadoutIsAssembled"/>): parts of a print
    /// layout pile up at the origin and touch everything there.
    /// </summary>
    public static bool AlreadyInPlace(PartBounds added, IEnumerable<PartBounds> sameModelParts) =>
        sameModelParts.Any(p => p.Touches(added, InPlaceToleranceMm));

    /// <summary>
    /// Whether a loadout's parts lie where they belong on the figure: assembled as a whole, or
    /// around its biggest part with a few strays (<see cref="KitLayoutDetector.CoreGroup"/>).
    /// Primaris Builder's "Arms" folder (arms all centred on the origin) is not; CaptainFinal's
    /// parts are.
    /// </summary>
    public static bool LoadoutIsAssembled(IReadOnlyList<PartBounds> parts)
    {
        if (parts.Count < 2)
        {
            return false;
        }
        var biggestFirst = parts.OrderByDescending(p => MathF.Max(p.Size.X, 0) * MathF.Max(p.Size.Y, 0) * MathF.Max(p.Size.Z, 0)).ToList();
        return KitLayoutDetector.Detect(biggestFirst) == KitLayout.AssembledPose || KitLayoutDetector.CoreGroup(biggestFirst) is not null;
    }

    /// <summary>A socket is taken when a child hangs on it, or when its own part hangs from it.</summary>
    internal static bool Taken(Build build, BuildNode candidate, Socket socket) =>
        build.Children(candidate).Any(c => c.Attachment is { } a && a.ParentKind == socket.Kind && a.ParentLabel == socket.Label)
        || (candidate.Attachment is { } own && own.ChildKind == socket.Kind && own.ChildLabel == socket.Label);

    internal static bool IsBelow(Build build, BuildNode node, BuildNode ancestor)
    {
        var guard = 0;
        for (var p = node.ParentId is { } id ? build.Find(id) : null; p is not null && guard++ <= build.Nodes.Count; p = p.ParentId is { } next ? build.Find(next) : null)
        {
            if (p == ancestor)
            {
                return true;
            }
        }
        return false;
    }
}
