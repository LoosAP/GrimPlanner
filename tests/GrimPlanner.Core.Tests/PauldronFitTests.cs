using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class PauldronFitTests
{
    private static MeshData Combine(params MeshData[] meshes)
    {
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        foreach (var mesh in meshes)
        {
            var start = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            indices.AddRange(mesh.Indices.Select(i => i + start));
        }
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }

    /// <summary>A 10 × 12 × 12 shell with 0.5 mm walls and no wall on the −X side: a pad open towards −X.</summary>
    private static MeshData PadOpenTowardsMinusX() => Combine(
        Shapes.Box(new Vector3(9.5f, 0, 0), new Vector3(10, 12, 12)),   // the face
        Shapes.Box(new Vector3(0, 0, 11.5f), new Vector3(10, 12, 12)),  // top
        Shapes.Box(new Vector3(0, 0, 0), new Vector3(10, 12, 0.5f)),    // bottom
        Shapes.Box(new Vector3(0, 0, 0), new Vector3(10, 0.5f, 12)),    // front
        Shapes.Box(new Vector3(0, 11.5f, 0), new Vector3(10, 12, 12))); // back

    private static MeshData Rotated(MeshData mesh, Matrix4x4 by) => new(mesh.Vertices.Select(v => Vector3.Transform(v, by)).ToArray(), mesh.Indices);

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) =>
        Assert.True(Vector3.Distance(expected, actual) < tolerance, $"expected {expected}, got {actual}");

    [Fact]
    public void The_open_side_is_where_rays_run_deep_into_the_shell()
    {
        var pad = PadOpenTowardsMinusX();

        Assert.Equal(-Vector3.UnitX, PauldronFit.OpenSide(pad));
        var turned = PauldronFit.OpenSide(Rotated(pad, Matrix4x4.CreateRotationZ(-MathF.PI / 2)));
        Assert.NotNull(turned);
        Near(Vector3.UnitY, turned!.Value);
    }

    [Fact]
    public void A_closed_lump_has_no_open_side()
    {
        Assert.Null(PauldronFit.OpenSide(Shapes.Box(Vector3.Zero, new Vector3(10, 12, 12))));
        Assert.Null(PauldronFit.OpenSide(new MeshData(Array.Empty<Vector3>(), Array.Empty<int>())));
    }

    [Fact]
    public void A_quarter_turn_points_the_open_side_at_the_body()
    {
        Near(-Vector3.UnitX, Vector3.TransformNormal(Vector3.UnitY, PauldronFit.Turn(Vector3.UnitY, -Vector3.UnitX)));
        Near(Vector3.UnitX, Vector3.TransformNormal(-Vector3.UnitX, PauldronFit.Turn(-Vector3.UnitX, Vector3.UnitX)));
        Near(Vector3.UnitX, Vector3.TransformNormal(Vector3.UnitX, PauldronFit.Turn(Vector3.UnitX, Vector3.UnitX)));
    }

    [Fact]
    public void The_pad_starts_above_and_outside_the_shoulder()
    {
        // a left arm (+X side of the figure): the body lies towards −X
        var pad = new PartBounds("pad", Vector3.Zero, new Vector3(10, 12, 12));
        var arm = new PartBounds("arm", new Vector3(20, -5, 0), new Vector3(30, 5, 30));

        var pose = PauldronFit.StartPose(Matrix4x4.Identity, pad, -Vector3.UnitX, arm, -Vector3.UnitX);
        var box = BasePlacement.WorldBounds(pad, pose);

        Assert.Equal(30 + PauldronFit.OutsideArmMm, box.Min.X, 3);
        Assert.Equal(0, (box.Min.Y + box.Max.Y) / 2, 3);
        Assert.Equal(30 + PauldronFit.AboveArmMm, box.Max.Z, 3);
    }

    [Fact]
    public void A_pad_exported_facing_another_way_is_turned_before_it_starts()
    {
        // the Moritat pad: open towards +Y in its file; on a right arm (−X side) it must open towards +X
        var pad = new PartBounds("pad", Vector3.Zero, new Vector3(12, 10, 12));
        var arm = new PartBounds("arm", new Vector3(-30, -5, 0), new Vector3(-20, 5, 30));

        var pose = PauldronFit.StartPose(Matrix4x4.Identity, pad, Vector3.UnitY, arm, Vector3.UnitX);
        var box = BasePlacement.WorldBounds(pad, pose);

        Near(Vector3.UnitX, Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, pose)));
        Assert.Equal(-30 - PauldronFit.OutsideArmMm, box.Max.X, 3);
        Assert.Equal(30 + PauldronFit.AboveArmMm, box.Max.Z, 3);
    }

    [Fact]
    public void The_shoulder_box_is_the_arm_near_the_joint_only()
    {
        // a reaching arm: a 40 mm column whose shoulder end is at the top
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        for (var z = 0; z <= 40; z++)
        {
            indices.AddRange(new[] { vertices.Count, vertices.Count + 1, vertices.Count + 2 });
            vertices.AddRange(new[] { new Vector3(0, 0, z), new Vector3(2, 0, z), new Vector3(0, 2, z) });
        }
        var arm = new MeshData(vertices.ToArray(), indices.ToArray());
        var world = Matrix4x4.CreateTranslation(10, 0, 0);

        var shoulder = PauldronFit.ShoulderBox(arm, world, new Vector3(10, 0, 40));

        Assert.NotNull(shoulder);
        Near(new Vector3(10, 0, 32), shoulder!.Min);
        Near(new Vector3(12, 2, 40), shoulder.Max);
        Assert.Null(PauldronFit.ShoulderBox(arm, world, new Vector3(100, 100, 100)));
    }

    [Fact]
    public void A_pad_may_slide_only_a_millimetre_past_the_shoulder_joint()
    {
        var joint = new Vector3(5, 0, 36);
        // left arm: the pad comes in towards −X, its inner edge at x = 16
        var left = new PartBounds("pad", new Vector3(16, -5, 30), new Vector3(23, 5, 40));
        Assert.Equal(16 - 5 + PauldronFit.PastJointMm, PauldronFit.SlideLimit(left, joint, -Vector3.UnitX), 3);
        // right arm: towards +X, inner edge at x = −6 with the joint at −5
        var right = new PartBounds("pad", new Vector3(-13, -5, 30), new Vector3(-6, 5, 40));
        Assert.Equal(1 + PauldronFit.PastJointMm, PauldronFit.SlideLimit(right, new Vector3(-5, 0, 36), Vector3.UnitX), 3);
        // already past it: no slide at all
        var deep = new PartBounds("pad", new Vector3(2, -5, 30), new Vector3(9, 5, 40));
        Assert.Equal(0, PauldronFit.SlideLimit(deep, joint, -Vector3.UnitX));
    }

    [Theory]
    [InlineData("Primaris Pad L", SocketKind.ShoulderLeft)]
    [InlineData("left pauldron", SocketKind.ShoulderLeft)]
    [InlineData("Moritat_Pad_R", SocketKind.ShoulderRight)]
    [InlineData("Shoulder pad", null)]
    [InlineData("Lieutenant pad", null)]
    public void The_name_may_ask_for_a_side(string name, SocketKind? side)
    {
        Assert.Equal(side, SocketFinder.SideFromName(name));
    }

    [Fact]
    public void Moving_a_pad_under_its_arm_keeps_it_where_it_is()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "body");
        var arm = build.Add("arm", "arm.stl", "arm", body, Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateTranslation(12, 0, 30));
        var pad = build.Add("pad", "pad.stl", "pad", body, Matrix4x4.CreateTranslation(18, 1, 33));
        var before = build.WorldTransform(pad);

        build.MoveUnder(pad, arm);

        Assert.Equal(arm.Id, pad.ParentId);
        Assert.Null(pad.Attachment);
        Near(before.Translation, build.WorldTransform(pad).Translation);
        Near(Vector3.TransformNormal(Vector3.UnitX, before), Vector3.TransformNormal(Vector3.UnitX, build.WorldTransform(pad)));
        Assert.Throws<InvalidOperationException>(() => build.MoveUnder(body, pad));
        Assert.Throws<InvalidOperationException>(() => build.MoveUnder(pad, pad));
    }
}
