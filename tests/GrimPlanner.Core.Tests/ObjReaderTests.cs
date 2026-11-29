using System.Numerics;
using System.Text;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class ObjReaderTests
{
    private const string TetrahedronVertices = "v 0 0 0\nv 10 0 0\nv 0 10 0\nv 0 0 10\n";

    private static MeshData Read(string text) => ObjReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Triangles_are_read_with_their_positions()
    {
        var mesh = Read(TetrahedronVertices + "f 1 3 2\nf 1 2 4\nf 1 4 3\nf 2 3 4\n");

        Assert.Equal(4, mesh.TriangleCount);
        Assert.Equal(4, mesh.Vertices.Length);
        Assert.Equal((Vector3.Zero, new Vector3(10)), mesh.Bounds());
    }

    [Theory]
    [InlineData("f 1/1 3/3 2/2\nf 1/1 2/2 4/4\nf 1/1 4/4 3/3\nf 2/2 3/3 4/4\n")]
    [InlineData("f 1//1 3//1 2//1\nf 1//2 2//2 4//2\nf 1//3 4//3 3//3\nf 2//4 3//4 4//4\n")]
    [InlineData("f 1/1/1 3/3/1 2/2/1\nf 1/1/2 2/2/2 4/4/2\nf 1/1/3 4/4/3 3/3/3\nf 2/2/4 3/3/4 4/4/4\n")]
    [InlineData("f -4 -2 -3\nf -4 -3 -1\nf -4 -1 -2\nf -3/-3 -2/-2 -1/-1\n")]
    public void Corner_forms_and_negative_indices_give_the_same_mesh(string faces)
    {
        var expected = Read(TetrahedronVertices + "f 1 3 2\nf 1 2 4\nf 1 4 3\nf 2 3 4\n");
        var uvAndNormals = "vt 0 0\nvt 1 0\nvt 0 1\nvt 1 1\nvn 0 0 1\nvn 0 1 0\nvn 1 0 0\nvn 1 1 1\n";

        var mesh = Read(TetrahedronVertices + uvAndNormals + faces);

        Assert.Equal(expected.Vertices, mesh.Vertices);
        Assert.Equal(expected.Indices, mesh.Indices);
    }

    [Fact]
    public void Negative_indices_count_back_from_the_latest_vertex_at_that_line()
    {
        // The second triangle's -3..-1 are vertices 4..6, not 1..3.
        var mesh = Read("v 0 0 0\nv 1 0 0\nv 0 1 0\nf -3 -2 -1\nv 5 0 0\nv 6 0 0\nv 5 1 0\nf -3 -2 -1\n");

        Assert.Equal(2, mesh.TriangleCount);
        Assert.Equal(6, mesh.Vertices.Length);
        Assert.Equal(new Vector3(5, 0, 0), mesh.Vertices[mesh.Indices[3]]);
    }

    [Fact]
    public void Quads_and_larger_polygons_are_fanned_into_triangles()
    {
        var cube = "v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nv 0 0 1\nv 1 0 1\nv 1 1 1\nv 0 1 1\n"
            + "f 1 4 3 2\nf 5 6 7 8\nf 1 2 6 5\nf 2 3 7 6\nf 3 4 8 7\nf 4 1 5 8\n";
        var hexagon = "v 0 0 0\nv 2 0 0\nv 3 1 0\nv 2 2 0\nv 0 2 0\nv -1 1 0\nf 1 2 3 4 5 6\n";

        var cubeMesh = Read(cube);
        var hexagonMesh = Read(hexagon);

        Assert.Equal(12, cubeMesh.TriangleCount);
        Assert.Equal(8, cubeMesh.Vertices.Length);
        Assert.Equal(4, hexagonMesh.TriangleCount);
        Assert.Equal(new[] { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5 }, hexagonMesh.Indices);
    }

    [Fact]
    public void Quad_normals_point_outwards()
    {
        var mesh = Read("v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nv 0 0 1\nv 1 0 1\nv 1 1 1\nv 0 1 1\n"
            + "f 1 4 3 2\nf 5 6 7 8\nf 1 2 6 5\nf 2 3 7 6\nf 3 4 8 7\nf 4 1 5 8\n");
        var normals = mesh.ComputeNormals();

        for (var i = 0; i < mesh.Vertices.Length; i++)
        {
            Assert.True(Vector3.Dot(normals[i], mesh.Vertices[i] - new Vector3(0.5f)) > 0, $"normal {i} points inwards");
        }
    }

    [Fact]
    public void Comments_groups_materials_weights_and_crlf_are_ignored()
    {
        var text = "﻿# exported by a test\r\nmtllib parts.mtl\r\no Body\r\ng arm\r\nusemtl Steel\r\ns 1\r\n"
            + "v 0 0 0 1.0\r\nv 10 0 0 1.0 # weight\r\nv 0 10 0 0.5 0.5 0.5\r\n\tv\t0 0 10\r\n"
            + "s off\r\nf 1 3 2\r\nf 1 2 4 # side\r\nf 1 4 3\r\nf 2 3 4\r\nl 1 2\r\n\r\n";

        var mesh = Read(text);

        Assert.Equal(4, mesh.TriangleCount);
        Assert.Equal((Vector3.Zero, new Vector3(10)), mesh.Bounds());
    }

    [Fact]
    public void Identical_positions_are_merged_and_degenerate_faces_dropped()
    {
        // Two separate vertices at (10, 0, 0), as exporters write at UV seams.
        var mesh = Read("v 0 0 0\nv 10 0 0\nv 0 10 0\nv 10 0 0\nv 10 10 0\nf 1 2 3\nf 4 5 3\nf 2 4 5\n");

        Assert.Equal(4, mesh.Vertices.Length);
        Assert.Equal(2, mesh.TriangleCount);
    }

    [Theory]
    [InlineData("f 1 2 5", "vertex 5")]
    [InlineData("f 1 2 0", "bad face corner '0'")]
    [InlineData("f 1 2 -5", "vertex -5")]
    [InlineData("f 1 x 2", "bad face corner 'x'")]
    [InlineData("f 1 2", "at least 3 corners")]
    public void Bad_faces_are_errors_with_the_line_number(string face, string message)
    {
        var error = Assert.Throws<FormatException>(() => Read(TetrahedronVertices + face + "\n"));

        Assert.Contains("line 5", error.Message);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Bad_vertex_is_an_error()
    {
        var error = Assert.Throws<FormatException>(() => Read("v 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n"));

        Assert.Contains("line 1", error.Message);
    }

    [Fact]
    public void File_without_faces_is_an_error_not_an_empty_mesh()
    {
        Assert.Throws<FormatException>(() => Read(TetrahedronVertices + "l 1 2 3\n"));
        Assert.Throws<FormatException>(() => Read(""));
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        var text = new StringBuilder();
        for (var i = 0; i < 70_000; i++)
        {
            text.Append("v ").Append(i).Append(" 0 0\n");
        }
        text.Append("f 1 2 3\n");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => ObjReader.Read(new MemoryStream(Encoding.ASCII.GetBytes(text.ToString())), cancel.Token));
    }
}
