using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class SocketFinderTests
{
    /// <summary>
    /// A closed cylinder along <paramref name="axis"/> with flat end caps: the caps stand for cut
    /// faces, the many-sided wall for a sculpted (curved) surface.
    /// </summary>
    private static MeshData Cylinder(Vector3 start, Vector3 axis, float radius, float length, int sides = 128)
    {
        axis = Vector3.Normalize(axis);
        var helper = MathF.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(axis, helper));
        var v = Vector3.Cross(axis, u);
        var end = start + axis * length;
        var triangles = new List<(Vector3, Vector3, Vector3)>();
        for (var i = 0; i < sides; i++)
        {
            float a0 = MathF.Tau * i / sides, a1 = MathF.Tau * (i + 1) / sides;
            var d0 = (u * MathF.Cos(a0) + v * MathF.Sin(a0)) * radius;
            var d1 = (u * MathF.Cos(a1) + v * MathF.Sin(a1)) * radius;
            // counter-clockwise seen from outside, as STL expects
            triangles.Add((start + d0, end + d1, end + d0));   // wall
            triangles.Add((start + d0, start + d1, end + d1));
            triangles.Add((end, end + d0, end + d1));           // cap at the end, facing +axis
            triangles.Add((start, start + d1, start + d0));     // cap at the start, facing -axis
        }
        var proposals = StlReader.Read(new MemoryStream(StlFiles.Binary(triangles, header: "binary")));
        return proposals;
    }

    /// <summary>A closed, finely tessellated ellipsoid: a part with no flat face at all.</summary>
    private static MeshData Ellipsoid(Vector3 centre, Vector3 radii)
    {
        var triangles = new List<(Vector3, Vector3, Vector3)>();
        const int rings = 30, segments = 60;
        Vector3 P(int ring, int segment)
        {
            var theta = MathF.PI * ring / rings;
            var phi = MathF.Tau * segment / segments;
            return centre + new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Sin(theta) * MathF.Sin(phi), MathF.Cos(theta)) * radii;
        }
        for (var r = 0; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                triangles.Add((P(r, s), P(r + 1, s), P(r + 1, s + 1)));
                triangles.Add((P(r, s), P(r + 1, s + 1), P(r, s + 1)));
            }
        }
        return StlReader.Read(new MemoryStream(StlFiles.Binary(triangles, header: "binary")));
    }

    /// <summary>A flat face as the region finder reports it.</summary>
    private static SocketFinder.Region Face(float x, float y, float z, Vector3 normal, float area) =>
        new(area, new Vector3(x, y, z), Vector3.Normalize(normal), MathF.Sqrt(area / MathF.PI), 1f);

    private static List<SocketKind> LabelKinds(PartType type, string name, float height, params SocketFinder.Region[] faces) =>
        SocketFinder.Label(faces.ToList(), type, name, new Vector3(0, 0, height / 2), new Vector3(-5, -5, 0), new Vector3(5, 5, height))
            .Select(p => p.Socket.Kind).ToList();

    [Fact]
    public void Torso_cut_faces_become_neck_and_waist()
    {
        var torso = Cylinder(new Vector3(0, 0, 0), Vector3.UnitZ, radius: 5, length: 14);

        var sockets = SocketFinder.Propose(torso, PartType.Body, "torso");

        var neck = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Neck);
        var waist = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Waist);
        Assert.True(Vector3.Distance(new Vector3(0, 0, 14), neck.Socket.Position) < 0.05f, neck.Socket.Position.ToString());
        Assert.True(Vector3.Dot(neck.Socket.Normal, Vector3.UnitZ) > 0.99f);
        Assert.True(Vector3.Dot(waist.Socket.Normal, -Vector3.UnitZ) > 0.99f);
        Assert.InRange(neck.AreaMm2, 75f, 80f);
        Assert.Equal(2, sockets.Count); // the curved wall is not a socket
    }

    [Fact]
    public void Arm_shoulder_side_comes_from_the_name_and_the_other_end_is_the_hand()
    {
        var arm = Cylinder(new Vector3(0, 0, 0), Vector3.UnitX, radius: 3, length: 12);

        var right = SocketFinder.Propose(arm, PartType.Arm, "Arm_readyA_R");

        Assert.Equal(SocketKind.ShoulderRight, right[0].Socket.Kind);
        Assert.Equal(SocketKind.Hand, right[1].Socket.Kind);
    }

    [Fact]
    public void Head_gets_a_neck_and_sockets_are_unit_length_with_perpendicular_up()
    {
        var head = Cylinder(new Vector3(0, 0, 30), Vector3.UnitZ, radius: 3, length: 7);

        var sockets = SocketFinder.Propose(head, PartType.Head, "head");

        var neck = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Neck);
        Assert.True(neck.Socket.Normal.Z < -0.99f, "the neck must face down");
        Assert.All(sockets, s =>
        {
            Assert.InRange(s.Socket.Normal.Length(), 0.999f, 1.001f);
            Assert.True(MathF.Abs(Vector3.Dot(s.Socket.Normal, s.Socket.Up)) < 1e-3f);
        });
    }

    [Fact]
    public void Smooth_shape_without_flat_faces_gives_no_sockets()
    {
        // a tetrahedron's faces are flat, so use a finely tessellated sphere-like shape instead
        var triangles = new List<(Vector3, Vector3, Vector3)>();
        const int rings = 40, segments = 80;
        Vector3 P(int ring, int segment)
        {
            var theta = MathF.PI * ring / rings;
            var phi = MathF.Tau * segment / segments;
            return new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Sin(theta) * MathF.Sin(phi), MathF.Cos(theta)) * 6f;
        }
        for (var r = 0; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                triangles.Add((P(r, s), P(r + 1, s), P(r + 1, s + 1)));
                triangles.Add((P(r, s), P(r + 1, s + 1), P(r, s + 1)));
            }
        }
        var sphere = StlReader.Read(new MemoryStream(StlFiles.Binary(triangles, header: "binary")));

        Assert.DoesNotContain(SocketFinder.Propose(sphere, PartType.Body, "orb"), s => s.AreaMm2 > 0);
    }

    [Fact]
    public void Head_without_a_flat_neck_gets_an_estimated_one_underneath()
    {
        // a hollow-necked helmet seen as a closed, rounded shape: no flat face at all
        var triangles = new List<(Vector3, Vector3, Vector3)>();
        const int rings = 30, segments = 60;
        Vector3 P(int ring, int segment)
        {
            var theta = MathF.PI * ring / rings;
            var phi = MathF.Tau * segment / segments;
            return new Vector3(MathF.Sin(theta) * MathF.Cos(phi) * 3.5f, MathF.Sin(theta) * MathF.Sin(phi) * 4.5f, 30 + MathF.Cos(theta) * 4f);
        }
        for (var r = 0; r < rings; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                triangles.Add((P(r, s), P(r + 1, s), P(r + 1, s + 1)));
                triangles.Add((P(r, s), P(r + 1, s + 1), P(r, s + 1)));
            }
        }
        var helmet = StlReader.Read(new MemoryStream(StlFiles.Binary(triangles, header: "binary")));

        var neck = Assert.Single(SocketFinder.Propose(helmet, PartType.Head, "helm"), s => s.Socket.Kind == SocketKind.Neck);

        Assert.True(Vector3.Distance(new Vector3(0, 0, 26), neck.Socket.Position) < 0.2f, neck.Socket.Position.ToString());
        Assert.Equal("estimated", neck.Socket.Label);
    }

    [Fact]
    public void Named_arm_shoulder_is_the_face_looking_straight_at_the_body_not_the_largest()
    {
        // LeftArmVet2.0: a larger slanted face used to win the shoulder and the real joint became the hand
        var left = LabelKinds(PartType.Arm, "LeftArmVet2.0", 13,
            Face(1.5f, -2.6f, 9.5f, new Vector3(-0.73f, -0.29f, 0.62f), 14.9f),
            Face(0, -2.6f, 9.7f, -Vector3.UnitX, 13.7f));
        var right = LabelKinds(PartType.Arm, "Arm_readyA_R", 13,
            Face(-1.5f, 0, 9.5f, new Vector3(0.73f, 0.29f, 0.62f), 14.9f),
            Face(0, 0, 9.7f, Vector3.UnitX, 13.7f));

        // the slanted face looks towards the body too, so it is not the wrist either
        Assert.Equal(new[] { SocketKind.Custom, SocketKind.ShoulderLeft }, left);
        Assert.Equal(new[] { SocketKind.Custom, SocketKind.ShoulderRight }, right);
    }

    [Fact]
    public void Named_arm_without_a_face_towards_the_body_keeps_the_largest_face_as_shoulder()
    {
        var kinds = LabelKinds(PartType.Arm, "Arm_L", 13,
            Face(0, -4, 6, -Vector3.UnitY, 10),
            Face(0, 0, 0, -Vector3.UnitZ, 6));

        Assert.Equal(new[] { SocketKind.ShoulderLeft, SocketKind.Hand }, kinds);
    }

    [Fact]
    public void Arm_wrist_is_the_lowest_face_looking_down()
    {
        var kinds = LabelKinds(PartType.Arm, "Arm_L", 13,
            Face(-4, 0, 11, -Vector3.UnitX, 12),
            Face(0, -4, 6, -Vector3.UnitY, 10),
            Face(0, 0, 5, -Vector3.UnitZ, 8),
            Face(0, 1, 0.5f, -Vector3.UnitZ, 4));

        Assert.Equal(new[] { SocketKind.ShoulderLeft, SocketKind.Custom, SocketKind.Custom, SocketKind.Hand }, kinds);
    }

    [Theory]
    [InlineData("Hand grip", PartType.Arm)]
    [InlineData("bolt pistol hand", PartType.Arm)]
    [InlineData("hands", PartType.Weapon)]
    [InlineData("fist", PartType.Arm)]
    [InlineData("Gauntlet", PartType.Weapon)]
    public void Separate_hand_joins_an_arm_at_its_largest_face(string name, PartType type)
    {
        var kinds = LabelKinds(type, name, 5,
            Face(-2.7f, 0, 3.3f, -Vector3.UnitX, 4.3f),
            Face(0, 0, 5, Vector3.UnitZ, 4.1f));

        // the top face stands across the wrist: that is where the weapon goes
        Assert.Equal(new[] { SocketKind.Hand, SocketKind.Grip }, kinds);
    }

    [Fact]
    public void A_hand_face_parallel_to_the_wrist_is_no_grip()
    {
        var kinds = LabelKinds(PartType.Arm, "Hand_grip", 5,
            Face(-2.7f, 0, 3.3f, -Vector3.UnitX, 4.3f),
            Face(2.5f, 0, 3.3f, Vector3.UnitX, 3f),
            Face(0, 1.8f, 3, Vector3.UnitY, 2.6f));

        Assert.Equal(new[] { SocketKind.Hand, SocketKind.Custom, SocketKind.Grip }, kinds);
    }

    [Theory]
    [InlineData("PowerFist R", 19.8f)]   // too long for a separate hand: a whole arm
    [InlineData("Gauntlet R", 17.7f)]
    [InlineData("chainaxe hand R", 20)]  // an arm holding a weapon
    public void Fists_and_long_hand_parts_keep_the_arm_rules(string name, float height)
    {
        var kinds = LabelKinds(PartType.Arm, name, height,
            Face(4, 0, height - 2, Vector3.UnitX, 12),
            Face(0, 0, 0, -Vector3.UnitZ, 6));

        Assert.Equal(new[] { SocketKind.ShoulderRight, SocketKind.Hand }, kinds);
    }

    [Fact]
    public void Arm_named_for_its_hand_is_still_an_arm()
    {
        var kinds = LabelKinds(PartType.Arm, "Arm_fist_R", 13,
            Face(4, 0, 11, Vector3.UnitX, 12),
            Face(0, 0, 0, -Vector3.UnitZ, 6));

        Assert.Equal(new[] { SocketKind.ShoulderRight, SocketKind.Hand }, kinds);
    }

    [Fact]
    public void Full_body_stands_on_a_base_while_a_torso_has_a_waist()
    {
        var feet = Face(-3, -3, 0.2f, -Vector3.UnitZ, 15);
        var otherFoot = Face(3, -3, 0.3f, -Vector3.UnitZ, 6);
        var neck = Face(0, 2, 34.5f, Vector3.UnitZ, 5);

        // the faces are at the same height above the bottom; only the part's height differs
        Assert.Equal(new[] { SocketKind.Base, SocketKind.Custom, SocketKind.Neck }, LabelKinds(PartType.Body, "FixedBodyFullFINAL", 35, feet, otherFoot, neck));
        Assert.Equal(new[] { SocketKind.Waist, SocketKind.Custom }, LabelKinds(PartType.Body, "torso", 14, feet, otherFoot));
    }

    [Fact]
    public void Full_body_has_no_waist_and_its_feet_may_sit_a_little_above_the_bottom()
    {
        // smash-captain body: feet at 0 and a second face looking down at 4.9 mm
        var smash = LabelKinds(PartType.Body, "body", 38.6f, Face(0, 0, 0, -Vector3.UnitZ, 10), Face(2, 2, 4.9f, -Vector3.UnitZ, 8));
        // binalt termi body: the feet face is 1.3 mm above the lowest point
        var binalt = LabelKinds(PartType.Body, "binalt termi body", 49, Face(0, 0, 1.3f, -Vector3.UnitZ, 10));
        var raised = LabelKinds(PartType.FullModel, "complete", 35, Face(0, 0, 12, -Vector3.UnitZ, 10));

        Assert.Equal(new[] { SocketKind.Base, SocketKind.Custom }, smash);
        Assert.Equal(new[] { SocketKind.Base }, binalt);
        Assert.Equal(new[] { SocketKind.Custom }, raised);
    }

    [Theory]
    [InlineData("agapito torso2", SocketKind.Waist)]
    [InlineData("Soukhounou Torso cape", SocketKind.Waist)]
    [InlineData("chest plate", SocketKind.Waist)]
    [InlineData("CARAPACE LEFT SIDE (OPTIONAL)", SocketKind.Waist)]
    [InlineData("torso and legs", SocketKind.Base)]
    [InlineData("termi body", SocketKind.Base)]
    public void Tall_part_named_a_torso_without_legs_keeps_its_waist(string name, SocketKind expected)
    {
        var kinds = LabelKinds(PartType.Body, name, 32, Face(0, 0, 0.3f, -Vector3.UnitZ, 10));

        Assert.Equal(new[] { expected }, kinds);
    }

    [Fact]
    public void Tall_torso_without_flat_ends_still_gets_an_estimated_waist()
    {
        var torso = Ellipsoid(new Vector3(0, 0, 16), new Vector3(8, 6, 16));

        var sockets = SocketFinder.Propose(torso, PartType.Body, "Branne cata torso banner");

        Assert.Equal(new[] { SocketKind.Neck, SocketKind.Waist }, sockets.Select(s => s.Socket.Kind));
    }

    [Fact]
    public void Torso_without_flat_ends_gets_an_estimated_neck_on_top_and_waist_below()
    {
        var torso = Ellipsoid(new Vector3(1, 2, 10), new Vector3(5, 4, 7));

        var sockets = SocketFinder.Propose(torso, PartType.Body, "primaris torso");

        var neck = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Neck);
        var waist = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Waist);
        Assert.True(Vector3.Distance(new Vector3(1, 2, 17), neck.Socket.Position) < 0.1f, neck.Socket.Position.ToString());
        Assert.True(Vector3.Distance(new Vector3(1, 2, 3), waist.Socket.Position) < 0.1f, waist.Socket.Position.ToString());
        Assert.True(neck.Socket.Normal.Z > 0.99f && waist.Socket.Normal.Z < -0.99f);
        // estimated sockets are told apart by a zero area and their label
        Assert.All(new[] { neck, waist }, s =>
        {
            Assert.Equal(0f, s.AreaMm2);
            Assert.Equal("estimated", s.Socket.Label);
            Assert.True(s.RadiusMm > 0);
        });
    }

    [Fact]
    public void Tall_body_without_flat_faces_gets_no_estimated_waist()
    {
        var body = Ellipsoid(new Vector3(0, 0, 17.5f), new Vector3(6, 5, 17.5f));

        var sockets = SocketFinder.Propose(body, PartType.Body, "body full");

        Assert.Equal(new[] { SocketKind.Neck }, sockets.Select(s => s.Socket.Kind));
    }

    [Fact]
    public void Arm_without_a_flat_wrist_gets_an_estimated_hand_at_the_bottom()
    {
        var arm = Ellipsoid(new Vector3(-2, 1, 8), new Vector3(3, 3, 7));

        var sockets = SocketFinder.Propose(arm, PartType.Arm, "Arm_nohandA_L");

        var hand = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Hand);
        Assert.True(Vector3.Distance(new Vector3(-2, 1, 1), hand.Socket.Position) < 0.1f, hand.Socket.Position.ToString());
        Assert.True(hand.Socket.Normal.Z < -0.99f);
        Assert.Equal(0f, hand.AreaMm2);
    }

    [Fact]
    public void Arm_with_a_flat_wrist_gets_no_estimated_hand()
    {
        var arm = Cylinder(new Vector3(0, 0, 0), Vector3.UnitX, radius: 3, length: 12);

        var sockets = SocketFinder.Propose(arm, PartType.Arm, "Arm_readyA_R");

        var hand = Assert.Single(sockets, s => s.Socket.Kind == SocketKind.Hand);
        Assert.True(hand.AreaMm2 > 0);
    }

    [Fact]
    public void Separate_hand_without_flat_faces_gets_no_estimated_hand()
    {
        var hand = Ellipsoid(new Vector3(0, 0, 3), new Vector3(2.5f, 2, 2.5f));

        Assert.Empty(SocketFinder.Propose(hand, PartType.Arm, "Hand grip"));
    }

    [Fact]
    public void Proposed_neck_sockets_mate_a_head_onto_a_torso()
    {
        var torso = Cylinder(Vector3.Zero, Vector3.UnitZ, 5, 14);
        var head = Cylinder(new Vector3(50, 20, 0), Vector3.UnitZ, 3, 7);
        var bodyNeck = SocketFinder.Propose(torso, PartType.Body, "torso").Single(s => s.Socket.Kind == SocketKind.Neck).Socket;
        var headNeck = SocketFinder.Propose(head, PartType.Head, "head").First(s => s.Socket.Kind == SocketKind.Neck).Socket;

        var placed = Mating.Transform(headNeck, Mating.ChildTransform(bodyNeck, headNeck));

        Assert.True(Vector3.Distance(new Vector3(0, 0, 14), placed.Position) < 0.05f, placed.Position.ToString());
    }

    [Fact]
    public void An_arm_holding_a_shield_is_labelled_as_an_arm()
    {
        // "armL 1 shield" is typed Shield; its face looking at the body is its shoulder
        var mesh = Shapes.Box(new Vector3(0, -3, 0), new Vector3(8, 3, 14));

        var asShield = SocketFinder.Propose(mesh, PartType.Shield, "armL 1 shield").Select(p => p.Socket.Kind).ToList();
        var asArm = SocketFinder.Propose(mesh, PartType.Arm, "armL 1 shield").Select(p => p.Socket.Kind).ToList();

        Assert.Equal(asArm, asShield);
        Assert.Contains(SocketKind.ShoulderLeft, asShield);
        Assert.DoesNotContain(SocketKind.ShoulderLeft, SocketFinder.Propose(mesh, PartType.Shield, "storm shield").Select(p => p.Socket.Kind));
    }

    [Fact]
    public void Legs_with_small_hip_plates_below_a_hip_ball_get_their_waist_on_its_top()
    {
        // Primaris Builder legs: small flat plate tops (under 15 mm²) beside a hip ball rising 3 mm above them
        var plates = Combine(Cylinder(new Vector3(-4, 0, 0), Vector3.UnitZ, 2, 20), Cylinder(new Vector3(4, 0, 0), Vector3.UnitZ, 2, 20));
        var legs = Combine(plates, Ellipsoid(new Vector3(0, 0, 20), new Vector3(5, 4, 3)));

        var waists = SocketFinder.Propose(legs, PartType.Legs, "Legs_6_RESIZED").Select(p => p.Socket).Where(s => s.Kind == SocketKind.Waist).ToList();

        var waist = Assert.Single(waists);
        Assert.Equal("estimated", waist.Label);
        Assert.InRange(waist.Position.Z, 22.5f, 23.01f);
        Assert.InRange(MathF.Abs(waist.Position.X), 0f, 0.5f);
        Assert.True(waist.Normal.Z > 0.99f);
    }

    [Fact]
    public void Legs_keep_a_real_waist_cut_below_their_top_and_get_none_without_one()
    {
        // a 50 mm² waist cut with a peg rising 3 mm above it (Banana, Chonky): the cut stays the waist
        var cut = Combine(Cylinder(new Vector3(0, 0, 0), Vector3.UnitZ, 4, 20), Cylinder(new Vector3(0, 2.5f, 20), Vector3.UnitZ, 1, 3));
        var waist = Assert.Single(SocketFinder.Propose(cut, PartType.Legs, "legs1").Select(p => p.Socket).Where(s => s.Kind == SocketKind.Waist));
        Assert.Null(waist.Label);
        Assert.InRange(waist.Position.Z, 19.9f, 20.1f);

        // legs with no flat top at all keep no waist: a torso added to them is set aside, not guessed onto the top
        var round = Ellipsoid(new Vector3(0, 0, 10), new Vector3(6, 4, 10));
        Assert.DoesNotContain(SocketKind.Waist, SocketFinder.Propose(round, PartType.Legs, "legs").Select(p => p.Socket.Kind));
    }

    private static MeshData Combine(params MeshData[] meshes)
    {
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        foreach (var mesh in meshes)
        {
            var first = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            indices.AddRange(mesh.Indices.Select(i => i + first));
        }
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }
}
