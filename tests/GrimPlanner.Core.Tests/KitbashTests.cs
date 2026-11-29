using System.Numerics;
using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Tests;

public sealed class MatingTests
{
    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) =>
        Assert.True(Vector3.Distance(expected, actual) < tolerance, $"expected {expected}, got {actual}");

    [Fact]
    public void Child_socket_lands_on_parent_socket_facing_it()
    {
        var neck = new Socket(SocketKind.Neck, new Vector3(0, 0, 30), Vector3.UnitZ, -Vector3.UnitY);
        var headNeck = new Socket(SocketKind.Neck, new Vector3(5, 7, -2), -Vector3.UnitZ, -Vector3.UnitY);

        var transform = Mating.ChildTransform(neck, headNeck);
        var placed = Mating.Transform(headNeck, transform);

        Near(neck.Position, placed.Position);
        Near(-neck.Normal, Vector3.Normalize(placed.Normal));
    }

    [Fact]
    public void Works_for_arbitrary_orientations_and_keeps_the_up_direction_by_default()
    {
        var shoulder = new Socket(SocketKind.ShoulderRight, new Vector3(-8, 1, 25), new Vector3(-1, 0.2f, 0.1f), Vector3.UnitZ);
        var armShoulder = new Socket(SocketKind.ShoulderRight, new Vector3(40, -3, 12), new Vector3(0.3f, 1, -0.2f), new Vector3(1, 0, 0.5f));

        var placed = Mating.Transform(armShoulder, Mating.ChildTransform(shoulder, armShoulder)).Normalized();
        var target = shoulder.Normalized();

        Near(target.Position, placed.Position);
        Near(-target.Normal, placed.Normal);
        Near(target.Up, placed.Up);
    }

    [Fact]
    public void Roll_turns_the_child_around_the_joint_axis()
    {
        var neck = new Socket(SocketKind.Neck, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY);
        var head = new Socket(SocketKind.Neck, Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);

        var turned = Mating.Transform(head, Mating.ChildTransform(neck, head, MathF.PI / 2)).Normalized();

        Near(-Vector3.UnitZ, turned.Normal);
        Assert.True(MathF.Abs(Vector3.Dot(turned.Up, Vector3.UnitY)) < 1e-3f, $"up not turned: {turned.Up}");
    }

    [Fact]
    public void Transform_keeps_lengths_and_handedness()
    {
        var a = new Socket(SocketKind.Hand, new Vector3(1, 2, 3), new Vector3(0, 1, 1), Vector3.UnitX);
        var b = new Socket(SocketKind.Hand, new Vector3(-4, 0, 9), new Vector3(1, 0, 0), Vector3.UnitZ);

        var m = Mating.ChildTransform(a, b);

        Assert.InRange(m.GetDeterminant(), 0.999f, 1.001f);
    }
}

public sealed class BuildTests
{
    private static readonly Socket BodyNeck = new(SocketKind.Neck, new Vector3(0, 0, 30), Vector3.UnitZ, -Vector3.UnitY);
    private static readonly Socket HeadNeck = new(SocketKind.Neck, new Vector3(100, 0, 0), -Vector3.UnitZ, -Vector3.UnitY);
    private static readonly Socket BodyHand = new(SocketKind.Hand, new Vector3(10, 0, 20), Vector3.UnitX, Vector3.UnitZ);

    [Fact]
    public void Attached_child_follows_its_parent()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var head = build.Add("head", "head.stl", "head", body);
        build.Attach(head, body, BodyNeck, HeadNeck);

        var before = Vector3.Transform(HeadNeck.Position, build.WorldTransform(head));
        body.LocalTransform = Matrix4x4.CreateTranslation(0, 0, 5);
        var after = Vector3.Transform(HeadNeck.Position, build.WorldTransform(head));

        Assert.Equal(new Vector3(0, 0, 30), before, new Vector3Comparer());
        Assert.Equal(new Vector3(0, 0, 35), after, new Vector3Comparer());
        Assert.Equal(SocketKind.Neck, head.Attachment!.ParentKind);
    }

    [Fact]
    public void Swap_snaps_the_new_part_to_the_same_socket_and_keeps_children_in_place()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var arm = build.Add("arm1", "arm1.stl", "arm 1", body);
        var armHand = new Socket(SocketKind.Hand, new Vector3(0, 0, 0), -Vector3.UnitX, Vector3.UnitZ);
        build.Attach(arm, body, BodyHand, armHand);
        var badge = build.Add("badge", "badge.stl", "badge", arm, Matrix4x4.CreateTranslation(1, 1, 1));
        var badgeWorld = build.WorldTransform(badge);

        var otherArmHand = new Socket(SocketKind.Hand, new Vector3(50, 50, 50), -Vector3.UnitX, Vector3.UnitZ);
        build.Swap(arm, "arm2", "arm2.stl", "arm 2", BodyHand, otherArmHand);

        Assert.Equal("arm2", arm.PartKey);
        Assert.Equal(BodyHand.Position, Vector3.Transform(otherArmHand.Position, build.WorldTransform(arm)), new Vector3Comparer());
        Assert.Equal(badgeWorld.Translation, build.WorldTransform(badge).Translation, new Vector3Comparer());
    }

    [Fact]
    public void Removing_a_part_keeps_its_children_where_they_were()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var arm = build.Add("arm", "arm.stl", "arm", body, Matrix4x4.CreateTranslation(10, 0, 0));
        var hand = build.Add("hand", "hand.stl", "hand", arm, Matrix4x4.CreateTranslation(0, 5, 0));

        build.Remove(arm);

        Assert.Equal(body.Id, hand.ParentId);
        Assert.Equal(new Vector3(10, 5, 0), build.WorldTransform(hand).Translation, new Vector3Comparer());
    }

    [Fact]
    public void Removing_the_root_promotes_another_part()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var legs = build.Add("legs", "legs.stl", "legs", body, Matrix4x4.CreateTranslation(0, 0, -10));
        var head = build.Add("head", "head.stl", "head", body, Matrix4x4.CreateTranslation(0, 0, 10));

        build.Remove(body);

        Assert.Same(legs, build.Root);
        Assert.Equal(new Vector3(0, 0, 10), build.WorldTransform(head).Translation, new Vector3Comparer());
    }

    [Fact]
    public void Attaching_a_part_to_its_own_child_is_refused()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var arm = build.Add("arm", "arm.stl", "arm", body);

        Assert.Throws<InvalidOperationException>(() => build.Attach(body, arm, BodyHand, BodyHand));
    }

    [Fact]
    public void Moving_by_hand_unsnaps_but_detach_keeps_the_place()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var head = build.Add("head", "head.stl", "head", body);
        build.Attach(head, body, BodyNeck, HeadNeck);
        var world = build.WorldTransform(head);

        build.Detach(head);
        Assert.Null(head.Attachment);
        Assert.Equal(world.Translation, build.WorldTransform(head).Translation, new Vector3Comparer());

        build.SetWorldTransform(head, Matrix4x4.CreateTranslation(1, 2, 3));
        Assert.Equal(new Vector3(1, 2, 3), build.WorldTransform(head).Translation, new Vector3Comparer());
    }
}

public sealed class SpaceConversionTests
{
    [Fact]
    public void Point_and_transform_conversions_agree_and_round_trip()
    {
        var fileTransform = Matrix4x4.CreateRotationZ(0.7f) * Matrix4x4.CreateRotationX(-0.3f) * Matrix4x4.CreateTranslation(3, -4, 12);
        var point = new Vector3(1, 2, 3);

        var viaFile = SpaceConversion.ToYUp(Vector3.Transform(point, fileTransform));
        var viaDisplay = Vector3.Transform(SpaceConversion.ToYUp(point), SpaceConversion.ToYUp(fileTransform));

        Assert.Equal(viaFile, viaDisplay, new Vector3Comparer());
        Assert.Equal(point, SpaceConversion.ToZUp(SpaceConversion.ToYUp(point)));
        var back = SpaceConversion.ToZUp(SpaceConversion.ToYUp(fileTransform));
        Assert.Equal(fileTransform.Translation, back.Translation, new Vector3Comparer());
        Assert.Equal(new Vector3(0, 5, 0), SpaceConversion.ToYUp(new Vector3(0, 0, 5)));
    }
}

public sealed class PartIdentityTests
{
    [Fact]
    public void Same_content_same_key_and_any_change_or_size_differs()
    {
        var big = new byte[3 << 20];
        new Random(1).NextBytes(big);
        var key = PartIdentity.Compute(new MemoryStream(big));
        var copy = PartIdentity.Compute(new MemoryStream(big.ToArray()));
        big[^1] ^= 0xFF;
        var changedTail = PartIdentity.Compute(new MemoryStream(big));

        Assert.Equal(key, copy);
        Assert.NotEqual(key, changedTail);
        Assert.NotEqual(key, PartIdentity.Compute(new MemoryStream(big[..^1])));
    }

    [Fact]
    public void Small_files_work()
    {
        Assert.False(string.IsNullOrEmpty(PartIdentity.Compute(new MemoryStream(new byte[] { 1, 2, 3 }))));
    }
}

internal sealed class Vector3Comparer : IEqualityComparer<Vector3>
{
    public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 1e-3f;
    public int GetHashCode(Vector3 v) => 0;
}
