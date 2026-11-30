using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;
using GrimPlanner.Core.Painting;
using Microsoft.Data.Sqlite;

namespace GrimPlanner.Core.Tests;

internal static class Shapes
{
    /// <summary>A closed box with shared corners, triangles counter-clockwise seen from outside.</summary>
    public static MeshData Box(Vector3 min, Vector3 max)
    {
        var v = new[]
        {
            new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, max.Y, min.Z), new Vector3(min.X, max.Y, min.Z),
            new Vector3(min.X, min.Y, max.Z), new Vector3(max.X, min.Y, max.Z), new Vector3(max.X, max.Y, max.Z), new Vector3(min.X, max.Y, max.Z),
        };
        var i = new[]
        {
            0, 2, 1, 0, 3, 2, // bottom (-Z)
            4, 5, 6, 4, 6, 7, // top (+Z)
            0, 1, 5, 0, 5, 4, // front (-Y)
            1, 2, 6, 1, 6, 5, // right (+X)
            2, 3, 7, 2, 7, 6, // back (+Y)
            3, 0, 4, 3, 4, 7, // left (-X)
        };
        return new MeshData(v, i);
    }

    /// <summary>A flat square grid in the XY plane, optionally with one vertex raised into a spike.</summary>
    public static MeshData Grid(int cells, float size, int? raiseIndex = null, float raiseBy = 0)
    {
        var n = cells + 1;
        var vertices = new Vector3[n * n];
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                vertices[y * n + x] = new Vector3(x * size / cells, y * size / cells, 0);
            }
        }
        if (raiseIndex is { } r)
        {
            vertices[r].Z = raiseBy;
        }
        var indices = new List<int>();
        for (var y = 0; y < cells; y++)
        {
            for (var x = 0; x < cells; x++)
            {
                var a = y * n + x;
                indices.AddRange(new[] { a, a + 1, a + n + 1, a, a + n + 1, a + n });
            }
        }
        return new MeshData(vertices, indices.ToArray());
    }

    /// <summary>A UV sphere: smooth everywhere, so it is one region.</summary>
    public static MeshData Sphere(float radius, int rings = 24, int segments = 32)
    {
        var vertices = new List<Vector3> { new(0, 0, radius) };
        for (var r = 1; r < rings; r++)
        {
            var phi = MathF.PI * r / rings;
            for (var s = 0; s < segments; s++)
            {
                var theta = 2 * MathF.PI * s / segments;
                vertices.Add(new Vector3(radius * MathF.Sin(phi) * MathF.Cos(theta), radius * MathF.Sin(phi) * MathF.Sin(theta), radius * MathF.Cos(phi)));
            }
        }
        vertices.Add(new Vector3(0, 0, -radius));
        var bottom = vertices.Count - 1;
        var indices = new List<int>();
        int At(int ring, int seg) => 1 + (ring - 1) * segments + (seg + segments) % segments;
        for (var s = 0; s < segments; s++)
        {
            indices.AddRange(new[] { 0, At(1, s), At(1, s + 1) });
            indices.AddRange(new[] { bottom, At(rings - 1, s + 1), At(rings - 1, s) });
        }
        for (var r = 1; r < rings - 1; r++)
        {
            for (var s = 0; s < segments; s++)
            {
                indices.AddRange(new[] { At(r, s), At(r + 1, s), At(r + 1, s + 1) });
                indices.AddRange(new[] { At(r, s), At(r + 1, s + 1), At(r, s + 1) });
            }
        }
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }
}

public sealed class PaintCatalogTests
{
    [Fact]
    public void Bundled_catalogue_has_the_four_brands_with_unique_ids_and_colours()
    {
        var catalog = PaintCatalog.WithBuiltIn();

        Assert.True(catalog.All.Count > 3000, $"{catalog.All.Count} paints");
        Assert.Equal(new[] { "AK Interactive", "Citadel", "The Army Painter", "Vallejo" }, catalog.Brands.OrderBy(b => b));
        Assert.Equal(catalog.All.Count, catalog.All.Select(p => p.Id).Distinct().Count());
        Assert.All(catalog.All, p => Assert.True(Paint.TryParseHex(p.Hex, out _), p.Id));
        Assert.Equal("#0F3D7C", catalog.Find("citadel/macragge-blue-base")!.Hex); // as in the source dataset
        Assert.True(catalog.Find("citadel/leadbelcher-base")!.Metallic);
        Assert.False(catalog.Find("citadel/abaddon-black-base")!.Metallic);
    }

    [Fact]
    public void Search_matches_every_word_and_filters_by_brand()
    {
        var catalog = PaintCatalog.WithBuiltIn();

        var found = catalog.Search("macragge blue", "Citadel");

        Assert.Contains(found, p => p.Id == "citadel/macragge-blue-base");
        Assert.All(found, p => Assert.Equal("Citadel", p.Brand));
        Assert.Empty(catalog.Search("macragge", "Vallejo"));
    }

    [Fact]
    public void Custom_paints_join_the_catalogue()
    {
        var mine = new Paint { Id = "custom/my-blue", Brand = "Mine", Name = "My Blue", Hex = "#123456" };

        var catalog = PaintCatalog.WithBuiltIn(new[] { mine });

        Assert.Same(mine, catalog.Find("custom/my-blue"));
        Assert.True(mine.IsCustom);
        Assert.Equal(new Vector3(0x12 / 255f, 0x34 / 255f, 0x56 / 255f), mine.Color);
    }

    [Theory]
    [InlineData("#12345")]
    [InlineData("123456")]
    [InlineData("#GG0000")]
    [InlineData(null)]
    public void Malformed_hex_is_rejected(string? hex) => Assert.False(Paint.TryParseHex(hex, out _));

    [Fact]
    public void Hex_round_trips() => Assert.Equal("#0D407F", Paint.ToHex(new Vector3(0x0D / 255f, 0x40 / 255f, 0x7F / 255f)));
}

public sealed class SchemeTests
{
    [Fact]
    public void Every_built_in_scheme_paints_every_role_with_known_paints()
    {
        var catalog = PaintCatalog.WithBuiltIn();

        Assert.Equal(SchemeLibrary.DefaultId, SchemeLibrary.BuiltIn[0].Id);
        foreach (var scheme in SchemeLibrary.BuiltIn)
        {
            foreach (var role in Enum.GetValues<RegionRole>())
            {
                var recipe = scheme.For(role);
                Assert.True(recipe?.Base is not null, $"{scheme.Id} has no base for {role}");
                foreach (var id in recipe!.PaintIds)
                {
                    Assert.True(catalog.Find(id) is not null, $"{scheme.Id}/{role}: unknown paint {id}");
                }
            }
        }
    }

    [Fact]
    public void A_model_gets_its_chapter_scheme_and_user_schemes_win()
    {
        var builtIn = SchemeLibrary.BuiltIn;

        Assert.Equal("raven-guard", SchemeLibrary.ForTags(builtIn, new[] { "chapter", "raven guard" }).Id);
        Assert.Equal(SchemeLibrary.DefaultId, SchemeLibrary.ForTags(builtIn, new[] { "Necrons" }).Id);

        var mine = builtIn.First(s => s.Id == "raven-guard").CopyAs("custom/my-ravens", "My Ravens");
        Assert.Equal("custom/my-ravens", SchemeLibrary.ForTags(builtIn.Append(mine), new[] { "Raven Guard" }).Id);
    }

    [Fact]
    public void Schemes_round_trip_through_the_store_json()
    {
        var scheme = SchemeLibrary.BuiltIn.First(s => s.Id == "ultramarines").CopyAs("custom/u", "U");

        var back = KitbashJson.Read<ChapterScheme>(KitbashJson.Write(scheme));

        Assert.Equal(scheme.Roles[RegionRole.Armour], back.Roles[RegionRole.Armour]);
        Assert.Equal(Enum.GetValues<RegionRole>().Length, back.Roles.Count);
    }
}

public sealed class RegionFinderTests
{
    [Fact]
    public void A_box_splits_into_its_six_faces()
    {
        var regions = RegionFinder.Find(Shapes.Box(Vector3.Zero, new Vector3(10, 10, 10)), PartType.Body);

        Assert.Equal(6, regions.Regions.Count);
        Assert.Equal(8, regions.VertexCount);
        regions.Validate();
        Assert.All(regions.Regions, r => Assert.Equal(100f, r.Area, 3));
    }

    [Fact]
    public void A_smooth_sphere_is_one_region()
    {
        var regions = RegionFinder.Find(Shapes.Sphere(10), PartType.Head);

        Assert.Single(regions.Regions);
        Assert.Equal(RegionRole.Armour, regions.Regions[0].Role);
    }

    [Fact]
    public void Slivers_are_merged_into_their_neighbour()
    {
        // a sharp little spike on a big flat plate: its faces are creased off, then merged back
        var cells = 40;
        var spike = 20 * (cells + 1) + 20;
        var regions = RegionFinder.Find(Shapes.Grid(cells, 40, spike, 1.5f), PartType.Body);

        Assert.Single(regions.Regions);
    }

    [Fact]
    public void The_biggest_region_comes_first_and_takes_the_part_types_role()
    {
        var weapon = RegionFinder.Find(Shapes.Box(Vector3.Zero, new Vector3(40, 4, 4)), PartType.Weapon);
        var basePart = RegionFinder.Find(Shapes.Box(Vector3.Zero, new Vector3(25, 25, 3)), PartType.Base);

        Assert.True(weapon.Regions[0].Area >= weapon.Regions.Max(r => r.Area));
        Assert.Equal(RegionRole.Weapon, weapon.Regions[0].Role);
        Assert.All(basePart.Regions, r => Assert.Equal(RegionRole.Base, r.Role));
    }

    [Fact]
    public void Validate_refuses_regions_that_do_not_fit()
    {
        var good = RegionFinder.Find(Shapes.Box(Vector3.Zero, Vector3.One), PartType.Body);
        var bad = new PartRegions { VertexCount = 8, VertexRegion = Enumerable.Repeat((ushort)7, 8).ToArray(), Regions = good.Regions };

        Assert.Throws<FormatException>(bad.Validate);
        Assert.True(good.Fits(8));
        Assert.False(good.Fits(9));
    }
}

public sealed class PainterTests
{
    private static readonly PaintCatalog Catalog = PaintCatalog.WithBuiltIn();

    private static PartRegions TwoRegions() => new()
    {
        VertexCount = 4,
        VertexRegion = new ushort[] { 0, 0, 1, 1 },
        Regions = new List<PaintRegion>
        {
            new(RegionRole.Armour, 10, Vector3.Zero, Vector3.UnitZ),
            new(RegionRole.Trim, 1, Vector3.Zero, Vector3.UnitZ),
        },
    };

    [Fact]
    public void Auto_paint_uses_the_scheme_for_each_role()
    {
        var scheme = SchemeLibrary.BuiltIn.First(s => s.Id == "ultramarines");

        var paint = Painter.Colorize(TwoRegions(), null, scheme, Catalog);

        Assert.Equal("citadel/macragge-blue-base", paint[0].PaintId);
        Assert.Equal("citadel/retributor-armour-base", paint[3].PaintId);
        Assert.True(paint[3].Metallic);
    }

    [Fact]
    public void Brush_beats_fill_beats_scheme_and_auto_off_leaves_only_the_hand_painting()
    {
        var scheme = SchemeLibrary.BuiltIn.First(s => s.Id == "ultramarines");
        var job = new NodePaint
        {
            Regions = { [1] = "citadel/mephiston-red-base" },
            Vertices = { [3] = "citadel/abaddon-black-base", [99] = "citadel/abaddon-black-base" }, // 99 is stale: ignored
        };

        var painted = Painter.Colorize(TwoRegions(), job, scheme, Catalog);
        job.Auto = false;
        var manual = Painter.Colorize(TwoRegions(), job, scheme, Catalog);

        Assert.Equal("citadel/mephiston-red-base", painted[2].PaintId);
        Assert.Equal("citadel/abaddon-black-base", painted[3].PaintId);
        Assert.Null(manual[0].PaintId);
        Assert.Equal(Painter.Bare, manual[0].Color);
        Assert.Equal("citadel/mephiston-red-base", manual[2].PaintId);
    }

    [Fact]
    public void Unknown_paint_ids_show_bare()
    {
        var job = new NodePaint { Regions = { [0] = "nobody/nothing" } };

        var paint = Painter.Colorize(TwoRegions(), job, SchemeLibrary.BuiltIn[0], Catalog);

        Assert.Null(paint[0].PaintId);
    }

    [Fact]
    public void Display_vertices_take_the_paint_of_the_nearest_working_vertex()
    {
        var working = new[] { Vector3.Zero, new Vector3(10, 0, 0), new Vector3(0, 10, 0) };

        var map = Painter.MapToWorking(new VertexGrid(working), new[] { new Vector3(9, 1, 0), new Vector3(1, 1, 0), new Vector3(-50, 80, 3) });

        Assert.Equal(new[] { 1, 0, 2 }, map);
    }
}

public sealed class VertexGridTests
{
    [Fact]
    public void Nearest_and_within_match_brute_force()
    {
        var random = new Random(7);
        var points = Enumerable.Range(0, 3000).Select(_ => new Vector3(random.NextSingle() * 50, random.NextSingle() * 20, random.NextSingle() * 5)).ToArray();
        var grid = new VertexGrid(points);

        for (var q = 0; q < 200; q++)
        {
            var p = new Vector3(random.NextSingle() * 70 - 10, random.NextSingle() * 40 - 10, random.NextSingle() * 25 - 10);
            var expected = Enumerable.Range(0, points.Length).MinBy(i => Vector3.DistanceSquared(points[i], p));
            Assert.Equal(Vector3.Distance(points[expected], p), Vector3.Distance(points[grid.Nearest(p)], p), 4);

            var radius = random.NextSingle() * 4;
            var inside = Enumerable.Range(0, points.Length).Where(i => Vector3.DistanceSquared(points[i], p) <= radius * radius).ToHashSet();
            Assert.True(inside.SetEquals(grid.Within(p, radius)));
        }
    }

    [Fact]
    public void A_bounded_search_finds_the_nearest_within_reach_or_nothing()
    {
        var random = new Random(11);
        var points = Enumerable.Range(0, 3000).Select(_ => new Vector3(random.NextSingle() * 50, random.NextSingle() * 20, random.NextSingle() * 5)).ToArray();
        var grid = new VertexGrid(points);

        for (var q = 0; q < 300; q++)
        {
            var p = new Vector3(random.NextSingle() * 70 - 10, random.NextSingle() * 40 - 10, random.NextSingle() * 25 - 10);
            var reach = random.NextSingle() * 3;
            var expected = Enumerable.Range(0, points.Length).MinBy(i => Vector3.DistanceSquared(points[i], p));
            var found = grid.Nearest(p, reach);
            if (Vector3.Distance(points[expected], p) <= reach)
            {
                Assert.Equal(Vector3.Distance(points[expected], p), Vector3.Distance(points[found], p), 4);
            }
            else
            {
                Assert.Equal(-1, found);
            }
        }
    }

    [Fact]
    public void Empty_grid_has_no_nearest() => Assert.Equal(-1, new VertexGrid(Array.Empty<Vector3>()).Nearest(Vector3.Zero));

    [Fact]
    public void Far_and_non_finite_points_are_answered_quickly()
    {
        var random = new Random(3);
        var points = Enumerable.Range(0, 20_000).Select(_ => new Vector3(random.NextSingle() * 30, random.NextSingle() * 30, random.NextSingle() * 30)).ToArray();
        var grid = new VertexGrid(points);
        var far = new Vector3(330, 15, 15);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var nearest = grid.Nearest(far);

        Assert.True(watch.ElapsedMilliseconds < 500, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(points.Min(q => Vector3.Distance(q, far)), Vector3.Distance(points[nearest], far), 3);
        Assert.Equal(-1, grid.Nearest(new Vector3(float.NaN, 0, 0)));
        Assert.Equal(-1, grid.Nearest(new Vector3(float.PositiveInfinity, 0, 0)));
    }
}

public sealed class PaintGuideTests
{
    [Fact]
    public void Guide_lists_scheme_roles_and_hand_picked_paints_with_their_parts()
    {
        var build = new Build { Name = "x" };
        var body = build.Add("body", "body.stl", "Body");
        var arm = build.Add("arm", "arm.stl", "Arm", body);
        arm.Paint = new NodePaint { Regions = { [0] = "citadel/mephiston-red-base" }, Vertices = { [0] = "citadel/white-scar-layer" } };
        var regions = new PartRegions
        {
            VertexCount = 2,
            VertexRegion = new ushort[] { 0, 1 },
            Regions = new List<PaintRegion> { new(RegionRole.Armour, 1, Vector3.Zero, Vector3.UnitZ), new(RegionRole.Trim, 1, Vector3.Zero, Vector3.UnitZ) },
        };
        var scheme = SchemeLibrary.BuiltIn.First(s => s.Id == "ultramarines");

        var guide = PaintGuide.For(build, _ => regions, scheme);

        var armour = guide.Single(e => e.Role == RegionRole.Armour);
        Assert.Equal(new[] { "Body" }, armour.Parts);
        Assert.Equal(new[] { "Arm", "Body" }, guide.Single(e => e.Role == RegionRole.Trim).Parts);
        Assert.Equal(new[] { "Arm" }, guide.Single(e => e.PaintId == "citadel/mephiston-red-base").Parts);
        Assert.Contains(guide, e => e.PaintId == "citadel/white-scar-layer");
        var used = PaintGuide.PaintsUsed(guide);
        Assert.Contains("citadel/macragge-blue-base", used);
        Assert.Equal(used.Count, used.Distinct().Count());
    }
}

public sealed class PaintSafetyTests
{
    [Theory]
    [InlineData("../badge.png")]
    [InlineData("a/badge.png")]
    [InlineData("a\\badge.png")]
    [InlineData("C:badge.png")]
    [InlineData("..")]
    [InlineData("")]
    public void Decal_images_must_be_plain_file_names(string name)
    {
        var paint = new NodePaint { Decals = { new Decal(name, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, 10) } };

        Assert.Throws<FormatException>(paint.Validate);
    }

    [Fact]
    public void Too_much_paint_is_refused()
    {
        var decals = new NodePaint();
        for (var i = 0; i <= NodePaint.MaxDecals; i++)
        {
            decals.Decals.Add(new Decal("a.png", Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, 10));
        }

        Assert.Throws<FormatException>(decals.Validate);
        Assert.Throws<FormatException>(new NodePaint { Regions = { [-1] = "citadel/x" } }.Validate);
        Assert.Throws<FormatException>(new NodePaint { Vertices = { [0] = "bad\nid" } }.Validate);
        new NodePaint { Decals = { new Decal("badge.png", Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, 10) } }.Validate();
    }

    [Fact]
    public void Unit_files_carry_paint_and_reject_bad_paint()
    {
        var build = new Build { Name = "x", SchemeId = "custom/mine" };
        var node = build.Add("k", @"C:\private\body.stl", "body");
        node.Paint = new NodePaint { Auto = false, Regions = { [0] = "custom/blue" } };
        var scheme = SchemeLibrary.BuiltIn[1].CopyAs("custom/mine", "Mine");
        var blue = new Paint { Id = "custom/blue", Brand = "Mine", Name = "Blue", Hex = "#0000FF" };
        var regions = RegionFinder.Find(Shapes.Box(Vector3.Zero, Vector3.One * 10), PartType.Body).WithRole(2, RegionRole.Lens);

        var json = KitbashJson.WriteUnit(build, new Dictionary<string, IReadOnlyList<Socket>>(), scheme, new[] { blue },
            new Dictionary<string, PartRegions> { ["k"] = regions });
        var unit = KitbashJson.ReadUnit(json);

        Assert.Equal("custom/mine", unit.Build.SchemeId);
        Assert.False(unit.Build.Nodes[0].Paint!.Auto);
        Assert.Equal("custom/blue", unit.Build.Nodes[0].Paint!.Regions[0]);
        Assert.Equal("Mine", unit.Scheme!.Name);
        Assert.Equal("#0000FF", unit.Paints.Single().Hex);
        Assert.Equal(RegionRole.Lens, unit.Roles["k"][2]);

        var badPaint = json.Replace("\"#0000FF\"", "\"not a colour\"");
        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(badPaint));
        var builtInSmuggled = json.Replace("\"id\": \"custom/blue\"", "\"id\": \"citadel/macragge-blue-base\"");
        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(builtInSmuggled));
    }
}

public sealed class PaintNullFieldTests
{
    private static string UnitWithPaint(string paintJson) =>
        "{ \"format\": \"grimunit\", \"version\": 1, \"build\": { \"nodes\": [] }, \"sockets\": {}, \"paints\": [" + paintJson + "] }";

    [Fact]
    public void A_paint_without_a_range_is_read_with_an_empty_range_and_searchable()
    {
        var unit = KitbashJson.ReadUnit(UnitWithPaint("{ \"id\": \"custom/a\", \"brand\": \"B\", \"name\": \"Blue\", \"range\": null, \"hex\": \"#0000FF\" }"));

        Assert.Equal(string.Empty, unit.Paints.Single().Range);
        Assert.Empty(PaintCatalog.WithBuiltIn(unit.Paints).Search("zzz-no-match-in-name"));
        // even a paint whose range is null (built by code) does not break searching
        Assert.Empty(new PaintCatalog(new[] { unit.Paints[0] with { Range = null! } }).Search("zzz"));
    }

    [Theory]
    [InlineData("{ \"id\": null, \"brand\": \"B\", \"name\": \"N\", \"hex\": \"#000000\" }")]
    [InlineData("{ \"id\": \"custom/a\", \"brand\": null, \"name\": \"N\", \"hex\": \"#000000\" }")]
    [InlineData("{ \"id\": \"custom/a\", \"brand\": \"B\", \"name\": null, \"hex\": \"#000000\" }")]
    [InlineData("{ \"id\": \"custom/a\", \"brand\": \"B\", \"name\": \"N\", \"hex\": null }")]
    [InlineData("null")]
    public void Paints_with_missing_fields_give_a_format_error_not_a_crash(string paint) =>
        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(UnitWithPaint(paint)));
}

public sealed class PaintStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Regions_schemes_and_paints_round_trip()
    {
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));
        var regions = RegionFinder.Find(Shapes.Box(Vector3.Zero, Vector3.One * 10), PartType.Pauldron).WithRole(1, RegionRole.Icon);

        Assert.Null(store.GetRegions("k"));
        store.SaveRegions("k", "a.stl", regions);
        var back = store.GetRegions("k")!;

        Assert.Equal(regions.VertexRegion, back.VertexRegion);
        Assert.Equal(RegionRole.Icon, back.Regions[1].Role);
        Assert.Equal(regions.Regions.Count, back.Regions.Count);

        var scheme = SchemeLibrary.BuiltIn[2].CopyAs("custom/s", "Mine");
        store.SaveScheme(scheme);
        Assert.Equal("Mine", store.ListSchemes().Single().Name);
        Assert.True(store.DeleteScheme("custom/s"));
        Assert.Empty(store.ListSchemes());

        store.SavePaint(new Paint { Id = "custom/p", Brand = "Mine", Name = "P", Hex = "#ABCDEF" });
        Assert.Equal("#ABCDEF", store.ListPaints().Single().Hex);
        Assert.Throws<ArgumentException>(() => store.SavePaint(new Paint { Id = "citadel/x", Brand = "C", Name = "X", Hex = "#000000" }));
        Assert.True(store.DeletePaint("custom/p"));
    }

    [Fact]
    public void A_version_1_database_is_upgraded_in_place()
    {
        var path = Path.Combine(_folder.Path, "old.db");
        using (var old = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            old.Open();
            using var command = old.CreateCommand();
            command.CommandText = """
                CREATE TABLE part_sockets (part_key TEXT PRIMARY KEY, last_path TEXT NOT NULL, sockets TEXT NOT NULL, modified TEXT NOT NULL);
                CREATE TABLE builds (id TEXT PRIMARY KEY, name TEXT NOT NULL, model_id TEXT, is_preset INTEGER NOT NULL DEFAULT 0,
                    part_count INTEGER NOT NULL, modified TEXT NOT NULL, body TEXT NOT NULL);
                INSERT INTO part_sockets VALUES ('k', 'a.stl', '[]', '2026-01-01T00:00:00Z');
                PRAGMA user_version = 1;
                """;
            command.ExecuteNonQuery();
        }

        using var store = new KitbashStore(path);

        Assert.NotNull(store.GetSockets("k"));
        Assert.Empty(store.ListSchemes());
        Assert.Null(store.GetRegions("k"));
    }

    [Fact]
    public void Broken_rows_are_skipped_not_fatal()
    {
        var path = Path.Combine(_folder.Path, "kitbash.db");
        using (var store = new KitbashStore(path))
        {
            store.SaveRegions("k", "a.stl", RegionFinder.Find(Shapes.Box(Vector3.Zero, Vector3.One), PartType.Body));
            store.SaveScheme(SchemeLibrary.BuiltIn[1].CopyAs("custom/ok", "Ok"));
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var command = raw.CreateCommand();
            command.CommandText = """
                UPDATE part_regions SET body = '{"vertexCount": 8, "vertexRegion": "AAAA", "regions": []}';
                INSERT INTO paint_schemes VALUES ('custom/bad', '{"id": "", "name": ""}', '2026');
                """;
            command.ExecuteNonQuery();
        }

        using var reopened = new KitbashStore(path);

        Assert.Null(reopened.GetRegions("k"));
        Assert.Equal("Ok", reopened.ListSchemes().Single().Name);
    }
}
