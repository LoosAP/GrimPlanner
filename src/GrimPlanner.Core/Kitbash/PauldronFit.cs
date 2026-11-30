using System.Numerics;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// Puts a pauldron on a shoulder: turned so its open side faces the body, above the arm, ready to
/// be slid in (<see cref="KitFitter"/>). Pauldrons have no joint face, and kits export them facing
/// different ways (the Primaris blank pad's face looks −Y, the Raven Guard Moritat's +Y), so in the
/// test loop every pad needed a hand-made quarter turn. The open side is found with rays: from the
/// open side they run deep into the shell, from the face they stop at once. Checked on eight real
/// pads (Primaris, Moritat, Black Templars, RG Indomitus, Malum Caedo): all right.
/// </summary>
public static class PauldronFit
{
    /// <summary>How far the pad's top stands above the arm's top before it slides in.</summary>
    public const float AboveArmMm = 1.5f;
    /// <summary>How far outside the arm the pad starts its slide.</summary>
    public const float OutsideArmMm = 6f;
    /// <summary>
    /// How far past the shoulder joint the pad's inner edge may slide. A pad started over a raised
    /// arm rides high, glides along the top of the torso and keeps finding contact there; in the
    /// library sweep 120 of 1104 placements sank 4–11 mm into the chest. Pads that seat well stop
    /// within about a millimetre of the joint.
    /// </summary>
    public const float PastJointMm = 1f;
    private const int RaysPerSide = 7;
    /// <summary>The open side must beat the others by this share of the pad's size, else it is unclear.</summary>
    private const float ClearMargin = 0.02f;

    /// <summary>
    /// The horizontal side (±X or ±Y, in the pad's file space) where the pad is open, or null when no
    /// side stands out (a flat plate, a closed lump).
    /// </summary>
    public static Vector3? OpenSide(MeshData mesh)
    {
        if (mesh.TriangleCount == 0)
        {
            return null;
        }
        var (min, max) = mesh.Bounds();
        var centre = (min + max) / 2;
        var size = max - min;
        var sides = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY };
        var depths = new float[sides.Length];
        for (var s = 0; s < sides.Length; s++)
        {
            var side = sides[s];
            var alongX = MathF.Abs(side.X) > 0.5f;
            var across = alongX ? Vector3.UnitY : Vector3.UnitX;
            var along = alongX ? size.X : size.Y;
            var width = alongX ? size.Y : size.X;
            if (along <= 0)
            {
                return null;
            }
            float total = 0;
            for (var i = 1; i <= RaysPerSide; i++)
            {
                for (var k = 1; k <= RaysPerSide; k++)
                {
                    var origin = centre + side * (along / 2 + 1)
                        + across * ((i / (RaysPerSide + 1f) - 0.5f) * width * 0.8f)
                        + Vector3.UnitZ * ((k / (RaysPerSide + 1f) - 0.5f) * size.Z * 0.8f);
                    var hit = MeshPicking.Raycast(mesh, origin, -side);
                    total += MathF.Min(hit?.Distance ?? along + 1, along + 1) - 1; // a ray through a gap counts as all the way
                }
            }
            depths[s] = total / (RaysPerSide * RaysPerSide) / along;
        }
        var best = Array.IndexOf(depths, depths.Max());
        var runnerUp = depths.Where((_, i) => i != best).Max();
        return depths[best] - runnerUp >= ClearMargin ? sides[best] : null;
    }

    /// <summary>The quarter turn about Z that makes <paramref name="openSide"/> look along <paramref name="towardsBody"/> (both horizontal).</summary>
    public static Matrix4x4 Turn(Vector3 openSide, Vector3 towardsBody)
    {
        var from = MathF.Atan2(openSide.Y, openSide.X);
        var to = MathF.Atan2(towardsBody.Y, towardsBody.X);
        var quarters = MathF.Round((to - from) / (MathF.PI / 2));
        return Matrix4x4.CreateRotationZ(quarters * MathF.PI / 2);
    }

    /// <summary>
    /// Where the pad starts before sliding in: turned (about its own centre) to open towards the body,
    /// its top <see cref="AboveArmMm"/> over the arm's top, centred on the arm front to back, and
    /// <see cref="OutsideArmMm"/> outside the arm. Returns the pad's build-space transform.
    /// </summary>
    /// <param name="padWorld">The pad's current build-space transform (its turn is kept apart from the quarter turn).</param>
    /// <param name="pad">The pad's box in its file space.</param>
    /// <param name="arm">The arm's box in build space.</param>
    /// <param name="towardsBody">Horizontal direction from the arm to the body (−X for a left arm).</param>
    public static Matrix4x4 StartPose(Matrix4x4 padWorld, PartBounds pad, Vector3? openSide, PartBounds arm, Vector3 towardsBody)
    {
        var centre = (pad.Min + pad.Max) / 2;
        var turned = padWorld;
        if (openSide is { } open)
        {
            var worldOpen = Vector3.Normalize(Vector3.TransformNormal(open, padWorld));
            var worldCentre = Vector3.Transform(centre, padWorld);
            turned = padWorld * Matrix4x4.CreateTranslation(-worldCentre) * Turn(worldOpen, towardsBody) * Matrix4x4.CreateTranslation(worldCentre);
        }
        var box = BasePlacement.WorldBounds(pad, turned);
        var outside = -towardsBody;
        var armOuter = Vector3.Dot(outside, Vector3.UnitX) > 0 ? arm.Max.X : arm.Min.X;
        var padInner = Vector3.Dot(outside, Vector3.UnitX) > 0 ? box.Min.X : box.Max.X;
        var shift = new Vector3(
            armOuter - padInner + MathF.Sign(outside.X) * OutsideArmMm,
            (arm.Min.Y + arm.Max.Y) / 2 - (box.Min.Y + box.Max.Y) / 2,
            arm.Max.Z + AboveArmMm - box.Max.Z);
        return turned * Matrix4x4.CreateTranslation(shift);
    }

    /// <summary>
    /// How far the pad (its build-space box <paramref name="pad"/>) may slide along <paramref name="towardsBody"/>
    /// before its inner edge passes <see cref="PastJointMm"/> beyond the shoulder joint; 0 when it is already there.
    /// </summary>
    public static float SlideLimit(PartBounds pad, Vector3 joint, Vector3 towardsBody)
    {
        var inner = towardsBody.X < 0 ? pad.Min.X : pad.Max.X;
        return MathF.Max(0, (inner - joint.X) * -MathF.Sign(towardsBody.X) + PastJointMm);
    }

    /// <summary>How far from the shoulder joint the arm counts as its shoulder (a Primaris shoulder ball is about 10 mm across).</summary>
    public const float ShoulderRadiusMm = 8f;

    /// <summary>
    /// The build-space box of the arm's shoulder: its vertices within <see cref="ShoulderRadiusMm"/> of the
    /// shoulder joint. A raised or reaching arm's whole box lies far in front of the shoulder, and a pad
    /// started over it hung beside the elbow; the shoulder's box puts it over the joint. Null when no
    /// vertex is that near (the caller then falls back to the whole arm).
    /// </summary>
    public static PartBounds? ShoulderBox(MeshData arm, Matrix4x4 armWorld, Vector3 joint, float radius = ShoulderRadiusMm)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var found = false;
        foreach (var v in arm.Vertices)
        {
            var p = Vector3.Transform(v, armWorld);
            if (Vector3.DistanceSquared(p, joint) <= radius * radius)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                found = true;
            }
        }
        return found ? new PartBounds("shoulder", min, max) : null;
    }
}
