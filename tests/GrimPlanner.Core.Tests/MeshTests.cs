using System.Numerics;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class StlReaderTests
{
    [Fact]
    public void Binary_file_with_solid_header_is_read_as_binary_and_corners_are_merged()
    {
        var bytes = StlFiles.Binary(StlFiles.Tetrahedron(), header: "solid but actually binary");

        var mesh = StlReader.Read(new MemoryStream(bytes));

        Assert.Equal(4, mesh.TriangleCount);
        Assert.Equal(4, mesh.Vertices.Length);
    }

    [Fact]
    public void Ascii_file_gives_the_same_mesh_as_binary()
    {
        var triangles = StlFiles.Terrain(5);

        var ascii = StlReader.Read(new MemoryStream(StlFiles.Ascii(triangles)));
        var binary = StlReader.Read(new MemoryStream(StlFiles.Binary(triangles)));

        Assert.Equal(binary.TriangleCount, ascii.TriangleCount);
        Assert.Equal(binary.Vertices.Length, ascii.Vertices.Length);
        Assert.Equal(binary.Bounds(), ascii.Bounds());
    }

    [Fact]
    public void Truncated_binary_file_reads_the_triangles_that_are_there()
    {
        var bytes = StlFiles.Binary(StlFiles.Tetrahedron(), header: "binary", declaredCount: 10);

        var mesh = StlReader.Read(new MemoryStream(bytes));

        Assert.Equal(4, mesh.TriangleCount);
    }

    [Fact]
    public void Truncated_binary_file_with_solid_header_is_still_read_as_binary()
    {
        var bytes = StlFiles.Binary(StlFiles.Tetrahedron(), header: "solid exported by some tool", declaredCount: 10);

        var mesh = StlReader.Read(new MemoryStream(bytes));

        Assert.Equal(4, mesh.TriangleCount);
    }

    [Fact]
    public void Ascii_file_with_accented_name_or_bom_is_read_as_text()
    {
        var text = System.Text.Encoding.UTF8.GetString(StlFiles.Ascii(StlFiles.Tetrahedron())).Replace("solid test", "solid Müller Zoë");
        var plain = System.Text.Encoding.UTF8.GetBytes(text);
        var withBom = System.Text.Encoding.UTF8.GetPreamble().Concat(plain).ToArray();

        Assert.Equal(4, StlReader.Read(new MemoryStream(plain)).TriangleCount);
        Assert.Equal(4, StlReader.Read(new MemoryStream(withBom)).TriangleCount);
    }

    [Fact]
    public void Text_file_without_triangles_is_an_error_not_an_empty_mesh()
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes("solid nothing\nendsolid nothing\n");

        Assert.Throws<FormatException>(() => StlReader.Read(new MemoryStream(bytes)));
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        var bytes = StlFiles.Binary(StlFiles.Terrain(10), header: "binary");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => StlReader.Read(new MemoryStream(bytes), cancel.Token));
    }

    [Fact]
    public void Degenerate_triangles_are_dropped()
    {
        var p = new Vector3(1, 1, 1);
        var triangles = StlFiles.Tetrahedron();
        triangles.Add((p, p, new Vector3(2, 2, 2)));

        var mesh = StlReader.Read(new MemoryStream(StlFiles.Binary(triangles, header: "binary")));

        Assert.Equal(4, mesh.TriangleCount);
    }

    [Fact]
    public void Normals_point_outwards_and_are_unit_length()
    {
        var mesh = StlReader.Read(new MemoryStream(StlFiles.Binary(StlFiles.Tetrahedron(), header: "binary")));
        var normals = mesh.ComputeNormals();
        var center = new Vector3(2.5f);

        for (var i = 0; i < mesh.Vertices.Length; i++)
        {
            Assert.InRange(normals[i].Length(), 0.999f, 1.001f);
            Assert.True(Vector3.Dot(normals[i], mesh.Vertices[i] - center) > 0, $"normal {i} points inwards");
        }
    }

    [Fact]
    public void Z_up_to_y_up_keeps_the_height_and_the_winding()
    {
        var mesh = new MeshData(new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new Vector3(0, 0, 5) }, new[] { 0, 1, 2 });

        var converted = mesh.ToYUp();

        Assert.Equal(new Vector3(0, 5, 0), converted.Vertices[3]);
        var before = Vector3.Cross(mesh.Vertices[1] - mesh.Vertices[0], mesh.Vertices[2] - mesh.Vertices[0]);
        var after = Vector3.Cross(converted.Vertices[1] - converted.Vertices[0], converted.Vertices[2] - converted.Vertices[0]);
        Assert.Equal(new Vector3(before.X, before.Z, -before.Y), after);
    }
}

public sealed class MeshReducerTests
{
    private static MeshData Terrain(int n) => StlReader.Read(new MemoryStream(StlFiles.Binary(StlFiles.Terrain(n), header: "binary")));

    [Fact]
    public void Reduces_to_at_most_the_budget_and_not_far_below_it()
    {
        var mesh = Terrain(150); // 45 000 triangles

        var reduced = MeshReducer.Reduce(mesh, 10_000);

        Assert.InRange(reduced.TriangleCount, 5_000, 10_000);
        Assert.All(reduced.Indices, i => Assert.InRange(i, 0, reduced.Vertices.Length - 1));
    }

    [Fact]
    public void Keeps_the_overall_size()
    {
        var mesh = Terrain(100);

        var reduced = MeshReducer.Reduce(mesh, 2_000);

        var (min, max) = mesh.Bounds();
        var (rmin, rmax) = reduced.Bounds();
        Assert.True(Vector3.Distance(min, rmin) < 2f && Vector3.Distance(max, rmax) < 2f, $"{min}-{max} vs {rmin}-{rmax}");
    }

    [Fact]
    public void Small_mesh_is_returned_unchanged()
    {
        var mesh = Terrain(10);

        Assert.Same(mesh, MeshReducer.Reduce(mesh, 1_000));
    }
}
