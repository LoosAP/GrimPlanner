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

        Assert.Empty(SocketFinder.Propose(sphere, PartType.Body, "orb"));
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
    public void Proposed_neck_sockets_mate_a_head_onto_a_torso()
    {
        var torso = Cylinder(Vector3.Zero, Vector3.UnitZ, 5, 14);
        var head = Cylinder(new Vector3(50, 20, 0), Vector3.UnitZ, 3, 7);
        var bodyNeck = SocketFinder.Propose(torso, PartType.Body, "torso").Single(s => s.Socket.Kind == SocketKind.Neck).Socket;
        var headNeck = SocketFinder.Propose(head, PartType.Head, "head").First(s => s.Socket.Kind == SocketKind.Neck).Socket;

        var placed = Mating.Transform(headNeck, Mating.ChildTransform(bodyNeck, headNeck));

        Assert.True(Vector3.Distance(new Vector3(0, 0, 14), placed.Position) < 0.05f, placed.Position.ToString());
    }
}
