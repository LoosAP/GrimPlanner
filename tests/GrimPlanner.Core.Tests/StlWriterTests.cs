using System.Numerics;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class StlWriterTests
{
    [Fact]
    public void Parts_are_written_where_their_transforms_put_them_as_one_mesh_standing_on_z_0()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "build.stl");
        var body = ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(10, 10, 20));
        var head = ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(4, 4, 4));
        var parts = new[]
        {
            (body, Matrix4x4.CreateTranslation(0, 0, 5)),
            (head, Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(7, 3, 25)),
        };

        Assert.Equal(24, StlWriter.Write(path, parts));
        var read = StlReader.Read(path);

        Assert.Equal(24, read.TriangleCount);
        var (min, max) = read.Bounds();
        // everything drops by 5 mm: the body now starts on the bed and the head sits on top of it
        AssertNear(new Vector3(0, 0, 0), min);
        AssertNear(new Vector3(10, 10, 24), max);
        var headTop = read.Vertices.Where(v => v.Z > 20.5f).ToList();
        AssertNear(new Vector3(3, 3, 20), new Vector3(headTop.Min(v => v.X), headTop.Min(v => v.Y), 20));
        AssertNear(new Vector3(7, 7, 24), new Vector3(headTop.Max(v => v.X), headTop.Max(v => v.Y), headTop.Max(v => v.Z)));
        AssertOutward(read);
    }

    [Fact]
    public void A_mirrored_part_keeps_its_faces_pointing_out()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "mirrored.stl");
        var box = ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(6, 4, 2));

        StlWriter.Write(path, new[] { (box, Matrix4x4.CreateScale(-1, 1, 1)) });

        AssertOutward(StlReader.Read(path));
    }

    [Fact]
    public void Output_is_binary_and_does_not_look_like_ascii()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "out.stl");

        StlWriter.Write(path, new[] { (ThreeMfWriterTests.Box(Vector3.Zero, Vector3.One), Matrix4x4.Identity) });

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(80 + 4 + 12 * 50, bytes.Length);
        Assert.Equal(12u, BitConverter.ToUInt32(bytes, 80));
        Assert.False(System.Text.Encoding.ASCII.GetString(bytes, 0, 5).Equals("solid", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_failed_write_leaves_an_existing_file_alone_and_no_temp_file()
    {
        using var temp = new TempFolder();
        var path = temp.File("out.stl", new byte[] { 1, 2, 3 });
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            StlWriter.Write(path, new[] { (ThreeMfWriterTests.Box(Vector3.Zero, Vector3.One), Matrix4x4.Identity) }, cancel.Token));

        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Laid_out_parts_keep_their_orientation_and_sit_where_the_plate_layout_puts_them()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "plates.stl");
        var parts = new[]
        {
            // Box takes a corner and a size
            ("wide", ThreeMfWriterTests.Box(new Vector3(-50, -50, 7), new Vector3(100, 80, 10))),
            ("second", ThreeMfWriterTests.Box(new Vector3(0, 0, -3), new Vector3(90, 20, 5))),
            ("small", ThreeMfWriterTests.Box(new Vector3(5, 5, 5), new Vector3(10, 10, 20))),
        };

        var layout = StlWriter.WriteLaidOut(path, parts, plateWidth: 120, plateDepth: 100, spacing: 4);
        var read = StlReader.Read(path);

        Assert.Equal(parts.Sum(p => p.Item2.TriangleCount), read.TriangleCount);
        Assert.Equal(2, layout.PlateCount);
        var starts = ThreeMfWriter.PlateStarts(layout, parts, 120);
        // each part, moved by its placement and its plate start, is a box of the read mesh: same size, on z = 0
        for (var i = 0; i < parts.Length; i++)
        {
            var (min, max) = parts[i].Item2.Bounds();
            var shift = layout.Parts[i].Offset + new Vector3(starts[layout.Parts[i].Plate], 0, 0);
            Assert.Equal(0f, min.Z + shift.Z, 3);
            var corner = min + shift;
            var far = max + shift;
            Assert.Contains(read.Vertices, v => Vector3.Distance(v, corner) < 1e-3f);
            Assert.Contains(read.Vertices, v => Vector3.Distance(v, far) < 1e-3f);
        }
        Assert.Equal(0f, read.Bounds().Min.Z, 3);
        AssertOutward(read);
    }

    [Fact]
    public void A_part_placed_at_a_non_finite_coordinate_is_refused()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "nan.stl");
        var box = ThreeMfWriterTests.Box(Vector3.Zero, Vector3.One);

        Assert.Throws<ArgumentException>(() => StlWriter.Write(path, new[] { (box, Matrix4x4.CreateTranslation(0, 0, float.NaN)) }));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Nothing_to_write_is_refused()
    {
        using var temp = new TempFolder();
        Assert.Throws<ArgumentException>(() => StlWriter.Write(Path.Combine(temp.Path, "x.stl"), Array.Empty<(MeshData, Matrix4x4)>()));
    }

    /// <summary>A closed mesh whose faces point out has a positive signed volume.</summary>
    private static void AssertOutward(MeshData mesh)
    {
        var volume = 0f;
        for (var i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6f;
        }
        Assert.True(volume > 0, $"signed volume {volume}");
    }

    private static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"expected {expected}, got {actual}");
    }
}
