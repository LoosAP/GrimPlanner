using System.IO.Compression;
using System.Text;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Tests;

/// <summary>A tiny game system in BattleScribe's format, shaped like the real data (written for these tests).</summary>
internal static class GameData
{
    public const string SystemId = "sys-1";
    public const string ArmyId = "cat-army";
    public const string LibraryId = "cat-lib";
    public const string SquadId = "e-squad";
    public const string HeroId = "e-hero";
    public const string LocalId = "e-local";
    public const string RifleOption = "o-rifle";
    public const string FistOption = "o-fist";
    public const string SergeantGroup = "g-sarge";

    public const string System = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gameSystem xmlns="http://www.battlescribe.net/schema/gameSystemSchema" id="sys-1" name="Test Game" revision="3">
          <costTypes><costType id="pts-id" name="pts"/><costType id="other" name="Other Points"/></costTypes>
          <forceEntries>
            <forceEntry id="f-1" name="Army Roster">
              <constraints><constraint id="c-pts" field="pts-id" scope="parent" type="max" value="1500"/></constraints>
            </forceEntry>
          </forceEntries>
          <sharedSelectionEntries>
            <selectionEntry id="w-rifle" name="Bolt Rifle" type="upgrade">
              <profiles>
                <profile id="p-rifle" name="Bolt Rifle" typeName="Ranged Weapons">
                  <characteristics><characteristic name="Range">24"</characteristic><characteristic name="A">2</characteristic></characteristics>
                </profile>
              </profiles>
            </selectionEntry>
            <selectionEntry id="w-fist" name="Power Fist" type="upgrade">
              <profiles>
                <profile id="p-fist" name="Power Fist" typeName="Melee Weapons">
                  <characteristics><characteristic name="Range">Melee</characteristic><characteristic name="A">3</characteristic></characteristics>
                </profile>
              </profiles>
            </selectionEntry>
          </sharedSelectionEntries>
        </gameSystem>
        """;

    public const string Library = """
        <?xml version="1.0" encoding="UTF-8"?>
        <catalogue xmlns="http://www.battlescribe.net/schema/catalogueSchema" id="cat-lib" name="Test Library" library="true" gameSystemId="sys-1" revision="2">
          <entryLinks>
            <entryLink id="l-squad" name="Test Squad" targetId="e-squad" type="selectionEntry"/>
            <entryLink id="l-hero" name="Test Hero" targetId="e-hero" type="selectionEntry"/>
            <entryLink id="l-hidden" name="Secret" targetId="e-local" type="selectionEntry" hidden="true"/>
          </entryLinks>
          <sharedSelectionEntries>
            <selectionEntry id="e-squad" name="Test Squad" type="unit">
              <modifiers>
                <modifier field="pts-id" type="set" value="200">
                  <conditions><condition childId="model" field="selections" scope="e-squad" type="atLeast" value="10"/></conditions>
                </modifier>
              </modifiers>
              <constraints><constraint id="c-3" field="selections" scope="force" type="max" value="3"/></constraints>
              <profiles>
                <profile id="p-sq-ab" name="Steady Aim" typeName="Abilities"><characteristics><characteristic name="Description">Re-roll ones.</characteristic></characteristics></profile>
              </profiles>
              <categoryLinks><categoryLink id="cl-1" name="Battleline" targetId="cat-battleline"/></categoryLinks>
              <selectionEntryGroups>
                <selectionEntryGroup id="g-models" name="Models">
                  <constraints>
                    <constraint id="c-min" field="selections" scope="parent" type="min" value="5"/>
                    <constraint id="c-max" field="selections" scope="parent" type="max" value="10"/>
                  </constraints>
                  <selectionEntries>
                    <selectionEntry id="m-sarge" name="Test Sergeant" type="model">
                      <constraints>
                        <constraint id="c-s1" field="selections" scope="parent" type="min" value="1"/>
                        <constraint id="c-s2" field="selections" scope="parent" type="max" value="1"/>
                      </constraints>
                      <profiles>
                        <profile id="p-sarge" name="Test Sergeant" typeName="Unit"><characteristics><characteristic name="M">6"</characteristic><characteristic name="T">4</characteristic></characteristics></profile>
                      </profiles>
                      <selectionEntryGroups>
                        <selectionEntryGroup id="g-sarge" name="Wargear 1" defaultSelectionEntryId="o-rifle">
                          <constraints>
                            <constraint id="c-w1" field="selections" scope="parent" type="min" value="1"/>
                            <constraint id="c-w2" field="selections" scope="parent" type="max" value="1"/>
                          </constraints>
                          <selectionEntries>
                            <selectionEntry id="o-rifle" name="Bolt Rifle" type="upgrade">
                              <entryLinks><entryLink id="lw-1" name="Bolt Rifle" targetId="w-rifle" type="selectionEntry"/></entryLinks>
                              <costs><cost name="pts" typeId="pts-id" value="0"/></costs>
                            </selectionEntry>
                            <selectionEntry id="o-fist" name="Power Fist" type="upgrade">
                              <entryLinks><entryLink id="lw-2" name="Power Fist" targetId="w-fist" type="selectionEntry"/></entryLinks>
                              <costs><cost name="pts" typeId="pts-id" value="10"/></costs>
                            </selectionEntry>
                          </selectionEntries>
                        </selectionEntryGroup>
                      </selectionEntryGroups>
                    </selectionEntry>
                    <selectionEntry id="m-trooper" name="Test Trooper" type="model">
                      <constraints>
                        <constraint id="c-t1" field="selections" scope="parent" type="min" value="4"/>
                        <constraint id="c-t2" field="selections" scope="parent" type="max" value="9"/>
                      </constraints>
                    </selectionEntry>
                  </selectionEntries>
                </selectionEntryGroup>
              </selectionEntryGroups>
              <entryLinks><entryLink id="l-enh-squad" name="Enhancements" targetId="g-enh" type="selectionEntryGroup"/></entryLinks>
              <costs><cost name="pts" typeId="pts-id" value="100"/></costs>
            </selectionEntry>
            <selectionEntry id="e-hero" name="Test Hero" type="model">
              <constraints><constraint id="c-h" field="selections" scope="roster" type="max" value="1"/></constraints>
              <categoryLinks><categoryLink id="cl-2" name="Character" targetId="cat-character"/></categoryLinks>
              <entryLinks><entryLink id="l-enh-hero" name="Enhancements" targetId="g-enh" type="selectionEntryGroup"/></entryLinks>
              <costs><cost name="pts" typeId="pts-id" value="80"/></costs>
            </selectionEntry>
          </sharedSelectionEntries>
          <sharedSelectionEntryGroups>
            <selectionEntryGroup id="g-enh" name="Enhancements">
              <selectionEntries>
                <selectionEntry id="o-relic" name="Shiny Relic" type="upgrade">
                  <modifiers>
                    <modifier field="hidden" type="set" value="true">
                      <conditionGroups>
                        <conditionGroup type="and">
                          <conditions><condition childId="cat-character" field="selections" scope="ancestor" type="notInstanceOf" value="1"/></conditions>
                        </conditionGroup>
                      </conditionGroups>
                    </modifier>
                  </modifiers>
                  <costs><cost name="pts" typeId="pts-id" value="25"/></costs>
                </selectionEntry>
              </selectionEntries>
            </selectionEntryGroup>
          </sharedSelectionEntryGroups>
        </catalogue>
        """;

    public const string Army = """
        <?xml version="1.0" encoding="UTF-8"?>
        <catalogue xmlns="http://www.battlescribe.net/schema/catalogueSchema" id="cat-army" name="Test Army" library="false" gameSystemId="sys-1" revision="5">
          <catalogueLinks><catalogueLink id="cl-lib" name="Test Library" targetId="cat-lib" type="catalogue" importRootEntries="true"/></catalogueLinks>
          <selectionEntries>
            <selectionEntry id="e-local" name="Local Unit" type="unit">
              <costs><cost name="pts" typeId="pts-id" value="50"/></costs>
            </selectionEntry>
          </selectionEntries>
        </catalogue>
        """;

    /// <summary>Writes the three files (the army catalogue zipped as .catz) and returns the folder.</summary>
    public static string Write(TempFolder folder)
    {
        var dir = Path.Combine(folder.Path, "data");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Test Game.gst"), System);
        File.WriteAllText(Path.Combine(dir, "Test Library.cat"), Library);
        using (var zip = ZipFile.Open(Path.Combine(dir, "Test Army.catz"), ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("Test Army.cat").Open(), new UTF8Encoding(false));
            writer.Write(Army);
        }
        return dir;
    }

    public static ArmyData Resolve(TempFolder folder) => CatalogueResolver.Resolve(GameDataFiles.Scan(Write(folder)), ArmyId);
}

public sealed class GameDataTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Headers_tell_systems_catalogues_and_libraries_apart_also_when_zipped()
    {
        var files = GameDataFiles.Scan(GameData.Write(_folder));

        Assert.Equal(3, files.Count);
        Assert.Single(files, f => f.IsGameSystem && f.Id == GameData.SystemId);
        Assert.Single(files, f => f.IsLibrary && f.Id == GameData.LibraryId);
        var army = files.Single(f => f.Id == GameData.ArmyId);
        Assert.False(army.IsLibrary);
        Assert.Equal("Test Army", army.Name);
        Assert.Equal(5, army.Revision);
    }

    [Fact]
    public void Units_come_from_the_catalogue_and_the_libraries_it_imports()
    {
        var data = GameData.Resolve(_folder);

        Assert.Equal(new[] { "Local Unit", "Test Hero", "Test Squad" }, data.Datasheets.Select(d => d.Name));
        Assert.Equal(1500, data.DefaultPointsLimit);
        Assert.Equal("Test Game", data.SystemName);
    }

    [Fact]
    public void A_squad_reads_its_points_sizes_wargear_profiles_and_limits()
    {
        var squad = GameData.Resolve(_folder).Find(GameData.SquadId)!;

        Assert.Equal("l-squad", squad.LinkId);
        Assert.Equal(100, squad.BasePoints);
        Assert.Equal(new[] { (10, 200) }, squad.PointSteps);
        Assert.Equal((5, 10), (squad.MinModels, squad.MaxModels));
        Assert.Equal(new[] { 5, 10 }, squad.Sizes);
        Assert.Equal(100, squad.PointsFor(5));
        Assert.Equal(200, squad.PointsFor(10));
        Assert.Contains("Battleline", squad.Categories);
        Assert.Equal(new[] { "Test Sergeant" }, squad.Stats.Select(s => s.Name));
        Assert.Equal(new[] { "Bolt Rifle", "Power Fist" }, squad.Weapons.Select(w => w.Name).OrderBy(n => n));
        Assert.Equal("Re-roll ones.", squad.Abilities.Single().Text);
        Assert.Equal(new UnitLimit("force", "max", 3), squad.Limits.Single());
        var group = squad.Wargear.Single(g => g.Id == GameData.SergeantGroup);
        Assert.Equal("Test Sergeant", group.Owner);
        Assert.Equal(GameData.RifleOption, group.DefaultOptionId);
        Assert.Equal(10, group.Options.Single(o => o.Id == GameData.FistOption).Points);
    }

    [Fact]
    public void Enhancements_hidden_for_non_characters_are_left_out()
    {
        var data = GameData.Resolve(_folder);

        Assert.DoesNotContain(data.Find(GameData.SquadId)!.Wargear, g => g.Name == "Enhancements");
        Assert.Equal(25, data.Find(GameData.HeroId)!.Wargear.Single(g => g.Name == "Enhancements").Options.Single().Points);
        Assert.Equal(new UnitLimit("roster", "max", 1), data.Find(GameData.HeroId)!.Limits.Single());
    }

    [Fact]
    public void Dtds_and_unknown_files_are_refused()
    {
        var dir = Path.Combine(_folder.Path, "bad");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "bomb.gst"), "<?xml version=\"1.0\"?><!DOCTYPE g [<!ENTITY a \"aaaa\">]><gameSystem id=\"x\">&a;</gameSystem>");
        File.WriteAllText(Path.Combine(dir, "other.cat"), "<?xml version=\"1.0\"?><roster id=\"r\"/>");

        Assert.Empty(GameDataFiles.Scan(dir));
        Assert.ThrowsAny<Exception>(() => GameDataFiles.Load(Path.Combine(dir, "bomb.gst")));
    }

    [Fact]
    public void Zip_import_takes_data_files_by_bare_name_and_replaces_the_old_set()
    {
        var target = Path.Combine(_folder.Path, "gamedata", "source");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "old.cat"), "old");
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "../../evil/Test Game.gst", GameData.System);
            Add(archive, "nested/Test Library.cat", GameData.Library);
            Add(archive, "readme.txt", "not data");
        }
        zip.Position = 0;

        var count = GameDataImport.FromZip(zip, target);

        Assert.Equal(2, count);
        Assert.Equal(new[] { "Test Game.gst", "Test Library.cat" }, Directory.GetFiles(target).Select(Path.GetFileName).OrderBy(n => n));
        Assert.False(Directory.Exists(Path.Combine(_folder.Path, "evil")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(_folder.Path, "gamedata")).Where(d => d != target));
    }

    [Fact]
    public void A_zip_without_data_keeps_the_old_files()
    {
        var target = Path.Combine(_folder.Path, "gamedata", "source");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.cat"), "keep");
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "readme.txt", "nothing here");
        }
        zip.Position = 0;

        Assert.Throws<FormatException>(() => GameDataImport.FromZip(zip, target));
        Assert.True(File.Exists(Path.Combine(target, "keep.cat")));
    }

    [Fact]
    public void Folder_import_copies_only_data_files()
    {
        var source = GameData.Write(_folder);
        File.WriteAllText(Path.Combine(source, "notes.txt"), "x");
        var target = Path.Combine(_folder.Path, "gamedata", "local");

        Assert.Equal(3, GameDataImport.FromFolder(source, target));
        Assert.Equal(3, GameDataFiles.Scan(target).Count);
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}

/// <summary>Resolver cases from the real data's shapes, and hostile catalogues.</summary>
public sealed class ResolverCaseTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private const string System = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gameSystem xmlns="http://www.battlescribe.net/schema/gameSystemSchema" id="sys" name="Game" revision="1">
          <costTypes><costType id="pts" name="pts"/></costTypes>
        </gameSystem>
        """;

    private static string Catalogue(string id, string body, string links = "") => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <catalogue xmlns="http://www.battlescribe.net/schema/catalogueSchema" id="{id}" name="{id}" gameSystemId="sys" revision="1">
          {links}
          {body}
        </catalogue>
        """;

    private static string Models(int min, int max) => $"""
        <selectionEntries>
          <selectionEntry id="m-{min}-{max}" name="Trooper" type="model">
            <constraints><constraint id="a" field="selections" scope="parent" type="min" value="{min}"/><constraint id="b" field="selections" scope="parent" type="max" value="{max}"/></constraints>
          </selectionEntry>
        </selectionEntries>
        """;

    private ArmyData Resolve(string catalogueId, params (string Name, string Xml)[] files)
    {
        var dir = Path.Combine(_folder.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        foreach (var (name, xml) in files)
        {
            File.WriteAllText(Path.Combine(dir, name), xml);
        }
        return CatalogueResolver.Resolve(GameDataFiles.Scan(dir), catalogueId);
    }

    [Fact]
    public void A_price_step_one_above_the_smallest_size_stands_for_the_top_size()
    {
        // "more than 10 models costs 190": the real choice is 10 or 20 (Necron Warriors)
        var unit = $"""
            <selectionEntries><selectionEntry id="u" name="Warriors" type="unit">
              <modifiers><modifier field="pts" type="set" value="190"><conditions><condition childId="model" field="selections" scope="u" type="atLeast" value="11"/></conditions></modifier></modifiers>
              {Models(10, 20)}
              <costs><cost name="pts" typeId="pts" value="85"/></costs>
            </selectionEntry></selectionEntries>
            """;
        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))).Datasheets.Single();

        Assert.Equal(new[] { 10, 20 }, sheet.Sizes);
        Assert.Equal(85, sheet.PointsFor(10));
        Assert.Equal(190, sheet.PointsFor(20));
    }

    [Fact]
    public void Allied_units_cost_what_the_army_catalogue_says()
    {
        var library = Catalogue("lib", """
            <entryLinks><entryLink id="l" name="Agent" targetId="agent" type="selectionEntry"/></entryLinks>
            <sharedSelectionEntries><selectionEntry id="agent" name="Agent" type="model">
              <modifiers><modifier field="pts" type="set" value="110">
                <conditionGroups><conditionGroup type="or"><conditions>
                  <condition childId="sisters" field="selections" scope="primary-catalogue" type="instanceOf" value="1"/>
                </conditions></conditionGroup></conditionGroups>
              </modifier></modifiers>
              <costs><cost name="pts" typeId="pts" value="75"/></costs>
            </selectionEntry></sharedSelectionEntries>
            """);
        var link = """<catalogueLinks><catalogueLink id="cl" name="lib" targetId="lib" type="catalogue" importRootEntries="true"/></catalogueLinks>""";

        var sisters = Resolve("sisters", ("g.gst", System), ("lib.cat", library), ("s.cat", Catalogue("sisters", "", link)));
        var guard = Resolve("guard", ("g.gst", System), ("lib.cat", library), ("a.cat", Catalogue("guard", "", link)));

        Assert.Equal(110, sisters.Datasheets.Single().PointsFor(1));
        Assert.Equal(75, guard.Datasheets.Single().PointsFor(1));
    }

    [Fact]
    public void Hidden_wargear_is_not_offered_and_the_model_group_caps_the_size()
    {
        var unit = """
            <selectionEntries><selectionEntry id="u" name="Squad" type="unit">
              <selectionEntryGroups>
                <selectionEntryGroup id="g-models" name="Models">
                  <constraints><constraint id="x" field="selections" scope="parent" type="max" value="10"/></constraints>
                  <selectionEntries>
                    <selectionEntry id="sarge" name="Sergeant" type="model"><constraints><constraint id="a" field="selections" scope="parent" type="min" value="1"/><constraint id="b" field="selections" scope="parent" type="max" value="1"/></constraints></selectionEntry>
                    <selectionEntry id="troop" name="Trooper" type="model"><constraints><constraint id="c" field="selections" scope="parent" type="min" value="4"/><constraint id="d" field="selections" scope="parent" type="max" value="12"/></constraints></selectionEntry>
                  </selectionEntries>
                </selectionEntryGroup>
                <selectionEntryGroup id="g-gear" name="Wargear">
                  <selectionEntries>
                    <selectionEntry id="shown" name="Rifle" type="upgrade"/>
                    <selectionEntry id="secret" name="Singularity Matrix" type="upgrade" hidden="true"/>
                  </selectionEntries>
                </selectionEntryGroup>
              </selectionEntryGroups>
              <costs><cost name="pts" typeId="pts" value="70"/></costs>
            </selectionEntry></selectionEntries>
            """;
        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))).Datasheets.Single();

        Assert.Equal((5, 10), (sheet.MinModels, sheet.MaxModels));
        Assert.Equal(new[] { "Rifle" }, sheet.Wargear.Single().Options.Select(o => o.Name));
    }

    [Fact]
    public void Per_model_increments_price_every_size()
    {
        var unit = $"""
            <selectionEntries><selectionEntry id="u" name="Horde" type="unit">
              <modifiers><modifier field="pts" type="increment" value="10">
                <repeats><repeat field="selections" scope="u" childId="model" value="1" repeats="1"/></repeats>
                <conditions><condition childId="model" field="selections" scope="u" type="greaterThan" value="5"/></conditions>
              </modifier></modifiers>
              {Models(5, 8)}
              <costs><cost name="pts" typeId="pts" value="50"/></costs>
            </selectionEntry></selectionEntries>
            """;
        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))).Datasheets.Single();

        Assert.Equal(50, sheet.PointsFor(5));
        Assert.Equal(110, sheet.PointsFor(6)); // 50 + 10 x 6 models once more than five
        Assert.Contains(8, sheet.Sizes);
    }

    [Fact]
    public void Deeply_nested_files_are_refused_not_a_crash()
    {
        var deep = new global::System.Text.StringBuilder();
        for (var i = 0; i < 5000; i++)
        {
            deep.Append("<conditionGroup type=\"and\"><conditionGroups>");
        }
        for (var i = 0; i < 5000; i++)
        {
            deep.Append("</conditionGroups></conditionGroup>");
        }
        var unit = $"""<selectionEntries><selectionEntry id="u" name="U" type="unit"><modifiers><modifier field="hidden" type="set" value="true"><conditionGroups>{deep}</conditionGroups></modifier></modifiers></selectionEntry></selectionEntries>""";

        Assert.Throws<FormatException>(() => Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))));
    }

    [Fact]
    public void Shared_groups_linked_many_times_are_walked_once()
    {
        // 4 links per level, 12 levels: walked on every path this is 4^12 visits
        var groups = new global::System.Text.StringBuilder();
        for (var level = 0; level < 12; level++)
        {
            var links = level == 11 ? "" : string.Concat(Enumerable.Range(0, 4).Select(i => $"""<entryLink id="l{level}-{i}" name="x" targetId="g{level + 1}" type="selectionEntryGroup"/>"""));
            groups.Append($"""<selectionEntryGroup id="g{level}" name="G{level}"><selectionEntries><selectionEntry id="o{level}" name="Opt {level}" type="upgrade"/></selectionEntries><entryLinks>{links}</entryLinks></selectionEntryGroup>""");
        }
        var body = $"""
            <selectionEntries><selectionEntry id="u" name="U" type="unit"><entryLinks><entryLink id="root" name="x" targetId="g0" type="selectionEntryGroup"/></entryLinks></selectionEntry></selectionEntries>
            <sharedSelectionEntryGroups>{groups}</sharedSelectionEntryGroups>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))).Datasheets.Single();

        Assert.True(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
        // one group per link (two links to one group can be two real choices), so linear in the links, not their paths
        Assert.True(sheet.Wargear.Count <= 1 + 4 * 11, $"{sheet.Wargear.Count} groups");
    }

    [Fact]
    public void Many_units_linking_one_huge_shared_group_are_refused_quickly()
    {
        // 400 units, each with three links to one shared group of 10,000 models: every unit walks the
        // group up to its own visit limit, 8 million steps in all (10 to 20 s before the walk counted them)
        const string min1 = "<constraints><constraint id=\"m\" field=\"selections\" scope=\"parent\" value=\"1\" type=\"min\"/></constraints>";
        var units = string.Concat(Enumerable.Range(0, 400).Select(u =>
            $"<selectionEntry id=\"u{u}\" name=\"U{u}\" type=\"unit\"><entryLinks>"
            + string.Concat(Enumerable.Range(0, 3).Select(j => $"<entryLink id=\"l{u}-{j}\" name=\"G\" targetId=\"big\" type=\"selectionEntryGroup\">{min1}</entryLink>"))
            + "</entryLinks></selectionEntry>"));
        var models = string.Concat(Enumerable.Range(0, 10_000).Select(o => $"<selectionEntry id=\"m{o}\" name=\"M\" type=\"model\"/>"));
        var body = $"""
            <selectionEntries>{units}</selectionEntries>
            <sharedSelectionEntryGroups><selectionEntryGroup id="big" name="Big"><selectionEntries>{models}</selectionEntries></selectionEntryGroup></sharedSelectionEntryGroups>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        var refusal = Assert.Throws<FormatException>(() => Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))));
        Assert.Contains("too complex", refusal.Message); // refused by the walk's allowance, not walked to the end
        // the refusal comes once the walk's whole allowance is spent (2.5 million steps): about 3 s in a
        // Debug build on an idle machine, under the 5 s meant here, but more while other test classes run
        // alongside; the bound only catches a hang
        Assert.True(watch.ElapsedMilliseconds < 30_000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_shared_group_linked_from_two_models_is_offered_to_both()
    {
        var body = """
            <selectionEntries><selectionEntry id="u" name="Squad" type="unit">
              <selectionEntries>
                <selectionEntry id="sarge" name="Sergeant" type="model">
                  <constraints><constraint id="a" field="selections" scope="parent" type="min" value="1"/><constraint id="b" field="selections" scope="parent" type="max" value="1"/></constraints>
                  <entryLinks><entryLink id="l1" name="Pistol" targetId="pistols" type="selectionEntryGroup"/></entryLinks>
                </selectionEntry>
                <selectionEntry id="trooper" name="Legionary" type="model">
                  <constraints><constraint id="c" field="selections" scope="parent" type="min" value="4"/><constraint id="d" field="selections" scope="parent" type="max" value="9"/></constraints>
                  <entryLinks><entryLink id="l2" name="Pistol" targetId="pistols" type="selectionEntryGroup"/></entryLinks>
                </selectionEntry>
              </selectionEntries>
            </selectionEntry></selectionEntries>
            <sharedSelectionEntryGroups>
              <selectionEntryGroup id="pistols" name="Pistol">
                <selectionEntries>
                  <selectionEntry id="bolt" name="Bolt Pistol" type="upgrade"/>
                  <selectionEntry id="plasma" name="Plasma Pistol" type="upgrade"><costs><cost name="pts" typeId="pts" value="5"/></costs></selectionEntry>
                </selectionEntries>
              </selectionEntryGroup>
            </sharedSelectionEntryGroups>
            """;
        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))).Datasheets.Single();

        Assert.Equal(new[] { ("Legionary", "l2"), ("Sergeant", "l1") }, sheet.Wargear.Select(g => (g.Owner, g.Id)).OrderBy(g => g.Owner));
        Assert.All(sheet.Wargear, g => Assert.Equal(5, g.Options.Single(o => o.Name == "Plasma Pistol").Points));
    }

    [Fact]
    public void Absurd_unit_sizes_are_capped()
    {
        var unit = $"""
            <selectionEntries><selectionEntry id="u" name="Horde" type="unit">
              {Models(10, 2000000000)}
              <costs><cost name="pts" typeId="pts" value="5"/></costs>
            </selectionEntry></selectionEntries>
            """;

        var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))).Datasheets.Single();

        Assert.True(sheet.MaxModels <= 10 + 200);
        Assert.True(sheet.Sizes.Count <= 201);
    }

    [Fact]
    public void A_catalogue_with_endless_modifiers_is_refused()
    {
        // modifiers without conditions cost work too: 30,000 of them at every one of 201 sizes
        var modifiers = string.Concat(Enumerable.Repeat("<modifier field=\"pts\" type=\"increment\" value=\"0\"/>", 30_000));
        var unit = $"""
            <selectionEntries><selectionEntry id="u" name="Horde" type="unit">
              <modifiers>{modifiers}</modifiers>
              {Models(1, 201)}
              <costs><cost name="pts" typeId="pts" value="5"/></costs>
            </selectionEntry></selectionEntries>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        var refusal = Assert.Throws<FormatException>(() => Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", unit))));
        Assert.Contains("too complex", refusal.Message); // refused by the work budget, not by something else
        // the refusal comes once the whole budget is spent (5 million checks): about 3 s in a Debug build
        // on an idle machine, well under the 5 s meant here, but up to 10 s while other test classes run
        // alongside; the bound only catches a hang
        Assert.True(watch.ElapsedMilliseconds < 30_000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Shared_entries_linked_from_many_places_are_priced_once()
    {
        // five levels of ten required links to the same entry, the last one a required group of
        // 10,000 models: walked path by path that is 10^4 walks of 10,000 options
        const string min1 = "<constraints><constraint id=\"m\" field=\"selections\" scope=\"parent\" value=\"1\" type=\"min\"/></constraints>";
        var entries = new StringBuilder();
        for (var level = 0; level < 5; level++)
        {
            entries.Append($"<selectionEntry id=\"n{level}\" name=\"N{level}\" type=\"unit\"><costs><cost name=\"pts\" typeId=\"pts\" value=\"1\"/></costs><entryLinks>");
            entries.Append(level < 4
                ? string.Concat(Enumerable.Range(0, 10).Select(j => $"<entryLink id=\"l{level}-{j}\" name=\"x\" type=\"selectionEntry\" targetId=\"n{level + 1}\">{min1}</entryLink>"))
                : $"<entryLink id=\"lg\" name=\"g\" type=\"selectionEntryGroup\" targetId=\"grp\">{min1}</entryLink>");
            entries.Append("</entryLinks></selectionEntry>");
        }
        var options = string.Concat(Enumerable.Range(0, 10_000).Select(o => $"<selectionEntry id=\"o{o}\" name=\"O\" type=\"model\"><costs><cost name=\"pts\" typeId=\"pts\" value=\"{o + 1}\"/></costs></selectionEntry>"));
        var body = $"""
            <entryLinks><entryLink id="root" name="U" type="selectionEntry" targetId="n0"/></entryLinks>
            <sharedSelectionEntries>{entries}</sharedSelectionEntries>
            <sharedSelectionEntryGroups><selectionEntryGroup id="grp" name="Grp">{min1}<selectionEntries>{options}</selectionEntries></selectionEntryGroup></sharedSelectionEntryGroups>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        try
        {
            Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body)));
        }
        catch (FormatException)
        {
            // refused as too complex is fine too; hanging is not
        }
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Entries_that_require_each_other_resolve_quickly_with_finite_points()
    {
        // A (10) must take a B, B (20) must take an A: invalid data no roster can be built from. The loop
        // is cut where it comes back, so it is priced by whichever unit is read first, but it must end
        const string min1 = "<constraints><constraint id=\"m\" field=\"selections\" scope=\"parent\" value=\"1\" type=\"min\"/></constraints>";
        string Unit(string id, int points, string other) =>
            $"<selectionEntry id=\"{id}\" name=\"{id}\" type=\"unit\"><entryLinks><entryLink id=\"l{id}\" name=\"x\" type=\"selectionEntry\" targetId=\"{other}\">{min1}</entryLink></entryLinks><costs><cost name=\"pts\" typeId=\"pts\" value=\"{points}\"/></costs></selectionEntry>";
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        var data = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", $"<selectionEntries>{Unit("A", 10, "B")}{Unit("B", 20, "A")}</selectionEntries>")));

        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(40, data.Find("A")!.BasePoints); // 10 + B (20 + A 10, cut there)
        Assert.InRange(data.Find("B")!.BasePoints, 20, 50); // B's own 20 plus at most one round of the loop
    }

    [Fact]
    public void A_required_loop_over_a_huge_group_of_filler_is_refused_or_quick()
    {
        // ten required links on each of four levels to the next shared entry; the last one requires
        // itself and a group of one model hidden among 100,000 upgrade options that pricing skips
        const string min1 = "<constraints><constraint id=\"m\" field=\"selections\" scope=\"parent\" value=\"1\" type=\"min\"/></constraints>";
        var entries = new StringBuilder();
        for (var level = 0; level < 4; level++)
        {
            entries.Append($"<selectionEntry id=\"n{level}\" name=\"N{level}\" type=\"unit\"><costs><cost name=\"pts\" typeId=\"pts\" value=\"1\"/></costs><entryLinks>");
            entries.Append(level < 3
                ? string.Concat(Enumerable.Range(0, 10).Select(j => $"<entryLink id=\"l{level}-{j}\" name=\"x\" type=\"selectionEntry\" targetId=\"n{level + 1}\">{min1}</entryLink>"))
                : $"<entryLink id=\"self\" name=\"self\" type=\"selectionEntry\" targetId=\"n{level}\">{min1}</entryLink><entryLink id=\"lg\" name=\"g\" type=\"selectionEntryGroup\" targetId=\"grp\">{min1}</entryLink>");
            entries.Append("</entryLinks></selectionEntry>");
        }
        var filler = string.Concat(Enumerable.Range(0, 100_000).Select(o => $"<selectionEntry id=\"u{o}\" name=\"U\" type=\"upgrade\"/>"));
        var body = $"""
            <entryLinks><entryLink id="root" name="U" type="selectionEntry" targetId="n0"/></entryLinks>
            <sharedSelectionEntries>{entries}</sharedSelectionEntries>
            <sharedSelectionEntryGroups><selectionEntryGroup id="grp" name="Grp">{min1}<selectionEntries><selectionEntry id="o" name="O" type="model"><costs><cost name="pts" typeId="pts" value="1"/></costs></selectionEntry>{filler}</selectionEntries></selectionEntryGroup></sharedSelectionEntryGroups>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        try
        {
            Assert.True(Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))).Datasheets.Single().BasePoints > 0);
        }
        catch (FormatException)
        {
            // refused as too complex is fine too; hanging is not
        }
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void An_entry_reached_through_many_links_is_read_once()
    {
        // 20,000 required links to one entry that carries 20,000 junk constraints and 20,000 junk
        // costs before its points: read per link that is 400 million constraints and costs
        const string min1 = "<constraints><constraint id=\"m\" field=\"selections\" scope=\"parent\" value=\"1\" type=\"min\"/></constraints>";
        var links = string.Concat(Enumerable.Range(0, 20_000).Select(j => $"<entryLink id=\"l{j}\" name=\"x\" type=\"selectionEntry\" targetId=\"x\">{min1}</entryLink>"));
        var junkConstraints = string.Concat(Enumerable.Repeat("<constraint field=\"junk\" scope=\"parent\" value=\"1\" type=\"min\"/>", 20_000));
        var junkCosts = string.Concat(Enumerable.Repeat("<cost name=\"j\" typeId=\"junk\" value=\"1\"/>", 20_000));
        var body = $"""
            <entryLinks><entryLink id="root" name="U" type="selectionEntry" targetId="n0"/></entryLinks>
            <sharedSelectionEntries>
              <selectionEntry id="n0" name="N0" type="unit"><costs><cost name="pts" typeId="pts" value="1"/></costs><entryLinks>{links}</entryLinks></selectionEntry>
              <selectionEntry id="x" name="X" type="unit"><constraints>{junkConstraints}</constraints><costs>{junkCosts}<cost name="pts" typeId="pts" value="5"/></costs></selectionEntry>
            </sharedSelectionEntries>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        try
        {
            Assert.Equal(1 + 20_000 * 5, Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))).Datasheets.Single().BasePoints);
        }
        catch (FormatException)
        {
            // refused as too complex is fine too; hanging is not
        }
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_model_offered_through_many_links_is_read_once()
    {
        // 20,000 optional links to one model that carries 20,000 junk constraints and 20,000 junk costs
        // before its bound and its points: read per link that is 800 million constraints and costs
        var links = string.Concat(Enumerable.Range(0, 20_000).Select(j => $"<entryLink id=\"l{j}\" name=\"x\" type=\"selectionEntry\" targetId=\"x\"/>"));
        var junkConstraints = string.Concat(Enumerable.Repeat("<constraint field=\"junk\" scope=\"parent\" value=\"1\" type=\"min\"/>", 20_000));
        var junkCosts = string.Concat(Enumerable.Repeat("<cost name=\"j\" typeId=\"junk\" value=\"1\"/>", 20_000));
        var body = $"""
            <entryLinks><entryLink id="root" name="U" type="selectionEntry" targetId="n0"/></entryLinks>
            <sharedSelectionEntries>
              <selectionEntry id="n0" name="N0" type="unit"><costs><cost name="pts" typeId="pts" value="1"/></costs><entryLinks>{links}</entryLinks></selectionEntry>
              <selectionEntry id="x" name="X" type="model"><constraints>{junkConstraints}<constraint field="selections" scope="parent" value="1" type="max"/></constraints><costs>{junkCosts}<cost name="pts" typeId="pts" value="5"/></costs></selectionEntry>
            </sharedSelectionEntries>
            """;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var sheet = Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", body))).Datasheets.Single();
            Assert.All(sheet.Models, m => Assert.Equal((0, 1), (m.Min, m.Max))); // the bound behind the junk
            Assert.Equal(1 + 5, sheet.PointsFor(2)); // a model past the smallest size costs the points behind the junk
        }
        catch (FormatException)
        {
            // refused as too complex is fine too; hanging is not
        }
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_catalogue_with_endless_conditions_is_refused()
    {
        // one option with a million category conditions, offered by many units
        var conditions = string.Concat(Enumerable.Repeat("<condition childId=\"cat\" field=\"selections\" scope=\"ancestor\" type=\"notInstanceOf\" value=\"1\"/>", 300_000));
        var group = $"""
            <sharedSelectionEntryGroups><selectionEntryGroup id="g" name="G"><selectionEntries>
              <selectionEntry id="o" name="O" type="upgrade"><modifiers><modifier field="hidden" type="set" value="true"><conditions>{conditions}</conditions></modifier></modifiers></selectionEntry>
            </selectionEntries></selectionEntryGroup></sharedSelectionEntryGroups>
            """;
        var units = string.Concat(Enumerable.Range(0, 30).Select(i => $"""<selectionEntry id="u{i}" name="U{i}" type="unit"><entryLinks><entryLink id="l{i}" name="G" targetId="g" type="selectionEntryGroup"/></entryLinks></selectionEntry>"""));

        Assert.Throws<FormatException>(() => Resolve("c", ("g.gst", System), ("c.cat", Catalogue("c", $"<selectionEntries>{units}</selectionEntries>{group}"))));
    }

    [Fact]
    public void A_catalogue_without_its_game_system_is_an_error_not_free_units()
    {
        var other = System.Replace("id=\"sys\"", "id=\"other-sys\"");
        var unit = """<selectionEntries><selectionEntry id="u" name="U" type="unit"><costs><cost name="pts" typeId="pts" value="70"/></costs></selectionEntry></selectionEntries>""";

        Assert.Throws<FormatException>(() => Resolve("c", ("other.gst", other), ("c.cat", Catalogue("c", unit))));
    }

    [Fact]
    public void Import_cleans_up_what_an_interrupted_import_left()
    {
        var target = Path.Combine(_folder.Path, "gamedata", "downloaded");
        Directory.CreateDirectory(target + ".new-stale");
        Directory.CreateDirectory(target + ".old-stale");
        var source = Path.Combine(_folder.Path, "src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "g.gst"), System);

        GameDataImport.FromFolder(source, target);

        Assert.False(Directory.Exists(target + ".new-stale"));
        Assert.False(Directory.Exists(target + ".old-stale"));
        Assert.True(File.Exists(Path.Combine(target, "g.gst")));
    }
}

public sealed class ArmyStoreRowTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private void Raw(string path, string sql)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Broken_list_rows_are_skipped_or_repaired()
    {
        var path = Path.Combine(_folder.Path, "kitbash.db");
        using (new KitbashStore(path))
        {
        }
        var good = Guid.NewGuid();
        var noId = Guid.NewGuid();
        Raw(path, $$"""
            INSERT INTO army_lists VALUES ('{{Guid.NewGuid()}}', 'Broken', 'X', 0, '2026-01-01T00:00:00Z', 'not json');
            INSERT INTO army_lists VALUES ('{{good}}', 'Bad date', 'X', 1, 'yesterday', '{"name":"Bad date","units":[{"datasheetId":"d","wargear":null}]}');
            INSERT INTO army_lists VALUES ('{{noId}}', 'No id', 'X', 0, '2026-01-01T00:00:00Z', '{"name":"No id","units":[null,{"name":"no sheet"}]}');
            INSERT INTO army_lists VALUES ('not-a-guid', 'Odd', 'X', 0, '2026-01-01T00:00:00Z', '{}');
            """);

        using var store = new KitbashStore(path);
        var summaries = store.ListArmyLists();
        var broken = summaries.Single(s => s.Name == "Broken");
        var repaired = store.GetArmyList(good)!;

        Assert.Equal(3, summaries.Count);
        Assert.Null(store.GetArmyList(broken.Id));
        Assert.Empty(repaired.Units.Single().Wargear);
        Assert.Equal(0, ArmyCheck.Check(repaired, null).Points);
        Assert.Equal(noId, store.GetArmyList(noId)!.Id);
        Assert.Empty(store.GetArmyList(noId)!.Units);
    }

    [Fact]
    public void A_version_2_database_gains_the_army_tables()
    {
        var path = Path.Combine(_folder.Path, "v2.db");
        Raw(path, """
            CREATE TABLE part_sockets (part_key TEXT PRIMARY KEY, last_path TEXT NOT NULL, sockets TEXT NOT NULL, modified TEXT NOT NULL);
            CREATE TABLE builds (id TEXT PRIMARY KEY, name TEXT NOT NULL, model_id TEXT, is_preset INTEGER NOT NULL DEFAULT 0,
                part_count INTEGER NOT NULL, modified TEXT NOT NULL, body TEXT NOT NULL);
            CREATE TABLE part_regions (part_key TEXT PRIMARY KEY, last_path TEXT NOT NULL, body TEXT NOT NULL, modified TEXT NOT NULL);
            CREATE TABLE paint_schemes (id TEXT PRIMARY KEY, body TEXT NOT NULL, modified TEXT NOT NULL);
            CREATE TABLE custom_paints (id TEXT PRIMARY KEY, body TEXT NOT NULL, modified TEXT NOT NULL);
            INSERT INTO part_sockets VALUES ('k', 'a.stl', '[]', '2026-01-01T00:00:00Z');
            PRAGMA user_version = 2;
            """);

        using var store = new KitbashStore(path);
        store.SaveArmyList(new ArmyList { Name = "After upgrade" });

        Assert.NotNull(store.GetSockets("k"));
        Assert.Equal("After upgrade", store.ListArmyLists().Single().Name);
    }
}

public sealed class ArmyStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Lists_and_model_links_round_trip()
    {
        using var store = new KitbashStore(Path.Combine(_folder.Path, "kitbash.db"));
        var data = GameData.Resolve(_folder);
        var list = new ArmyList { Name = "Strike Force", CatalogueId = data.CatalogueId, CatalogueName = data.CatalogueName };
        list.Add(data.Find(GameData.SquadId)!);

        store.SaveArmyList(list);
        var summary = store.ListArmyLists().Single();
        var back = store.GetArmyList(list.Id)!;

        Assert.Equal(("Strike Force", "Test Army", 1), (summary.Name, summary.CatalogueName, summary.UnitCount));
        Assert.Equal(GameData.SquadId, back.Units.Single().DatasheetId);
        Assert.True(store.DeleteArmyList(list.Id));
        Assert.Empty(store.ListArmyLists());

        store.LinkModel("Named/Corvan", data.CatalogueId, GameData.HeroId);
        Assert.Equal(GameData.HeroId, store.DatasheetForModel("Named/Corvan", data.CatalogueId));
        Assert.Equal("Named/Corvan", store.ModelForDatasheet(data.CatalogueId, GameData.HeroId));
        Assert.Null(store.DatasheetForModel("Named/Corvan", "other-catalogue"));
    }
}

public sealed class ArmyListTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Adding_a_unit_takes_the_smallest_size_and_default_wargear()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList { Name = "x" };

        var unit = list.Add(data.Find(GameData.SquadId)!);

        Assert.Equal(5, unit.Models);
        Assert.Equal(GameData.RifleOption, unit.Wargear[GameData.SergeantGroup]);
        Assert.Equal(100, ArmyCheck.PointsOf(unit, data.Find(GameData.SquadId)!));
    }

    [Fact]
    public void Points_follow_size_and_wargear()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList();
        var unit = list.Add(data.Find(GameData.SquadId)!);
        unit.Models = 10;
        unit.Wargear[GameData.SergeantGroup] = GameData.FistOption;

        var report = ArmyCheck.Check(list, data);

        Assert.Equal(210, report.Points);
        Assert.Equal(210, report.UnitPoints[unit.Id]);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void Lists_warn_about_points_sizes_limits_and_lost_units()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList { PointsLimit = 300 };
        for (var i = 0; i < 4; i++)
        {
            list.Add(data.Find(GameData.SquadId)!);
        }
        list.Units[0].Models = 7; // the points table knows 5 and 10
        list.Units.Add(new ListUnit { DatasheetId = "gone", Name = "Old Unit" });

        var codes = ArmyCheck.Check(list, data).Warnings.Select(w => w.Code).ToList();

        Assert.Equal("over_limit", codes[0]);
        Assert.Contains("too_many", codes);
        Assert.Contains("size", codes);
        Assert.Contains("unknown_unit", codes);
    }

    [Fact]
    public void A_linked_build_is_compared_with_the_chosen_wargear()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList();
        var unit = list.Add(data.Find(GameData.SquadId)!);
        unit.Wargear[GameData.SergeantGroup] = GameData.FistOption;
        var build = new Build { Name = "squad" };
        var body = build.Add("k1", @"C:\lib\sergeant body.stl", "sergeant body");
        build.Add("k2", @"C:\lib\arm with plasma pistol.stl", "arm with plasma pistol", body);
        unit.BuildId = build.Id;

        var warnings = ArmyCheck.Check(list, data, id => id == build.Id ? build : null).Warnings;

        Assert.Contains(warnings, w => w.Code == "loadout_extra" && (string)w.Args[1] == "pistol");
        Assert.Contains(warnings, w => w.Code == "loadout_missing" && (string)w.Args[1] == "fist");
        Assert.DoesNotContain(warnings, w => (string)w.Args[^1] == "power"); // too general to compare
    }

    [Fact]
    public void Lists_round_trip_as_json()
    {
        var data = GameData.Resolve(_folder);
        var list = new ArmyList { Name = "Strike Force", PointsLimit = 1000 };
        var unit = list.Add(data.Find(GameData.HeroId)!);
        unit.ModelId = "Space Marines/Raven Guard/Named Characters/Corvan";

        var back = KitbashJson.Read<ArmyList>(KitbashJson.Write(list));

        Assert.Equal("Strike Force", back.Name);
        Assert.Equal(unit.ModelId, back.Units.Single().ModelId);
        Assert.Equal(GameData.HeroId, back.Units.Single().DatasheetId);
    }
}
