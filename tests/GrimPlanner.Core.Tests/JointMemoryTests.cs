using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class JointMemoryTests
{
    private static readonly MeshData Torso = Shapes.Box(new Vector3(-10, -6, 0), new Vector3(10, 6, 20));
    private static readonly MeshData Head = Shapes.Box(new Vector3(-4, -4, 0), new Vector3(4, 4, 8));

    private static Matrix4x4 Pose(Vector3 axis, float degrees, Vector3 at) =>
        Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(at);

    private static Matrix4x4 Relative(Matrix4x4 childWorld, Matrix4x4 parentWorld)
    {
        Matrix4x4.Invert(parentWorld, out var inverse);
        return childWorld * inverse;
    }

    private static float Difference(Matrix4x4 a, Matrix4x4 b)
    {
        var d = a - b;
        var values = new[] { d.M11, d.M12, d.M13, d.M14, d.M21, d.M22, d.M23, d.M24, d.M31, d.M32, d.M33, d.M34, d.M41, d.M42, d.M43, d.M44 };
        return values.Max(MathF.Abs);
    }

    private sealed class Kit
    {
        public readonly Build Build = new();
        public readonly Dictionary<BuildNode, IReadOnlyList<Socket>> Sockets = new();
        /// <summary>Parts put beside the build because nothing fitted (the builder's set-aside list).</summary>
        public readonly HashSet<BuildNode> SetAside = new();

        public BuildNode Add(string key, params Socket[] sockets)
        {
            var node = Build.Add(key, key + ".stl", key, Build.Root);
            Sockets[node] = sockets;
            return node;
        }

        public JointChoice? Choose(BuildNode node) => JointMemory.Choose(Build, node, n => Sockets.GetValueOrDefault(n));

        public List<JointChoice> FreeChildren(BuildNode node) => JointMemory.FreeChildren(Build, node, n => Sockets.GetValueOrDefault(n), SetAside.Contains);
    }

    public static TheoryData<Vector3, float, Vector3, Vector3, float, Vector3> Poses => new()
    {
        // head tilted and turned on a torso standing upright
        { new Vector3(1, 0.3f, 0.2f), 37f, new Vector3(2, -1, 21), Vector3.UnitZ, 0f, Vector3.Zero },
        // both turned, far from the origin, the head upside down
        { new Vector3(-0.2f, 1, 0.5f), 171f, new Vector3(140, 85, -60), new Vector3(0.4f, -0.7f, 0.1f), 63f, new Vector3(120, 90, -80) },
        // the head lying across the torso's side (a weapon on a vehicle's flank)
        { Vector3.UnitY, 90f, new Vector3(12, 0, 10), Vector3.UnitX, -120f, new Vector3(5, 5, 5) },
    };

    [Theory]
    [MemberData(nameof(Poses))]
    public void Mating_the_learned_sockets_gives_back_the_taught_placement(Vector3 headAxis, float headDegrees, Vector3 headAt, Vector3 torsoAxis, float torsoDegrees, Vector3 torsoAt)
    {
        var torsoWorld = Pose(torsoAxis, torsoDegrees, torsoAt);
        var headWorld = Pose(headAxis, headDegrees, headAt) * torsoWorld;

        var joint = JointMemory.Learn("head", Head, headWorld, "torso", Torso, torsoWorld);

        var mated = Mating.ChildTransform(joint.Parent, joint.Child);
        Assert.True(Difference(mated, Relative(headWorld, torsoWorld)) < 1e-4f, $"mated {mated} taught {Relative(headWorld, torsoWorld)}");
        Assert.Equal(SocketKind.Custom, joint.Parent.Kind);
        Assert.Equal(JointMemory.IdOf(joint.Parent), JointMemory.IdOf(joint.Child));
        Assert.NotEqual(joint.Parent.Label, joint.Child.Label);
    }

    [Fact]
    public void The_sockets_sit_where_the_parts_meet_facing_each_other()
    {
        // head standing on the torso's top face
        var headWorld = Matrix4x4.CreateTranslation(0, 0, 20);

        var joint = JointMemory.Learn("head", Head, headWorld, "torso", Torso, Matrix4x4.Identity);

        Assert.InRange(joint.Child.Position.Z, -0.01f, 0.3f); // at the head's bottom
        Assert.InRange(joint.Parent.Position.Z, 19.99f, 20.3f); // at the torso's top
        Assert.True(joint.Child.Normal.Z < -0.9f, $"child normal {joint.Child.Normal}");
        Assert.True(joint.Parent.Normal.Z > 0.9f, $"parent normal {joint.Parent.Normal}");
    }

    [Fact]
    public void Contact_is_the_middle_of_the_closest_pairs_and_reports_the_gap()
    {
        var below = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 0, -10) };
        var above = new[] { new Vector3(0, 0, 1), new Vector3(2, 0, 1), new Vector3(1, 0, 9) };

        var contact = JointMemory.Contact(above, below);

        Assert.NotNull(contact);
        Assert.Equal(1f, contact!.Value.Gap, 3);
        Assert.Equal(new Vector3(1, 0, 0.5f), contact.Value.Point);
        Assert.Null(JointMemory.Contact(Array.Empty<Vector3>(), below));
        Assert.Null(JointMemory.Contact(above, below, maxGap: 0.5f));

        // parts apart: still the closest place, found without the near search
        var apart = JointMemory.Contact(above.Select(p => p + new Vector3(0, 0, 9)).ToArray(), below);
        Assert.Equal(10f, apart!.Value.Gap, 3);
        Assert.Equal(new Vector3(1, 0, 5), apart.Value.Point);
    }

    [Fact]
    public void Broken_placements_give_no_contact_and_no_joint()
    {
        var below = new[] { Vector3.Zero, Vector3.UnitX };
        var broken = new[] { new Vector3(float.NaN, 0, 0), new Vector3(0, float.PositiveInfinity, 0) };

        Assert.Null(JointMemory.Contact(broken, below));
        var nan = Matrix4x4.CreateTranslation(float.NaN, 0, 0);
        Assert.Throws<InvalidOperationException>(() => JointMemory.Learn("head", Head, nan, "torso", Torso, Matrix4x4.Identity));
        Assert.Throws<InvalidOperationException>(() => JointMemory.Learn("head", Head, Matrix4x4.Identity, "torso", Torso, Matrix4x4.CreateScale(0)));
    }

    [Fact]
    public void Touching_picks_the_part_the_placed_one_rests_on()
    {
        var headWorld = Matrix4x4.CreateTranslation(0, 0, 20.5f);
        var others = new List<(MeshData, Matrix4x4)>
        {
            (Torso, Matrix4x4.CreateTranslation(60, 0, 0)), // far away
            (Torso, Matrix4x4.Identity),
        };

        Assert.Equal(1, JointMemory.Touching(Head, headWorld, others));
        Assert.Equal(-1, JointMemory.Touching(Head, Matrix4x4.CreateTranslation(0, 0, 40), others));
    }

    [Fact]
    public void Touching_prefers_the_parent_when_it_rests_on_it_too()
    {
        // the head sits on the torso's top (0.5 mm gap) and against a shoulder pad's side (0.1 mm gap)
        var headWorld = Matrix4x4.CreateTranslation(0, 0, 20.5f);
        var pad = Shapes.Box(new Vector3(4.1f, -4, 15), new Vector3(10, 4, 30));
        var others = new List<(MeshData, Matrix4x4)> { (pad, Matrix4x4.Identity), (Torso, Matrix4x4.Identity) };

        Assert.Equal(0, JointMemory.Touching(Head, headWorld, others));
        Assert.Equal(1, JointMemory.Touching(Head, headWorld, others, preferred: 1));
        // a parent that does not touch it does not win
        var farTorso = new List<(MeshData, Matrix4x4)> { (pad, Matrix4x4.Identity), (Torso, Matrix4x4.CreateTranslation(60, 0, 0)) };
        Assert.Equal(0, JointMemory.Touching(Head, headWorld, farTorso, preferred: 1));
    }

    [Fact]
    public void A_new_build_puts_the_taught_part_back_exactly()
    {
        var torsoWorld = Pose(new Vector3(0, 0, 1), 30, new Vector3(3, 4, 5));
        var headWorld = Pose(new Vector3(1, 1, 0), 25, new Vector3(1, 2, 22)) * torsoWorld;
        var joint = JointMemory.Learn("head-key", Head, headWorld, "torso-key", Torso, torsoWorld);

        var kit = new Kit();
        var legs = kit.Add("legs-key");
        var torso = kit.Add("torso-key", new Socket(SocketKind.Neck, new Vector3(0, 0, 20), Vector3.UnitZ, Vector3.UnitY), joint.Parent);
        kit.Build.SetWorldTransform(torso, Matrix4x4.CreateTranslation(0, 0, 30));
        var head = kit.Add("head-key", joint.Child);

        var choice = kit.Choose(head);
        Assert.NotNull(choice);
        Assert.Equal(torso, choice!.Parent);
        Assert.Equal(head, choice.Child);
        JointMemory.Apply(kit.Build, choice);

        Assert.Equal(torso.Id, head.ParentId);
        Assert.Equal(joint.Parent.Label, head.Attachment!.ParentLabel);
        Assert.Equal(joint.Child.Label, head.Attachment.ChildLabel);
        var built = Relative(kit.Build.WorldTransform(head), kit.Build.WorldTransform(torso));
        Assert.True(Difference(built, Relative(headWorld, torsoWorld)) < 1e-4f);
        Assert.Equal(legs, kit.Build.Root);
    }

    [Fact]
    public void A_taken_joint_is_not_used_twice_and_parts_without_joints_get_nothing()
    {
        var joint = JointMemory.Learn("head-key", Head, Matrix4x4.CreateTranslation(0, 0, 20), "torso-key", Torso, Matrix4x4.Identity);
        var kit = new Kit();
        kit.Add("torso-key", joint.Parent);
        var first = kit.Add("head-key", joint.Child);
        JointMemory.Apply(kit.Build, kit.Choose(first)!);
        var second = kit.Add("head-key", joint.Child);
        var plain = kit.Add("arm-key", new Socket(SocketKind.ShoulderLeft, Vector3.Zero, Vector3.UnitX, Vector3.UnitZ));

        Assert.Null(kit.Choose(second));
        Assert.Null(kit.Choose(plain));
    }

    [Fact]
    public void A_part_taught_under_the_root_becomes_the_root_and_the_build_stays_put()
    {
        // taught: legs hang from the torso; the new build was started from the legs
        var torsoWorld = Matrix4x4.CreateTranslation(0, 0, 30);
        var legsWorld = Pose(Vector3.UnitZ, 10, new Vector3(1, 0, 2));
        var joint = JointMemory.Learn("legs-key", Torso, legsWorld, "torso-key", Torso, torsoWorld);

        var kit = new Kit();
        var legs = kit.Add("legs-key", joint.Child);
        var rootWorld = Pose(Vector3.UnitX, 15, new Vector3(50, 0, 0));
        kit.Build.SetWorldTransform(legs, rootWorld);
        var arm = kit.Add("arm-key");
        var torso = kit.Add("torso-key", joint.Parent);

        var choice = kit.Choose(torso);
        Assert.NotNull(choice);
        Assert.Equal(torso, choice!.Parent);
        Assert.Equal(legs, choice.Child);
        JointMemory.Apply(kit.Build, choice);

        Assert.Equal(torso, kit.Build.Root);
        Assert.Equal(torso.Id, legs.ParentId);
        Assert.Equal(legs.Id, arm.ParentId); // what hung from the legs still does
        Assert.True(Difference(kit.Build.WorldTransform(legs), rootWorld) < 1e-4f);
        Assert.True(Difference(Relative(kit.Build.WorldTransform(legs), kit.Build.WorldTransform(torso)), Relative(legsWorld, torsoWorld)) < 1e-4f);
    }

    [Fact]
    public void A_part_put_aside_before_its_parent_came_hangs_on_it_when_it_comes()
    {
        var joint = JointMemory.Learn("head-key", Head, Matrix4x4.CreateTranslation(0, 0, 20), "torso-key", Torso, Matrix4x4.Identity);
        var kit = new Kit();
        kit.Add("legs-key");
        var head = kit.Add("head-key", joint.Child);
        kit.Build.SetWorldTransform(head, Matrix4x4.CreateTranslation(80, 0, 0)); // beside the build
        var torso = kit.Add("torso-key", joint.Parent);

        Assert.Null(kit.Choose(torso)); // the torso itself has no learned place
        Assert.Empty(kit.FreeChildren(torso)); // a part placed by hand is left alone
        kit.SetAside.Add(head);
        var children = kit.FreeChildren(torso);

        var choice = Assert.Single(children);
        Assert.Equal(head, choice.Child);
        JointMemory.Apply(kit.Build, choice);
        Assert.Equal(torso.Id, head.ParentId);
        Assert.True(Difference(Relative(kit.Build.WorldTransform(head), kit.Build.WorldTransform(torso)), Matrix4x4.CreateTranslation(0, 0, 20)) < 1e-4f);
        Assert.Empty(kit.FreeChildren(torso)); // its half is taken now
    }

    [Fact]
    public void A_segment_taught_onto_a_copy_of_itself_stacks()
    {
        var segment = Shapes.Box(new Vector3(-3, -3, 0), new Vector3(3, 3, 6));
        var on = Pose(Vector3.UnitX, 20, new Vector3(0, 1, 6));
        var joint = JointMemory.Learn("spine", segment, on, "spine", segment, Matrix4x4.Identity);
        var both = new[] { joint.Parent, joint.Child };

        var kit = new Kit();
        var first = kit.Add("spine", both);
        var second = kit.Add("spine", both);
        var choice = kit.Choose(second);

        Assert.NotNull(choice);
        Assert.Equal(first, choice!.Parent);
        Assert.Equal(second, choice.Child);
        JointMemory.Apply(kit.Build, choice);
        Assert.True(Difference(Relative(kit.Build.WorldTransform(second), kit.Build.WorldTransform(first)), on) < 1e-4f);
    }

    [Fact]
    public void Swapping_a_part_on_a_learned_joint_uses_its_own_joint_or_none()
    {
        var torsoWorld = Pose(Vector3.UnitZ, 20, new Vector3(0, 0, 30));
        var oneWorld = Matrix4x4.CreateTranslation(0, 0, 20) * torsoWorld;
        var twoWorld = Pose(Vector3.UnitX, 30, new Vector3(2, 0, 21)) * torsoWorld;
        var one = JointMemory.Learn("head1", Head, oneWorld, "torso", Torso, torsoWorld);
        var two = JointMemory.Learn("head2", Head, twoWorld, "torso", Torso, torsoWorld);
        // a Custom socket the user placed on head3 must not be mated with the torso's learned joint
        var userSocket = new Socket(SocketKind.Custom, new Vector3(1, 1, 1), Vector3.UnitX, Vector3.UnitZ);

        var kit = new Kit();
        var torso = kit.Add("torso", one.Parent, two.Parent);
        kit.Build.SetWorldTransform(torso, torsoWorld);
        var head = kit.Add("head1", one.Child);
        JointMemory.Apply(kit.Build, kit.Choose(head)!);

        Assert.True(JointMemory.Swap(kit.Build, head, "head2", "head2.stl", "head2", kit.Sockets[torso], new[] { userSocket, two.Child }));
        Assert.Equal("head2", head.PartKey);
        Assert.Equal(two.Parent.Label, head.Attachment!.ParentLabel);
        Assert.True(Difference(kit.Build.WorldTransform(head), twoWorld) < 1e-4f);

        var before = kit.Build.WorldTransform(head);
        Assert.False(JointMemory.Swap(kit.Build, head, "head3", "head3.stl", "head3", kit.Sockets[torso], new[] { userSocket }));
        Assert.Equal("head3", head.PartKey);
        Assert.Null(head.Attachment);
        Assert.Equal(torso.Id, head.ParentId);
        Assert.True(Difference(kit.Build.WorldTransform(head), before) < 1e-4f);
    }

    [Fact]
    public void Teaching_the_same_pair_again_gives_the_same_labels()
    {
        var a = JointMemory.Learn("head", Head, Matrix4x4.CreateTranslation(0, 0, 20), "torso", Torso, Matrix4x4.Identity);
        var b = JointMemory.Learn("head", Head, Matrix4x4.CreateTranslation(1, 0, 20), "torso", Torso, Matrix4x4.Identity);
        var swapped = JointMemory.Learn("torso", Torso, Matrix4x4.Identity, "head", Head, Matrix4x4.CreateTranslation(0, 0, 20));

        Assert.Equal(a.Parent.Label, b.Parent.Label);
        Assert.Equal(a.Child.Label, b.Child.Label);
        Assert.NotEqual(JointMemory.IdOf(a.Child), JointMemory.IdOf(swapped.Child));
    }

    [Fact]
    public void Saving_a_joint_keeps_approved_sockets_approved_and_proposals_proposed()
    {
        var joint = JointMemory.Learn("head", Head, Matrix4x4.CreateTranslation(0, 0, 20), "torso", Torso, Matrix4x4.Identity);
        var approved = new List<Socket> { new(SocketKind.Neck, new Vector3(0, 0, 20), Vector3.UnitZ, Vector3.UnitY) };
        var proposals = new List<Socket> { new(SocketKind.Waist, Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY), new(SocketKind.Back, Vector3.UnitY, Vector3.UnitY, Vector3.UnitZ) };

        // never set up: only the joint is saved, so the part keeps getting proposals, now with the joint
        var onlyJoint = JointMemory.Remember(null, joint.Parent);
        Assert.False(JointMemory.IsSetUp(onlyJoint));
        var used = JointMemory.WithJoints(proposals, onlyJoint);
        Assert.Equal(proposals.Concat(new[] { joint.Parent }), used);

        // set up by the user: the joint is added to what they saved
        var both = JointMemory.Remember(approved, joint.Parent);
        Assert.True(JointMemory.IsSetUp(both));
        Assert.Equal(approved.Concat(new[] { joint.Parent }), both);

        // teaching again replaces the joint instead of adding a second one
        var moved = joint.Parent with { Position = new Vector3(1, 2, 3) };
        Assert.Equal(approved.Concat(new[] { moved }), JointMemory.Remember(both, moved));

        // forgetting removes both halves and nothing else
        var ids = new HashSet<string> { JointMemory.IdOf(joint.Parent)! };
        Assert.Equal(approved, JointMemory.Forget(both.Append(joint.Child), ids));

        Assert.False(JointMemory.IsSetUp(null));
        Assert.True(JointMemory.IsSetUp(Array.Empty<Socket>())); // the user saved "no sockets"
    }

    [Fact]
    public void Learned_joints_round_trip_through_the_store()
    {
        using var folder = new TempFolder();
        using var store = new KitbashStore(Path.Combine(folder.Path, "kitbash.db"));
        var joint = JointMemory.Learn("head", Head, Pose(Vector3.UnitY, 33, new Vector3(1, 2, 20)), "torso", Torso, Matrix4x4.Identity);

        store.SaveSockets("torso", @"C:\lib\torso.stl", JointMemory.Remember(store.GetSockets("torso"), joint.Parent));
        store.SaveSockets("head", @"C:\lib\head.stl", JointMemory.Remember(store.GetSockets("head"), joint.Child));

        var parent = Assert.Single(store.GetSockets("torso")!);
        var child = Assert.Single(store.GetSockets("head")!);
        Assert.False(JointMemory.IsSetUp(store.GetSockets("torso")));
        Assert.True(Difference(Mating.ChildTransform(parent, child), Mating.ChildTransform(joint.Parent, joint.Child)) < 1e-5f);

        Assert.True(store.DeleteSockets("torso"));
        Assert.Null(store.GetSockets("torso"));
        Assert.False(store.DeleteSockets("torso"));
    }

    [Fact]
    public void Auto_snap_never_uses_a_learned_joint()
    {
        var joint = JointMemory.Learn("head", Head, Matrix4x4.CreateTranslation(0, 0, 20), "torso", Torso, Matrix4x4.Identity);
        var build = new Build();
        var torso = build.Add("torso", "torso.stl", "torso");
        var head = build.Add("head", "head.stl", "head", torso);
        var sockets = new Dictionary<BuildNode, IReadOnlyList<Socket>> { [torso] = new[] { joint.Parent }, [head] = new[] { joint.Child } };

        foreach (var type in Enum.GetValues<GrimPlanner.Core.Library.PartType>())
        {
            Assert.Null(AutoSnap.Choose(build, head, type, n => sockets.GetValueOrDefault(n)));
        }
    }
}
