using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Collection;
using GrimPlanner.Core.Export;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Painting;

namespace GrimPlanner.Core.Tests;

public sealed class SimplePdfTests
{
    [Fact]
    public void A_pdf_has_a_consistent_cross_reference_table()
    {
        var lines = Enumerable.Range(0, 150).Select(i => new PdfLine($"Line {i} (with brackets) and a backslash \\ and ő")).ToList();

        var pdf = SimplePdf.Write("Strike Force", lines);
        var text = Encoding.Latin1.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        var startxref = int.Parse(Regex.Match(text, @"startxref\n(\d+)").Groups[1].Value);
        Assert.StartsWith("xref", text[startxref..]);
        var offsets = Regex.Matches(text[startxref..], @"(\d{10}) 00000 n").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        for (var i = 0; i < offsets.Count; i++)
        {
            Assert.StartsWith($"{i + 1} 0 obj", text[offsets[i]..]);
        }
        Assert.True(Regex.Matches(text, "/Type /Page ").Count >= 3, "150 lines need several pages");

        var longWord = Encoding.Latin1.GetString(SimplePdf.Write("x", new[] { new PdfLine(new string('W', 2000) + "\ttab") }));
        Assert.DoesNotContain(new string('W', 200), longWord); // cut into pieces that fit the line
        Assert.Contains(" tab", longWord);
        Assert.Contains("\u0080", Encoding.Latin1.GetString(SimplePdf.Write("€", Array.Empty<PdfLine>())));
        Assert.Contains(@"\(with brackets\)", text);
        Assert.Contains("and ö", text); // ő is not in WinAnsi: its closest letter
    }
}

public sealed class CollectionTests
{
    [Fact]
    public void Progress_follows_the_unit_then_its_model_and_says_what_is_next()
    {
        var list = new ArmyList();
        var none = new ListUnit { DatasheetId = "a", Name = "No model" };
        var printed = new ListUnit { DatasheetId = "b", Name = "Printed", ModelId = "m1" };
        var own = new ListUnit { DatasheetId = "c", Name = "Own status", ModelId = "m1", Status = CollectionStatus.Painted };
        var untracked = new ListUnit { DatasheetId = "d", Name = "Untracked model", ModelId = "m2" };
        list.Units.AddRange(new[] { none, printed, own, untracked });

        var progress = ArmyProgress.For(list, id => id == "m1" ? CollectionStatus.Printed : null);

        Assert.Equal(new string?[] { "model", "build", null, "print" }, progress.Select(p => p.Next));
        Assert.Equal((1, 4), ArmyProgress.Summary(progress));
    }

    [Fact]
    public void A_unit_with_only_a_build_follows_the_model_the_build_came_from()
    {
        var list = new ArmyList();
        var build = Guid.NewGuid();
        list.Units.Add(new ListUnit { DatasheetId = "a", Name = "Built", BuildId = build });

        var progress = ArmyProgress.For(list, id => id == "m1" ? CollectionStatus.Built : null, b => b == build ? "m1" : null);

        Assert.Equal("paint", progress.Single().Next);
    }

    [Fact]
    public void The_shopping_list_skips_owned_paints_and_keeps_unknown_ones()
    {
        var catalog = PaintCatalog.WithBuiltIn();
        var needed = new[] { "citadel/macragge-blue-base", "citadel/nuln-oil-shade", "citadel/macragge-blue-base", "custom/gone" };

        var items = ShoppingList.For(needed, new HashSet<string> { "citadel/nuln-oil-shade" }, catalog);

        Assert.Equal(new[] { "citadel/macragge-blue-base", "custom/gone" }, items.Select(i => i.PaintId));
        Assert.Null(items[1].Paint);
    }

    [Fact]
    public void Stand_in_regions_give_a_part_its_main_role_in_a_guide()
    {
        var build = new Build { Name = "x" };
        build.Add("k", "body.stl", "Body");

        var guide = PaintGuide.For(build, _ => PartRegions.Single(RegionRole.Armour), SchemeLibrary.BuiltIn.First(s => s.Id == "ultramarines"));

        Assert.Contains("citadel/macragge-blue-base", PaintGuide.PaintsUsed(guide));
    }
}

public sealed class ListExportTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private (ArmyList List, ArmyData Data, ListReport Report) Sample()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList { Name = "Strike Force", CatalogueId = data.CatalogueId, CatalogueName = data.CatalogueName, SystemName = data.SystemName, PointsLimit = 150 };
        var squad = list.Add(data.Find(GameData.SquadId)!);
        squad.Models = 10;
        squad.Wargear[GameData.SergeantGroup] = GameData.FistOption;
        squad.Notes = "Painted in Raven Guard colours";
        list.Add(data.Find(GameData.HeroId)!);
        return (list, data, ArmyCheck.Check(list, data));
    }

    [Fact]
    public void The_text_list_has_points_units_wargear_notes_and_warnings()
    {
        var (list, data, report) = Sample();

        var text = ListExport.Text(list.Name, ListExport.Lines(list, data, report, w => w.Code));

        Assert.Contains("290 / 150 pts", text);
        Assert.Contains("Test Squad ×10  [210 pts]", text);
        Assert.Contains("  Test Sergeant: Power Fist", text);
        Assert.Contains("  Painted in Raven Guard colours", text);
        Assert.Contains("! over_limit", text);
    }

    [Fact]
    public void The_roster_carries_the_data_ids_and_the_points()
    {
        var (list, data, report) = Sample();

        var xml = XDocument.Parse(ListExport.Roster(list, data, report));
        XNamespace ns = "http://www.battlescribe.net/schema/rosterSchema";
        var force = xml.Root!.Element(ns + "forces")!.Element(ns + "force")!;
        var units = force.Element(ns + "selections")!.Elements(ns + "selection").ToList();

        Assert.Equal(GameData.SystemId, (string?)xml.Root.Attribute("gameSystemId"));
        Assert.Equal("f-1", (string?)force.Attribute("entryId"));
        Assert.Equal(GameData.ArmyId, (string?)force.Attribute("catalogueId"));
        Assert.Equal("l-squad::e-squad", (string?)units[0].Attribute("entryId"));
        Assert.Equal("290.0", (string?)xml.Root.Element(ns + "costs")!.Element(ns + "cost")!.Attribute("value"));
        var children = units[0].Element(ns + "selections")!.Elements(ns + "selection").ToList();
        var models = children.Where(s => (string?)s.Attribute("type") == "model").ToList();
        Assert.Equal(10, models.Sum(s => (int)s.Attribute("number")!));
        Assert.Equal(new[] { "m-sarge", "m-trooper" }, models.Select(s => (string?)s.Attribute("entryId")).OrderBy(id => id));
        var fist = children.Single(s => (string?)s.Attribute("type") == "upgrade" && (string?)s.Attribute("name") == "Power Fist");
        Assert.Equal(GameData.FistOption, (string?)fist.Attribute("entryId"));
        Assert.Equal(GameData.SergeantGroup, (string?)fist.Attribute("entryGroupId"));
        // costs are per selection: unit 200 + fist 10 add up to the roster's 210 for this unit
        Assert.Equal("200.0", (string?)units[0].Element(ns + "costs")!.Element(ns + "cost")!.Attribute("value"));
        var allCosts = xml.Root.Element(ns + "forces")!.Descendants(ns + "cost").Sum(c => double.Parse((string)c.Attribute("value")!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(290.0, allCosts);
    }

    [Fact]
    public void Rosz_is_a_zip_with_one_roster_and_pdf_starts_like_a_pdf()
    {
        var (list, data, report) = Sample();

        using var zip = new ZipArchive(new MemoryStream(ListExport.Rosz(list, data, report)));
        var pdf = ListExport.Pdf(list.Name, ListExport.Lines(list, data, report));

        Assert.Equal("Strike Force.ros", zip.Entries.Single().Name);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal("army", ListExport.SafeFileName("   "));
        Assert.Equal("a_b", ListExport.SafeFileName("a/b"));
        Assert.Equal("_x", ListExport.SafeFileName("..\\x"));
    }
}

public sealed class CollectionStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Statuses_and_owned_paints_round_trip()
    {
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));

        store.SetModelStatus("m1", CollectionStatus.Built);
        store.SetModelStatus("m2", CollectionStatus.Painted);
        store.SetModelStatus("m2", null);
        store.SetOwned("citadel/macragge-blue-base", true);
        store.SetOwned("citadel/macragge-blue-base", true);
        store.SetOwned("citadel/nuln-oil-shade", true);
        store.SetOwned("citadel/nuln-oil-shade", false);

        Assert.Equal(new Dictionary<string, CollectionStatus> { ["m1"] = CollectionStatus.Built }, store.ModelStatuses());
        Assert.Equal(new[] { "citadel/macragge-blue-base" }, store.OwnedPaints());
    }

    [Fact]
    public void A_version_3_database_gains_the_collection_tables_and_bad_statuses_are_skipped()
    {
        var path = Path.Combine(_folder.Path, "v3.db");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE part_sockets (part_key TEXT PRIMARY KEY, last_path TEXT NOT NULL, sockets TEXT NOT NULL, modified TEXT NOT NULL);
                CREATE TABLE army_lists (id TEXT PRIMARY KEY, name TEXT NOT NULL, catalogue TEXT NOT NULL, unit_count INTEGER NOT NULL, modified TEXT NOT NULL, body TEXT NOT NULL);
                INSERT INTO army_lists VALUES ('00000000-0000-0000-0000-000000000001', 'Old', 'X', 0, '2026-01-01T00:00:00Z', '{"name":"Old"}');
                PRAGMA user_version = 3;
                """;
            command.ExecuteNonQuery();
        }

        using (var store = new KitbashStore(path))
        {
            Assert.Equal("Old", store.ListArmyLists().Single().Name);
            store.SetModelStatus("m", CollectionStatus.Printed);
        }
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO collection_status VALUES ('bad', 'Shiny', '2026');";
            command.ExecuteNonQuery();
        }
        using var reopened = new KitbashStore(path);

        Assert.Equal(CollectionStatus.Printed, reopened.ModelStatuses().Single().Value);
    }

    [Fact]
    public void An_unknown_status_number_reads_as_no_status()
    {
        var path = Path.Combine(_folder.Path, "kitbash.db");
        var id = Guid.NewGuid();
        using (new KitbashStore(path))
        {
        }
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $$"""INSERT INTO army_lists VALUES ('{{id}}', 'x', 'X', 1, '2026-01-01T00:00:00Z', '{"name":"x","units":[{"datasheetId":"d","status":99}]}');""";
            command.ExecuteNonQuery();
        }

        using var store = new KitbashStore(path);

        Assert.Null(store.GetArmyList(id)!.Units.Single().Status);
    }

    [Fact]
    public void A_unit_status_survives_a_save()
    {
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));
        var list = new ArmyList { Name = "x" };
        list.Units.Add(new ListUnit { DatasheetId = "d", Name = "U", Status = CollectionStatus.Built });

        store.SaveArmyList(list);

        Assert.Equal(CollectionStatus.Built, store.GetArmyList(list.Id)!.Units.Single().Status);
    }
}
