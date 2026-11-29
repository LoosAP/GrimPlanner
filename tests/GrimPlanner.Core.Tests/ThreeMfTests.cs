using System.IO.Compression;
using System.Numerics;
using System.Text;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class ThreeMfWriterTests
{
    [Fact]
    public void Round_trip_keeps_triangles_size_and_orientation_and_puts_the_part_on_z_0()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "out.3mf");
        var terrain = StlReader.Read(new MemoryStream(StlFiles.Binary(StlFiles.Terrain(20), header: "binary")));
        var lifted = Move(terrain, new Vector3(-40, 30, 12.5f));

        var layout = ThreeMfWriter.Write(path, new[] { ("terrain", lifted) });
        var read = ThreeMfReader.Read(path);

        Assert.Equal(1, layout.PlateCount);
        Assert.Equal(lifted.TriangleCount, read.TriangleCount);
        Assert.Equal(lifted.Vertices.Length, read.Vertices.Length);
        var (min, max) = lifted.Bounds();
        var (readMin, readMax) = read.Bounds();
        AssertNear(max - min, readMax - readMin);
        Assert.Equal(0f, readMin.Z, 3);
        AssertNear(min + layout.Parts[0].Offset, readMin);
        // Same orientation: every vertex is the original one moved by the offset.
        AssertNear(lifted.Vertices[17] + layout.Parts[0].Offset, read.Vertices[17]);
    }

    [Fact]
    public void Parts_are_packed_without_overlaps_and_spill_onto_new_plates()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "army.3mf");
        var parts = new List<(string Name, MeshData Mesh)>();
        for (var i = 0; i < 40; i++)
        {
            parts.Add(($"bit {i}", Box(new Vector3(i * 3, -i, 7), new Vector3(20 + i % 7 * 9, 15 + i % 5 * 11, 5 + i % 3))));
        }

        var layout = ThreeMfWriter.Write(path, parts, plateWidth: 120, plateDepth: 100, spacing: 4);
        var read = ThreeMfReader.Read(path);

        Assert.True(layout.PlateCount > 1, $"expected several plates, got {layout.PlateCount}");
        Assert.Equal(parts.Count, layout.Parts.Count);
        Assert.Equal(parts.Select(p => p.Mesh.TriangleCount).Sum(), read.TriangleCount);
        Assert.Equal(0f, read.Bounds().Min.Z, 3);
        var footprints = new List<(int Plate, Vector3 Min, Vector3 Max)>();
        for (var i = 0; i < parts.Count; i++)
        {
            var placement = layout.Parts[i];
            Assert.Equal(parts[i].Name, placement.Name);
            Assert.False(placement.Oversize);
            Assert.InRange(placement.Plate, 0, layout.PlateCount - 1);
            var (min, max) = parts[i].Mesh.Bounds();
            var placedMin = min + placement.Offset;
            var placedMax = max + placement.Offset;
            Assert.Equal(0f, placedMin.Z, 3);
            Assert.InRange(placedMin.X, -0.001f, 120.001f);
            Assert.InRange(placedMax.X, -0.001f, 120.001f);
            Assert.InRange(placedMin.Y, -0.001f, 100.001f);
            Assert.InRange(placedMax.Y, -0.001f, 100.001f);
            footprints.Add((placement.Plate, placedMin, placedMax));
        }
        for (var a = 0; a < footprints.Count; a++)
        {
            for (var b = a + 1; b < footprints.Count; b++)
            {
                if (footprints[a].Plate != footprints[b].Plate)
                {
                    continue;
                }
                var apart = footprints[a].Max.X + 4 <= footprints[b].Min.X + 0.001f
                    || footprints[b].Max.X + 4 <= footprints[a].Min.X + 0.001f
                    || footprints[a].Max.Y + 4 <= footprints[b].Min.Y + 0.001f
                    || footprints[b].Max.Y + 4 <= footprints[a].Min.Y + 0.001f;
                Assert.True(apart, $"parts {a} and {b} overlap on plate {footprints[a].Plate}");
            }
        }
        // Plates sit side by side in the file: the last plate starts at (count - 1) * (width + gap).
        var expectedMinX = (layout.PlateCount - 1) * (120 + ThreeMfWriter.PlateGap);
        Assert.True(read.Bounds().Max.X > expectedMinX, "the last plate is not where it should be");
        Assert.True(read.Bounds().Max.X <= expectedMinX + 120.001f);
    }

    [Fact]
    public void Part_larger_than_the_plate_goes_alone_on_its_own_plate_and_is_flagged()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "big.3mf");
        var parts = new List<(string Name, MeshData Mesh)>
        {
            ("small a", Box(Vector3.Zero, new Vector3(20, 20, 10))),
            ("tank hull", Box(Vector3.Zero, new Vector3(300, 50, 40))),
            ("small b", Box(Vector3.Zero, new Vector3(20, 20, 10))),
        };

        var layout = ThreeMfWriter.Write(path, parts);

        var hull = layout.Parts[1];
        Assert.True(hull.Oversize);
        Assert.False(layout.Parts[0].Oversize);
        Assert.False(layout.Parts[2].Oversize);
        Assert.DoesNotContain(layout.Parts, p => p != hull && p.Plate == hull.Plate);
        Assert.Equal(layout.Parts[0].Plate, layout.Parts[2].Plate);
        Assert.Equal(2, layout.PlateCount);
        Assert.Equal(parts.Select(p => p.Mesh.TriangleCount).Sum(), ThreeMfReader.Read(path).TriangleCount);
    }

    [Fact]
    public void Output_is_a_core_3mf_package_with_named_objects()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "named.3mf");

        ThreeMfWriter.Write(path, new[] { ("Sergeant <head> & \"arm\"", Box(Vector3.Zero, Vector3.One)) });

        using var archive = ZipFile.OpenRead(path);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("_rels/.rels"));
        using var reader = new StreamReader(archive.GetEntry("3D/3dmodel.model")!.Open());
        var model = System.Xml.Linq.XDocument.Load(reader);
        System.Xml.Linq.XNamespace core = ThreeMfReader.CoreNamespace;
        Assert.Equal("millimeter", model.Root!.Attribute("unit")!.Value);
        Assert.Equal("Sergeant <head> & \"arm\"", model.Root.Descendants(core + "object").Single().Attribute("name")!.Value);
        Assert.Single(model.Root.Descendants(core + "item"));
    }

    [Fact]
    public void Existing_file_is_replaced_and_no_temp_file_is_left()
    {
        using var temp = new TempFolder();
        var path = temp.File("out.3mf", new byte[] { 1, 2, 3 });

        ThreeMfWriter.Write(path, new[] { ("box", Box(Vector3.Zero, Vector3.One)) });

        Assert.Equal(12, ThreeMfReader.Read(path).TriangleCount);
        Assert.Equal(new[] { path }, Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void Writing_can_be_cancelled_and_leaves_nothing_behind()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "cancelled.3mf");
        var terrain = StlReader.Read(new MemoryStream(StlFiles.Binary(StlFiles.Terrain(200), header: "binary")));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => ThreeMfWriter.Write(path, new[] { ("terrain", terrain) }, cancel: cancel.Token));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public void Empty_input_is_rejected()
    {
        using var temp = new TempFolder();

        Assert.Throws<ArgumentException>(() => ThreeMfWriter.Write(Path.Combine(temp.Path, "x.3mf"), Array.Empty<(string, MeshData)>()));
    }

    internal static MeshData Box(Vector3 min, Vector3 size)
    {
        var v = new Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            v[i] = min + size * new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1);
        }
        var indices = new[]
        {
            0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4,
            2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5,
        };
        return new MeshData(v, indices);
    }

    private static MeshData Move(MeshData mesh, Vector3 by) => new(mesh.Vertices.Select(v => v + by).ToArray(), mesh.Indices);

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 0.001f, $"expected {expected}, got {actual}");
}

public sealed class ThreeMfReaderTests
{
    private const string Rels =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Target=\"/3D/model.model\" Id=\"rel0\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/></Relationships>";

    private const string Tetrahedron =
        "<mesh><vertices><vertex x=\"0\" y=\"0\" z=\"0\"/><vertex x=\"1\" y=\"0\" z=\"0\"/><vertex x=\"0\" y=\"1\" z=\"0\"/><vertex x=\"0\" y=\"0\" z=\"1\"/></vertices>"
        + "<triangles><triangle v1=\"0\" v2=\"2\" v3=\"1\"/><triangle v1=\"0\" v2=\"1\" v3=\"3\"/><triangle v1=\"0\" v2=\"3\" v3=\"2\"/><triangle v1=\"1\" v2=\"2\" v3=\"3\"/></triangles></mesh>";

    private static string Model(string body, string unit = "millimeter") =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><model unit=\"{unit}\" xml:lang=\"en-US\" "
        + "xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" "
        + "xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">"
        + body + "</model>";

    private static byte[] Package(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }
        return stream.ToArray();
    }

    private static MeshData Read(byte[] package) => ThreeMfReader.Read(new MemoryStream(package));

    [Fact]
    public void Components_transforms_units_and_production_parts_are_resolved()
    {
        // Root in centimetres. Object 2 holds a translated copy of object 1 (same part, no path) and
        // object 5 from an external part (Bambu Studio / OrcaSlicer style), turned 90 degrees about z.
        // Object 3 is a support and must not be printed.
        var root = Model(
            "<resources>"
            + "<object id=\"1\" type=\"model\">" + Tetrahedron + "</object>"
            + "<object id=\"3\" type=\"support\">" + Tetrahedron + "</object>"
            + "<object id=\"2\" type=\"model\"><components>"
            + "<component objectid=\"1\" transform=\"1 0 0 0 1 0 0 0 1 10 0 0\"/>"
            + "<component p:path=\"/3D/Objects/object_1.model\" objectid=\"5\" transform=\"0 1 0 -1 0 0 0 0 1 0 20 0\"/>"
            + "</components></object>"
            + "</resources>"
            + "<build><item objectid=\"2\" transform=\"1 0 0 0 1 0 0 0 1 0 0 1\"/><item objectid=\"3\"/></build>",
            unit: "centimeter");
        var external = Model("<resources><object id=\"5\" type=\"model\">" + Tetrahedron + "</object></resources><build/>");

        var mesh = Read(Package(("_rels/.rels", Rels), ("3D/model.model", root), ("3D/Objects/object_1.model", external)));

        Assert.Equal(8, mesh.TriangleCount);
        Assert.Equal(8, mesh.Vertices.Length);
        var (min, max) = mesh.Bounds();
        AssertNear(new Vector3(-10, 0, 10), min);
        AssertNear(new Vector3(110, 210, 20), max);
        // The rotated copy: (1, 0, 0) -> (0, 1, 0), then +20 cm in y and +1 cm in z.
        Assert.Contains(mesh.Vertices, v => Vector3.Distance(v, new Vector3(0, 210, 10)) < 0.001f);
        Assert.Contains(mesh.Vertices, v => Vector3.Distance(v, new Vector3(-10, 200, 10)) < 0.001f);
    }

    [Fact]
    public void Component_fan_out_bomb_is_refused_before_expanding()
    {
        // each level reuses the level below ten times: 10^8 copies of a tetrahedron from a few KB
        var objects = new StringBuilder("<object id=\"1\" type=\"model\">" + Tetrahedron + "</object>");
        for (var level = 2; level <= 9; level++)
        {
            objects.Append($"<object id=\"{level}\" type=\"model\"><components>");
            for (var copy = 0; copy < 10; copy++)
            {
                objects.Append($"<component objectid=\"{level - 1}\"/>");
            }
            objects.Append("</components></object>");
        }
        var root = Model("<resources>" + objects + "</resources><build><item objectid=\"9\"/></build>");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var error = Assert.Throws<FormatException>(() => Read(Package(("_rels/.rels", Rels), ("3D/model.model", root))));

        Assert.Matches("triangles|places objects", error.Message); // whichever cap trips first
        Assert.True(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Control_characters_in_part_names_are_dropped()
    {
        var path = Path.Combine(Path.GetTempPath(), $"grimplanner-{Guid.NewGuid():N}.3mf");
        try
        {
            ThreeMfWriter.Write(path, new[] { ("bad\u0001name\u0007", ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(5))) });
            using var archive = ZipFile.OpenRead(path);
            using var reader = new StreamReader(archive.GetEntry("3D/3dmodel.model")!.Open());
            Assert.Contains("name=\"badname\"", reader.ReadToEnd());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("micron", 0.001f)]
    [InlineData("millimeter", 1f)]
    [InlineData("inch", 25.4f)]
    [InlineData("foot", 304.8f)]
    [InlineData("meter", 1000f)]
    public void Units_are_converted_to_millimetres(string unit, float scale)
    {
        var root = Model("<resources><object id=\"1\" type=\"model\">" + Tetrahedron + "</object></resources><build><item objectid=\"1\"/></build>", unit);

        var mesh = Read(Package(("3D/3dmodel.model", root)));

        Assert.Equal(scale, mesh.Bounds().Max.X, 4);
    }

    [Fact]
    public void Without_rels_the_conventional_model_path_is_used()
    {
        var root = Model("<resources><object id=\"1\">" + Tetrahedron + "</object></resources><build><item objectid=\"1\"/></build>");

        Assert.Equal(4, Read(Package(("3D/3dmodel.model", root))).TriangleCount);
    }

    [Fact]
    public void Missing_model_is_an_error()
    {
        var error = Assert.Throws<FormatException>(() => Read(Package(("_rels/.rels", Rels), ("Metadata/thumbnail.png", "x"))));

        Assert.Contains("no 3D model", error.Message);
    }

    [Fact]
    public void Missing_external_part_is_an_error()
    {
        var root = Model("<resources><object id=\"2\"><components><component p:path=\"/3D/Objects/gone.model\" objectid=\"1\"/></components></object></resources>"
            + "<build><item objectid=\"2\"/></build>");

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("gone.model", error.Message);
    }

    [Fact]
    public void Fan_out_of_empty_objects_is_refused_quickly()
    {
        // no triangles anywhere, so the triangle cap never trips; the placements must be counted
        var objects = new StringBuilder("<object id=\"0\" type=\"model\"/>");
        for (var level = 1; level <= 3; level++)
        {
            objects.Append($"<object id=\"{level}\" type=\"model\"><components>");
            for (var copy = 0; copy < 1000; copy++)
            {
                objects.Append($"<component objectid=\"{level - 1}\"/>");
            }
            objects.Append("</components></object>");
        }
        var root = Model("<resources>" + objects + "</resources><build><item objectid=\"3\"/></build>");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("places objects", error.Message);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Object_inside_an_object_is_an_error()
    {
        // the inner empty object used to end the outer one early, so its bad corner went unchecked
        var root = Model("<resources><object id=\"1\"><mesh><vertices><vertex x=\"0\" y=\"0\" z=\"0\"/></vertices>"
            + "<triangles><triangle v1=\"0\" v2=\"0\" v3=\"9\"/></triangles></mesh><object id=\"2\"/></object></resources>"
            + "<build><item objectid=\"1\"/></build>");

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("object inside object", error.Message);
    }

    [Fact]
    public void Unused_vertices_are_not_placed_with_every_copy()
    {
        // one triangle with many unused vertices, placed many times: the work must follow the triangles
        var vertices = new StringBuilder();
        for (var i = 0; i < 20_000; i++)
        {
            vertices.Append($"<vertex x=\"{i}\" y=\"0\" z=\"0\"/>");
        }
        var objects = new StringBuilder("<object id=\"0\"><mesh><vertices>" + vertices
            + "<vertex x=\"0\" y=\"1\" z=\"0\"/><vertex x=\"0\" y=\"0\" z=\"1\"/></vertices>"
            + "<triangles><triangle v1=\"5\" v2=\"20000\" v3=\"20001\"/></triangles></mesh></object>");
        for (var level = 1; level <= 4; level++)
        {
            objects.Append($"<object id=\"{level}\"><components>");
            for (var copy = 0; copy < 10; copy++)
            {
                objects.Append($"<component objectid=\"{level - 1}\"/>");
            }
            objects.Append("</components></object>");
        }
        var root = Model("<resources>" + objects + "</resources><build><item objectid=\"4\"/></build>");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var mesh = Read(Package(("3D/3dmodel.model", root)));

        Assert.Equal(10_000, mesh.TriangleCount);
        Assert.Contains(new Vector3(5, 0, 0), mesh.Vertices);
        Assert.DoesNotContain(new Vector3(6, 0, 0), mesh.Vertices);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Unpacked_size_cap_applies_to_files()
    {
        using var temp = new TempFolder();
        var root = Model("<resources><object id=\"1\">" + Tetrahedron + "</object></resources><build><item objectid=\"1\"/></build>");
        var path = Path.Combine(temp.Path, "small.3mf");
        File.WriteAllBytes(path, Package(("3D/3dmodel.model", root)));

        Assert.Throws<FormatException>(() => MeshFiles.Read(path, default, maxUnpackedBytes: 100));
        Assert.Equal(4, MeshFiles.Read(path, default, maxUnpackedBytes: 1 << 20).TriangleCount);
    }

    [Fact]
    public void Component_cycle_is_an_error()
    {
        var root = Model("<resources>"
            + "<object id=\"1\"><components><component objectid=\"2\"/></components></object>"
            + "<object id=\"2\"><components><component objectid=\"3\"/></components></object>"
            + "<object id=\"3\"><components><component objectid=\"1\"/></components></object>"
            + "</resources><build><item objectid=\"1\"/></build>");

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("cycle", error.Message);
    }

    [Fact]
    public void Components_nested_too_deep_are_an_error()
    {
        var objects = new StringBuilder("<object id=\"0\">" + Tetrahedron + "</object>");
        for (var i = 1; i <= 20; i++)
        {
            objects.Append($"<object id=\"{i}\"><components><component objectid=\"{i - 1}\"/></components></object>");
        }
        var root = Model("<resources>" + objects + "</resources><build><item objectid=\"20\"/></build>");

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("deeper than 16", error.Message);
    }

    [Theory]
    [InlineData("v1=\"0\" v2=\"1\" v3=\"4\"")]
    [InlineData("v1=\"-1\" v2=\"1\" v3=\"2\"")]
    public void Triangle_index_out_of_range_is_an_error(string corners)
    {
        var root = Model("<resources><object id=\"1\"><mesh><vertices><vertex x=\"0\" y=\"0\" z=\"0\"/><vertex x=\"1\" y=\"0\" z=\"0\"/>"
            + "<vertex x=\"0\" y=\"1\" z=\"0\"/></vertices><triangles><triangle " + corners + "/></triangles></mesh></object></resources>"
            + "<build><item objectid=\"1\"/></build>");

        var error = Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));

        Assert.Contains("only 3 vertices", error.Message);
    }

    [Fact]
    public void Unknown_object_in_build_is_an_error()
    {
        var root = Model("<resources><object id=\"1\">" + Tetrahedron + "</object></resources><build><item objectid=\"9\"/></build>");

        Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));
    }

    [Fact]
    public void Dtd_is_refused()
    {
        var root = "<?xml version=\"1.0\"?><!DOCTYPE model [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;\">]>"
            + "<model unit=\"millimeter\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources/><build/></model>";

        Assert.Throws<FormatException>(() => Read(Package(("3D/3dmodel.model", root))));
    }

    [Fact]
    public void File_that_is_not_a_zip_is_an_error()
    {
        Assert.Throws<FormatException>(() => Read(Encoding.ASCII.GetBytes("solid not a 3mf\nendsolid\n")));
    }

    [Fact]
    public void Entry_larger_than_the_limit_is_refused_before_reading()
    {
        var root = Model("<resources><object id=\"1\">" + Tetrahedron + "</object></resources><build><item objectid=\"1\"/></build>");
        var package = Package(("3D/3dmodel.model", root));

        var error = Assert.Throws<FormatException>(() =>
            ThreeMfReader.Read(new MemoryStream(package), default, maxEntryBytes: 100, maxTotalBytes: 1 << 20));

        Assert.Contains("too large", error.Message);
    }

    [Fact]
    public void Package_larger_than_the_total_limit_is_stopped_while_reading()
    {
        var root = Model("<resources><object id=\"1\">" + Tetrahedron + "</object></resources><build><item objectid=\"1\"/></build>");
        var package = Package(("_rels/.rels", Rels.Replace("/3D/model.model", "/3D/3dmodel.model")), ("3D/3dmodel.model", root));

        var error = Assert.Throws<FormatException>(() =>
            ThreeMfReader.Read(new MemoryStream(package), default, maxEntryBytes: 1 << 20, maxTotalBytes: Rels.Length + 100));

        Assert.Contains("too large", error.Message);
        Assert.Equal(4, ThreeMfReader.Read(new MemoryStream(package), default, maxEntryBytes: 1 << 20, maxTotalBytes: 1 << 20).TriangleCount);
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "terrain.3mf");
        var terrain = StlReader.Read(new MemoryStream(StlFiles.Binary(StlFiles.Terrain(200), header: "binary")));
        ThreeMfWriter.Write(path, new[] { ("terrain", terrain) });
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => ThreeMfReader.Read(path, cancel.Token));
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 0.001f, $"expected {expected}, got {actual}");
}

public sealed class MeshFilesTests
{
    [Fact]
    public void Reader_is_chosen_by_extension_ignoring_case()
    {
        using var temp = new TempFolder();
        var stl = temp.File("a/Part.STL", StlFiles.Binary(StlFiles.Tetrahedron(), header: "binary"));
        var obj = temp.File("a/part.Obj", Encoding.ASCII.GetBytes("v 0 0 0\nv 10 0 0\nv 0 10 0\nv 0 0 10\nf 1 3 2\nf 1 2 4\nf 1 4 3\nf 2 3 4\n"));
        var threeMf = Path.Combine(temp.Path, "a", "part.3MF");
        ThreeMfWriter.Write(threeMf, new[] { ("box", ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(10))) });

        Assert.Equal(4, MeshFiles.Read(stl).TriangleCount);
        Assert.Equal(4, MeshFiles.Read(obj).TriangleCount);
        Assert.Equal(12, MeshFiles.Read(threeMf).TriangleCount);
    }

    [Theory]
    [InlineData("model.stl", true)]
    [InlineData("MODEL.OBJ", true)]
    [InlineData("plate.3mf", true)]
    [InlineData("C:/Some Folder/x.3Mf", true)]
    [InlineData("model.lys", false)]
    [InlineData("model", false)]
    [InlineData("stl", false)]
    public void Can_read_knows_the_supported_extensions(string path, bool expected)
    {
        Assert.Equal(expected, MeshFiles.CanRead(path));
    }

    [Fact]
    public void Unsupported_extension_is_refused()
    {
        using var temp = new TempFolder();
        var path = temp.File("model.ply", new byte[] { 1 });

        Assert.Throws<NotSupportedException>(() => MeshFiles.Read(path));
    }
}
