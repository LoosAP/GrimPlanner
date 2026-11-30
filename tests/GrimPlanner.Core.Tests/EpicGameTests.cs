using System.IO.Compression;
using System.Text;
using GrimPlanner.Core.Army;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Settings;

namespace GrimPlanner.Core.Tests;

/// <summary>
/// Small game data written for these tests in the shapes of the Epic-scale data sets: an older
/// BattleScribe 2.00 file like Epic Armageddon's, and a current one like Legions Imperialis'. They are
/// not copied from those repositories (which state no licence).
/// </summary>
internal static class EpicData
{
    public const string EpicSystemId = "8f10-ee06-8dc1-beb6";
    public const string LegionsSystemId = "sys-9498-516a-178a-3f4f";

    /// <summary>BattleScribe 2.00: costs by costTypeId, profiles by profileTypeId, values in attributes, categories in categoryEntryId.</summary>
    public const string EpicSystem = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <gameSystem id="8f10-ee06-8dc1-beb6" name="Epic Armageddon" revision="8" battleScribeVersion="2.00" xmlns="http://www.battlescribe.net/schema/gameSystemSchema">
          <costTypes>
            <costType id="points" name="pts" defaultCostLimit="0.0"/>
          </costTypes>
          <profileTypes>
            <profileType id="pt-unit" name="Unit"/>
            <profileType id="pt-engine" name="War Engine"/>
            <profileType id="pt-weapon" name="Weapon"/>
          </profileTypes>
          <forceEntries>
            <forceEntry id="f-full" name="Full Game" hidden="false">
              <constraints/>
            </forceEntry>
            <forceEntry id="f-small" name="Small Game" hidden="false">
              <constraints>
                <constraint field="points" scope="parent" value="1000.0" id="maxPoints" type="max"/>
              </constraints>
            </forceEntry>
          </forceEntries>
          <categoryEntries>
            <categoryEntry id="cat-formation" name="Formations" hidden="false"/>
            <categoryEntry id="cat-engine" name="War Engines" hidden="false"/>
          </categoryEntries>
        </gameSystem>
        """;

    public const string EpicCatalogue = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <catalogue id="ea-bugs" name="Bugs" revision="3" battleScribeVersion="2.00" gameSystemId="8f10-ee06-8dc1-beb6" xmlns="http://www.battlescribe.net/schema/catalogueSchema">
          <selectionEntries>
            <selectionEntry id="f-swarm" name="Claw Swarm" hidden="false" categoryEntryId="cat-formation" type="unit">
              <selectionEntryGroups>
                <selectionEntryGroup id="g-leaders" name="Leaders" hidden="false" defaultSelectionEntryId="l-warriors">
                  <constraints>
                    <constraint field="selections" scope="parent" value="2.0" id="minSelections" type="min"/>
                    <constraint field="selections" scope="parent" value="2.0" id="maxSelections" type="max"/>
                  </constraints>
                  <entryLinks>
                    <entryLink id="l-warriors" hidden="false" targetId="s-warriors" type="selectionEntry"/>
                    <entryLink id="l-tyrant" hidden="false" targetId="s-tyrant" type="selectionEntry"/>
                  </entryLinks>
                </selectionEntryGroup>
                <selectionEntryGroup id="g-small" name="Small Bugs" hidden="false">
                  <constraints>
                    <constraint field="selections" scope="parent" value="6.0" id="minSelections" type="min"/>
                  </constraints>
                  <entryLinks>
                    <entryLink id="l-gaunts" hidden="false" targetId="s-gaunts" type="selectionEntry"/>
                    <entryLink id="l-hoppers" hidden="false" targetId="s-hoppers" type="selectionEntry"/>
                  </entryLinks>
                </selectionEntryGroup>
              </selectionEntryGroups>
              <costs>
                <cost name="pts" costTypeId="points" value="50.0"/>
              </costs>
            </selectionEntry>
            <selectionEntry id="f-mines" name="Mine Swarm" hidden="false" categoryEntryId="cat-formation" type="unit">
              <constraints>
                <constraint field="selections" scope="force" value="-1.0" id="maxInForce" type="max"/>
              </constraints>
              <selectionEntries>
                <selectionEntry id="s-mines" name="Mines" hidden="false" categoryEntryId="(No Category)" type="unit">
                  <constraints>
                    <constraint field="selections" scope="parent" value="6.0" id="minSelections" type="min"/>
                    <constraint field="selections" scope="parent" value="9.0" id="maxSelections" type="max"/>
                  </constraints>
                  <costs>
                    <cost name="pts" costTypeId="points" value="50.0"/>
                  </costs>
                </selectionEntry>
              </selectionEntries>
              <costs>
                <cost name="pts" costTypeId="points" value="-150.0"/>
              </costs>
            </selectionEntry>
            <selectionEntry id="f-titan" name="Bio-Titan" hidden="false" categoryEntryId="cat-engine" type="model">
              <infoLinks>
                <infoLink id="i-titan" hidden="false" targetId="p-titan" type="profile"/>
              </infoLinks>
              <costs>
                <cost name="pts" costTypeId="points" value="300.0"/>
              </costs>
            </selectionEntry>
          </selectionEntries>
          <sharedSelectionEntries>
            <selectionEntry id="s-warriors" name="Warrior Bugs" hidden="false" type="unit">
              <costs><cost name="pts" costTypeId="points" value="0.0"/></costs>
            </selectionEntry>
            <selectionEntry id="s-tyrant" name="Tyrant Bug" hidden="false" type="model">
              <costs><cost name="pts" costTypeId="points" value="50.0"/></costs>
            </selectionEntry>
            <selectionEntry id="s-gaunts" name="Gaunt Bugs" hidden="false" type="unit">
              <costs><cost name="pts" costTypeId="points" value="15.0"/></costs>
            </selectionEntry>
            <selectionEntry id="s-hoppers" name="Hopper Bugs" hidden="false" type="unit">
              <costs><cost name="pts" costTypeId="points" value="20.0"/></costs>
            </selectionEntry>
          </sharedSelectionEntries>
          <sharedProfiles>
            <profile id="p-titan" name="Bio-Titan" hidden="false" profileTypeId="pt-engine">
              <characteristics>
                <characteristic name="Speed" characteristicTypeId="c-speed" value="15cm"/>
                <characteristic name="Weapons" characteristicTypeId="c-weapons" value="Claws&lt;BR&gt;Cannon"/>
              </characteristics>
            </profile>
          </sharedProfiles>
        </catalogue>
        """;

    /// <summary>A current file: the points cost type's name is padded with direction marks, and a default limit is on the cost type.</summary>
    public const string LegionsSystem = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <gameSystem id="sys-9498-516a-178a-3f4f" name="Horus Heresy: Legions Imperialis" revision="30" battleScribeVersion="2.03" xmlns="http://www.battlescribe.net/schema/gameSystemSchema" type="gameSystem">
          <costTypes>
            <costType id="bp" name="Break Point" defaultCostLimit="-1"/>
            <costType id="pts-li" name="&#x200F;&#x200E;points" defaultCostLimit="3000"/>
          </costTypes>
          <profileTypes>
            <profileType id="pt-det" name="Detachment"/>
            <profileType id="pt-rules" name="Special Rules"/>
          </profileTypes>
          <forceEntries>
            <forceEntry id="f-open" name="Open Play"/>
          </forceEntries>
        </gameSystem>
        """;

    public const string LegionsCatalogue = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <catalogue id="li-legion" name="Legion" revision="2" battleScribeVersion="2.03" gameSystemId="sys-9498-516a-178a-3f4f" library="false" xmlns="http://www.battlescribe.net/schema/catalogueSchema" type="catalogue">
          <sharedSelectionEntries>
            <selectionEntry type="unit" name="Knight Banner" hidden="false" id="u-knights">
              <selectionEntryGroups>
                <selectionEntryGroup name="Knights" id="g-knights" hidden="false">
                  <constraints>
                    <constraint type="min" value="1" field="selections" scope="parent" id="c-k1"/>
                    <constraint type="max" value="3" field="selections" scope="parent" id="c-k2"/>
                  </constraints>
                  <selectionEntries>
                    <selectionEntry type="model" name="Knight" hidden="false" id="m-knight">
                      <constraints><constraint type="max" value="3" field="selections" scope="parent" id="c-k3"/></constraints>
                      <costs><cost name="points" typeId="pts-li" value="150"/><cost name="Break Point" typeId="bp" value="1"/></costs>
                    </selectionEntry>
                  </selectionEntries>
                </selectionEntryGroup>
              </selectionEntryGroups>
              <costs><cost name="points" typeId="pts-li" value="10"/></costs>
            </selectionEntry>
            <selectionEntry type="unit" name="Walker Maniple" hidden="false" id="u-walkers">
              <modifiers>
                <modifier type="increment" value="35" field="pts-li">
                  <conditions>
                    <condition type="equalTo" value="2" field="selections" scope="self" childId="m-walker" shared="true"/>
                  </conditions>
                </modifier>
                <modifier type="increment" value="65" field="pts-li">
                  <conditions>
                    <condition type="atLeast" value="3" field="selections" scope="self" childId="m-walker" shared="true"/>
                  </conditions>
                </modifier>
              </modifiers>
              <selectionEntries>
                <selectionEntry type="model" name="Walker" hidden="false" id="m-walker">
                  <constraints>
                    <constraint type="min" value="1" field="selections" scope="parent" id="c-w1"/>
                    <constraint type="max" value="3" field="selections" scope="parent" id="c-w2"/>
                  </constraints>
                  <profiles>
                    <profile name="Walker" typeId="pt-det" typeName="Detachment" hidden="false" id="p-walker">
                      <characteristics><characteristic name="Move" typeId="c-move">7"</characteristic></characteristics>
                    </profile>
                    <profile name="Steady" typeId="pt-rules" typeName="Special Rules" hidden="false" id="p-steady">
                      <characteristics><characteristic name="Description" typeId="c-desc">Does not flinch.</characteristic></characteristics>
                    </profile>
                  </profiles>
                </selectionEntry>
              </selectionEntries>
              <entryLinks>
                <entryLink name="Dedicated Transports" hidden="false" id="l-transports" type="selectionEntryGroup" targetId="g-transports">
                  <modifiers>
                    <modifier type="set" value="true" field="hidden">
                      <conditions><condition type="atLeast" value="1" field="selections" scope="roster" childId="x-other" shared="true"/></conditions>
                    </modifier>
                  </modifiers>
                </entryLink>
              </entryLinks>
              <costs><cost name="points" typeId="pts-li" value="40"/></costs>
            </selectionEntry>
            <selectionEntry type="unit" name="Heavy Detachment" hidden="false" id="u-heavy">
              <selectionEntries>
                <selectionEntry type="upgrade" name="2 Heavies" hidden="false" id="b-heavies">
                  <constraints>
                    <constraint type="min" value="2" field="selections" scope="parent" id="c-b1"/>
                    <constraint type="max" value="4" field="selections" scope="parent" id="c-b2"/>
                  </constraints>
                  <entryLinks>
                    <entryLink name="Heavy" hidden="false" id="l-heavy" type="selectionEntry" targetId="m-heavy">
                      <constraints>
                        <constraint type="min" value="2" field="selections" scope="parent" id="c-h1"/>
                        <constraint type="max" value="2" field="selections" scope="parent" id="c-h2"/>
                      </constraints>
                    </entryLink>
                  </entryLinks>
                  <costs><cost name="points" typeId="pts-li" value="20"/></costs>
                </selectionEntry>
              </selectionEntries>
              <costs><cost name="points" typeId="pts-li" value="10"/></costs>
            </selectionEntry>
            <selectionEntry type="model" name="Heavy" hidden="false" id="m-heavy"/>
          </sharedSelectionEntries>
          <sharedSelectionEntryGroups>
            <selectionEntryGroup name="Dedicated Transports" id="g-transports" hidden="false">
              <selectionEntries>
                <selectionEntry type="model" name="Rhino" hidden="false" id="m-rhino">
                  <constraints><constraint type="max" value="4" field="selections" scope="parent" id="c-r1"/></constraints>
                  <costs><cost name="points" typeId="pts-li" value="10"/></costs>
                </selectionEntry>
              </selectionEntries>
            </selectionEntryGroup>
          </sharedSelectionEntryGroups>
          <entryLinks>
            <entryLink import="true" name="Knight Banner" hidden="false" id="e-knights" type="selectionEntry" targetId="u-knights"/>
            <entryLink import="true" name="Walker Maniple" hidden="false" id="e-walkers" type="selectionEntry" targetId="u-walkers"/>
            <entryLink import="true" name="Heavy Detachment" hidden="false" id="e-heavy" type="selectionEntry" targetId="u-heavy"/>
          </entryLinks>
        </catalogue>
        """;

    public static IReadOnlyList<GameDataFile> Write(TempFolder folder, params (string Name, string Xml)[] files)
    {
        var dir = Path.Combine(folder.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        foreach (var (name, xml) in files)
        {
            File.WriteAllText(Path.Combine(dir, name), xml);
        }
        return GameDataFiles.Scan(dir);
    }

    public static ArmyData Epic(TempFolder folder) =>
        CatalogueResolver.Resolve(Write(folder, ("Epic.gst", EpicSystem), ("Bugs - EA.cat", EpicCatalogue)), "ea-bugs");

    public static ArmyData Legions(TempFolder folder) =>
        CatalogueResolver.Resolve(Write(folder, ("Legions.gst", LegionsSystem), ("Legion.cat", LegionsCatalogue)), "li-legion");
}

public sealed class EpicArmageddonDataTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Older_files_give_costs_categories_and_stat_lines()
    {
        var data = EpicData.Epic(_folder);
        var titan = data.Datasheets.Single(d => d.Name == "Bio-Titan");

        Assert.Equal(300, titan.BasePoints);
        Assert.Equal(new[] { "War Engines" }, titan.Categories);
        var stats = titan.Stats.Single();
        Assert.Equal("Bio-Titan", stats.Name);
        Assert.Equal(new[] { ("Speed", "15cm"), ("Weapons", "Claws / Cannon") }, stats.Values);
    }

    [Fact]
    public void A_formation_costs_itself_and_the_units_it_must_take()
    {
        var data = EpicData.Epic(_folder);

        // 50 + two leaders by default (Warrior Bugs, 0) + six of the cheapest small bugs (15)
        Assert.Equal(140, data.Datasheets.Single(d => d.Name == "Claw Swarm").BasePoints);
        // a discount of 150 on the formation against six mines at 50
        Assert.Equal(150, data.Datasheets.Single(d => d.Name == "Mine Swarm").BasePoints);
    }

    [Fact]
    public void The_points_limit_is_the_first_force_and_no_limit_is_not_a_limit()
    {
        var data = EpicData.Epic(_folder);

        Assert.Equal(2000, data.DefaultPointsLimit); // the full game has none; the small game's 1000 is not used
        Assert.Equal("Full Game", data.ForceName);
        Assert.Empty(data.Datasheets.Single(d => d.Name == "Mine Swarm").Limits); // "max -1" is no limit
    }
}

public sealed class LegionsImperialisDataTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_points_cost_type_is_found_behind_invisible_marks_with_its_default_limit()
    {
        var data = EpicData.Legions(_folder);

        Assert.Equal("pts-li", data.PointsTypeId);
        Assert.Equal(3000, data.DefaultPointsLimit);
    }

    [Fact]
    public void Models_priced_one_by_one_cost_more_with_each_model()
    {
        var knights = EpicData.Legions(_folder).Datasheets.Single(d => d.Name == "Knight Banner");

        Assert.Equal(new[] { 1, 2, 3 }, knights.Sizes);
        Assert.Equal(160, knights.PointsFor(1));
        Assert.Equal(310, knights.PointsFor(2));
        Assert.Equal(460, knights.PointsFor(3));
    }

    [Fact]
    public void Price_conditions_may_count_models_by_their_entry_and_transports_are_not_models()
    {
        var walkers = EpicData.Legions(_folder).Datasheets.Single(d => d.Name == "Walker Maniple");

        Assert.Equal((1, 3), (walkers.MinModels, walkers.MaxModels)); // the Rhinos of the transport group are not counted
        Assert.Equal(40, walkers.PointsFor(1));
        Assert.Equal(75, walkers.PointsFor(2));
        Assert.Equal(105, walkers.PointsFor(3));
        Assert.Equal("Walker", walkers.Stats.Single().Name);
        Assert.Contains(walkers.Abilities, a => a.Name == "Steady" && a.Text == "Does not flinch.");
    }

    [Fact]
    public void Models_bought_in_bundles_count_every_model_and_cost_their_share()
    {
        var heavy = EpicData.Legions(_folder).Datasheets.Single(d => d.Name == "Heavy Detachment");

        Assert.Equal((4, 8), (heavy.MinModels, heavy.MaxModels));
        Assert.Equal(50, heavy.PointsFor(4)); // 10 + two bundles of 20
        Assert.Equal(90, heavy.PointsFor(8)); // each model past four is half a bundle
    }
}

public sealed class GameSystemTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Games_are_known_by_their_system_id_or_name()
    {
        Assert.Same(GameSystems.Warhammer40k, GameSystems.For("sys-352e-adc2-7639-d610", null));
        Assert.Same(GameSystems.EpicArmageddon, GameSystems.For(EpicData.EpicSystemId, "anything"));
        Assert.Same(GameSystems.LegionsImperialis, GameSystems.For("new-id", "Horus Heresy: Legions Imperialis"));
        Assert.Same(GameSystems.Warhammer40k, GameSystems.For("other-id", "Warhammer 40,000 10th Edition"));
        Assert.Null(GameSystems.For("kt-id", "Kill Team"));
        Assert.Null(GameSystems.For("kt-id", "Warhammer 40,000: Kill Team")); // a name counts only whole
        Assert.Null(GameSystems.For("other-id", "Epic Armageddon Fan Rules"));
        Assert.Same(GameSystems.LegionsImperialis, GameSystems.For("other-id", "legions imperialis"));
        Assert.Equal("Powered by 40kdc-data", GameSystems.Warhammer40k.CreditName);
        Assert.Equal(new[] { "wh40k", "epic-armageddon", "legions-imperialis" }, GameSystems.All.Select(s => s.Key));
        Assert.Equal("downloaded", GameSystems.Warhammer40k.DataFolder); // where 40k data has always been
        Assert.Equal(GameSystems.All.Count, GameSystems.All.Select(s => s.DataFolder).Distinct().Count());
    }

    [Fact]
    public void A_list_saved_without_a_game_is_a_40k_list()
    {
        Assert.Same(GameSystems.Warhammer40k, GameSystems.Of(new ArmyList { CatalogueId = "c" }));
        Assert.Same(GameSystems.EpicArmageddon, GameSystems.Of(new ArmyList { SystemId = EpicData.EpicSystemId, SystemName = "Epic Armageddon" }));
        Assert.Null(GameSystems.Of(new ArmyList { SystemId = "kt-id", SystemName = "Kill Team" }));
        Assert.Equal(GameSystems.NormalScale, GameSystems.ScaleOf(new ArmyList()));
        Assert.Equal(GameSystems.EpicScale, GameSystems.ScaleOf(new ArmyList { SystemId = EpicData.LegionsSystemId }));
        Assert.Equal(GameSystems.NormalScale, GameSystems.ScaleOf(new ArmyList { SystemId = "kt-id", SystemName = "Kill Team" }));
    }

    [Fact]
    public void Catalogues_belong_to_the_game_of_their_system_file()
    {
        var files = EpicData.Write(_folder, ("Epic.gst", EpicData.EpicSystem), ("Bugs - EA.cat", EpicData.EpicCatalogue),
            ("Legions.gst", EpicData.LegionsSystem), ("Legion.cat", EpicData.LegionsCatalogue));

        Assert.Same(GameSystems.EpicArmageddon, GameSystems.For(files.Single(f => f.Id == "ea-bugs"), files));
        Assert.Same(GameSystems.LegionsImperialis, GameSystems.For(files.Single(f => f.Id == "li-legion"), files));
        Assert.Same(GameSystems.LegionsImperialis, GameSystems.For(files.Single(f => f.IsGameSystem && f.Id == EpicData.LegionsSystemId), files));
    }

    private static ModelEntry Model(string id, string? scale)
    {
        var tags = new Dictionary<string, string> { [TagKeys.Faction] = "Tyranids" };
        if (scale is not null)
        {
            tags[TagKeys.Scale] = scale;
        }
        return new ModelEntry
        {
            Id = id, Name = id, RootPath = "r", RelativePath = id, FullPath = "r/" + id,
            IsSingleFile = false, Tags = tags, Parts = Array.Empty<PartEntry>(),
        };
    }

    [Fact]
    public void A_40k_list_never_offers_epic_models_and_an_epic_list_only_epic_ones()
    {
        var models = new[] { Model("Tyranids/Carnifex", null), Model("Epic 6mm/Tyranids/Carnifex", "epic"), Model("Other/Odd", "EPIC"), Model("Blank", "") };

        Assert.Equal(new[] { "Tyranids/Carnifex", "Blank" }, GameSystems.ModelsAtScale(models, GameSystems.ScaleOf(new ArmyList())).Select(m => m.Id));
        var epic = GameSystems.ScaleOf(new ArmyList { SystemId = EpicData.EpicSystemId });
        Assert.Equal(new[] { "Epic 6mm/Tyranids/Carnifex", "Other/Odd" }, GameSystems.ModelsAtScale(models, epic).Select(m => m.Id));
        var legions = GameSystems.ScaleOf(new ArmyList { SystemId = EpicData.LegionsSystemId });
        Assert.Equal(GameSystems.ModelsAtScale(models, epic), GameSystems.ModelsAtScale(models, legions));
    }

    [Fact]
    public void Each_game_has_its_own_switch_and_source_and_old_settings_keep_working()
    {
        var old = AppSettings.FromJson("""{ "gameDataUrl": "https://example.org/40k.zip" }""");
        Assert.True(old.GameSystemEnabled(GameSystems.EpicArmageddon));
        Assert.True(old.GameSystemEnabled(GameSystems.LegionsImperialis));
        Assert.Equal("https://example.org/40k.zip", old.GameDataUrlFor(GameSystems.Warhammer40k));
        Assert.Equal(string.Empty, old.GameDataUrlFor(GameSystems.EpicArmageddon));

        old.EpicArmageddonEnabled = false;
        old.SetGameDataUrl(GameSystems.LegionsImperialis, "https://example.org/li.zip");
        var loaded = AppSettings.FromJson(old.ToJson());
        Assert.False(loaded.GameSystemEnabled(GameSystems.EpicArmageddon));
        Assert.True(loaded.GameSystemEnabled(GameSystems.Warhammer40k));
        Assert.Equal("https://example.org/li.zip", loaded.GameDataUrlFor(GameSystems.LegionsImperialis));
        Assert.Equal("https://example.org/40k.zip", loaded.GameDataUrlFor(GameSystems.Warhammer40k));
        Assert.Equal(string.Empty, AppSettings.FromJson("""{ "epicArmageddonDataUrl": null }""").EpicArmageddonDataUrl);
    }

    [Fact]
    public void A_github_archive_is_imported_from_inside_its_top_folder()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("game-main/");
            Add(archive, "game-main/README.md", "# data");
            Add(archive, "game-main/.github/workflows/ci.yml", "on: push");
            Add(archive, "game-main/Epic.gst", EpicData.EpicSystem);
            Add(archive, "game-main/Bugs - EA.cat", EpicData.EpicCatalogue);
        }
        zip.Position = 0;
        var target = Path.Combine(_folder.Path, "gamedata", GameSystems.EpicArmageddon.DataFolder);

        Assert.Equal(2, GameDataImport.FromZip(zip, target));
        Assert.Equal(new[] { "Bugs - EA.cat", "Epic.gst" }, Directory.GetFiles(target).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(3, CatalogueResolver.Resolve(GameDataFiles.Scan(target), "ea-bugs").Datasheets.Count);
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}

/// <summary>
/// The real community data, when it is on this machine: set GRIMPLANNER_EPIC_DATA (Epic Armageddon)
/// or GRIMPLANNER_LI_DATA (Legions Imperialis) to the downloaded zip or its unpacked folder, and
/// GRIMPLANNER_40K_DATA to a 40k data folder. Without them these tests check nothing (the data is not
/// in the repository: it states no licence).
/// </summary>
public sealed class RealGameDataTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>The data files at the path an environment variable names, or null when it names none.</summary>
    private IReadOnlyList<GameDataFile>? Files(string variable)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        if (File.Exists(path))
        {
            var target = Path.Combine(_folder.Path, variable);
            using var zip = File.OpenRead(path);
            GameDataImport.FromZip(zip, target);
            return GameDataFiles.Scan(target);
        }
        // an unpacked archive keeps its files one folder down
        var folder = Directory.GetFiles(path).Any(GameDataFiles.IsDataFile) ? path : Directory.GetDirectories(path).Single();
        return GameDataFiles.Scan(folder);
    }

    /// <summary>Every army catalogue reads; at least <paramref name="pricedShare"/> of all datasheets have points.</summary>
    private static void ReadsEveryCatalogue(IReadOnlyList<GameDataFile> files, GameSystem system, double pricedShare)
    {
        Assert.Equal(system, GameSystems.For(files.Single(f => f.IsGameSystem), files));
        var sheets = 0;
        var priced = 0;
        foreach (var catalogue in files.Where(f => !f.IsGameSystem && !f.IsLibrary))
        {
            Assert.Same(system, GameSystems.For(catalogue, files));
            var data = CatalogueResolver.Resolve(files, catalogue.Id);
            Assert.True(data.Datasheets.Count > 0, $"{catalogue.Name} has no datasheets");
            sheets += data.Datasheets.Count;
            priced += data.Datasheets.Count(d => d.Sizes.Any(s => d.PointsFor(s) > 0));
            Assert.All(data.Datasheets, d => Assert.All(d.Limits, l => Assert.True(l.Value >= 0)));
        }
        Assert.True(priced >= sheets * pricedShare, $"{priced} of {sheets} datasheets have points");
    }

    [Fact]
    public void Every_epic_armageddon_catalogue_reads_with_points()
    {
        if (Files("GRIMPLANNER_EPIC_DATA") is { } files)
        {
            Assert.Equal(105, files.Count(f => !f.IsGameSystem));
            ReadsEveryCatalogue(files, GameSystems.EpicArmageddon, 0.95);
        }
    }

    [Fact]
    public void Every_legions_imperialis_catalogue_reads_with_points()
    {
        if (Files("GRIMPLANNER_LI_DATA") is { } files)
        {
            Assert.Contains(files, f => f.IsLibrary && f.Name.StartsWith("Titans", StringComparison.Ordinal));
            ReadsEveryCatalogue(files, GameSystems.LegionsImperialis, 0.99);
            Assert.Equal(3000, CatalogueResolver.Resolve(files, files.First(f => !f.IsGameSystem && !f.IsLibrary).Id).DefaultPointsLimit);
        }
    }

    [Fact]
    public void Every_40k_catalogue_still_reads_with_points()
    {
        if (Files("GRIMPLANNER_40K_DATA") is { } files)
        {
            ReadsEveryCatalogue(files, GameSystems.Warhammer40k, 0.99);
        }
    }
}
