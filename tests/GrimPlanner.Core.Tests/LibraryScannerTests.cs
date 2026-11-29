using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Tests;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly TempFolder _library = new();

    public void Dispose() => _library.Dispose();

    private Catalog Scan() => new LibraryScanner(LibraryLayout.Default()).Scan(new[] { _library.Path });

    private static ModelEntry Model(Catalog catalog, string relative) =>
        catalog.Models.SingleOrDefault(m => m.RelativePath == relative)
        ?? throw new Xunit.Sdk.XunitException($"no model '{relative}'; found: {string.Join(", ", catalog.Models.Select(m => m.RelativePath))}");

    [Fact]
    public void Named_character_variant_folder_is_one_model_with_character_and_variant()
    {
        _library.File("Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo/Vael Neo collected/body.stl");
        _library.File("Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo/Vael Neo collected/head.stl");
        _library.File("Space Marines/Raven Guard/Named Characters/Corvan Vael/on Jetbike/bike.stl");

        var catalog = Scan();

        var neo = Model(catalog, "Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo");
        Assert.Equal(Sections.Named, neo.Section);
        Assert.Equal("Raven Guard", neo.Tag(TagKeys.Chapter));
        Assert.Equal("Space Marines", neo.Tag(TagKeys.Faction));
        Assert.Equal("Corvan Vael", neo.Tag(TagKeys.Character));
        Assert.Equal("Corvan Vael · Neo", neo.Name);
        Assert.Equal(2, neo.Parts.Count);
        Assert.Equal(2, catalog.Models.Count);
    }

    [Fact]
    public void Category_folder_under_a_chapter_is_not_a_model_but_its_children_are()
    {
        _library.File("Space Marines/Raven Guard/Weapons/Raven Swords/sword 1.stl");
        _library.File("Space Marines/Raven Guard/Weapons/Raven Talons/talon.stl");

        var catalog = Scan();

        var swords = Model(catalog, "Space Marines/Raven Guard/Weapons/Raven Swords");
        Assert.Equal(Sections.Chapter, swords.Section);
        Assert.Equal("Weapons", swords.Tag(TagKeys.Category));
        Assert.Equal(2, catalog.Models.Count);
        Assert.DoesNotContain(catalog.Models, m => m.RelativePath == "Space Marines/Raven Guard/Weapons");
    }

    [Fact]
    public void Parts_are_typed_with_the_model_name_and_category()
    {
        _library.File("Space Marines/Raven Guard/Heads/RG Beaky prime era/RGhead/h-plain-top1-skull1.stl");
        _library.File("Space Marines/Universal/Bases & Bits/bases-all-sizes/32x32.stl");

        var catalog = Scan();

        var helmet = Assert.Single(Model(catalog, "Space Marines/Raven Guard/Heads/RG Beaky prime era").Parts);
        Assert.Equal(PartType.Head, helmet.Type);
        var plinth = Assert.Single(Model(catalog, "Space Marines/Universal/Bases & Bits/bases-all-sizes").Parts);
        Assert.Equal(PartType.Base, plinth.Type);
    }

    [Fact]
    public void Model_folder_directly_under_a_chapter_keeps_its_subfolders_as_parts()
    {
        _library.File("Space Marines/Ultramarines/Veteran Sergeant v1.1/Boltgun/Boltgun.stl");
        _library.File("Space Marines/Ultramarines/Veteran Sergeant v1.1/Boltgun/BeakyHelm.stl");
        _library.File("Space Marines/Ultramarines/Veteran Sergeant v1.1/Chainsword/FixedChainsaw.stl");

        var catalog = Scan();

        var model = Assert.Single(catalog.Models);
        Assert.Equal("Space Marines/Ultramarines/Veteran Sergeant v1.1", model.RelativePath);
        Assert.Equal("Ultramarines", model.Tag(TagKeys.Chapter));
        Assert.Equal(3, model.Parts.Count);
        Assert.Contains(model.Parts, p => p.Type == PartType.Head && p.SubFolder == "Boltgun");
    }

    [Fact]
    public void Loose_file_in_a_universal_category_is_a_single_file_model()
    {
        _library.File("Space Marines/Universal/Models/Jump lieutenant.stl");
        _library.File("Space Marines/Universal/Heads/Helmet Pack/Lot A.stl");

        var catalog = Scan();

        var elite = Model(catalog, "Space Marines/Universal/Models/Jump lieutenant.stl");
        Assert.True(elite.IsSingleFile);
        Assert.Equal(Sections.Universal, elite.Section);
        Assert.Equal("Jump lieutenant", elite.Name);
        var helmets = Model(catalog, "Space Marines/Universal/Heads/Helmet Pack");
        Assert.Equal("Heads", helmets.Tag(TagKeys.Category));
    }

    [Fact]
    public void Kits_and_pauldrons_are_universal_categories()
    {
        _library.File("Space Marines/Universal/Kits/Primaris Builder/Legs/Legs_1A.stl");
        _library.File("Space Marines/Universal/Kits/FOBOS GUY/fobos guy body.stl");
        _library.File("Space Marines/Universal/Pauldrons/RG Heavy pads/Gravis Pads/RG Pad Gravis.stl");
        _library.File("Space Marines/Raven Guard/Pauldrons/Raven pads/raven pad.stl");

        var catalog = Scan();

        // each kit is its own model, not one "Kits" model holding every kit
        Assert.Equal("Kits", Model(catalog, "Space Marines/Universal/Kits/Primaris Builder").Tag(TagKeys.Category));
        Assert.Equal("Kits", Model(catalog, "Space Marines/Universal/Kits/FOBOS GUY").Tag(TagKeys.Category));
        Assert.Equal("Pauldrons", Model(catalog, "Space Marines/Universal/Pauldrons/RG Heavy pads").Tag(TagKeys.Category));
        Assert.Equal("Pauldrons", Model(catalog, "Space Marines/Raven Guard/Pauldrons/Raven pads").Tag(TagKeys.Category));
    }

    [Fact]
    public void Other_factions_and_tools_get_their_own_sections()
    {
        _library.File("Adeptus Custodes/Golden Warden/warden/axe_fix.stl");
        _library.File("Adeptus Custodes/Golden Warden/supported/axe.lys", new byte[] { 1 });
        _library.File("Hobby Tools/Paint+Rack.3mf", new byte[] { 1, 2, 3 });

        var catalog = Scan();

        var kitten = Model(catalog, "Adeptus Custodes/Golden Warden");
        Assert.Equal(Sections.Faction, kitten.Section);
        Assert.Equal("Adeptus Custodes", kitten.Tag(TagKeys.Faction));
        Assert.Single(kitten.Parts);
        Assert.Single(kitten.Attachments);
        var rack = Model(catalog, "Hobby Tools/Paint+Rack.3mf");
        Assert.Equal(Sections.Tools, rack.Section);
        Assert.Equal("Paint Rack", rack.Name);
    }

    [Fact]
    public void Faction_kit_with_heads_and_weapons_subfolders_stays_one_model()
    {
        _library.File("Adeptus Custodes/Warden Kit/body.stl");
        _library.File("Adeptus Custodes/Warden Kit/Heads/head 1.stl");
        _library.File("Adeptus Custodes/Warden Kit/Weapons/spear.stl");

        var catalog = Scan();

        var kit = Assert.Single(catalog.Models);
        Assert.Equal("Adeptus Custodes/Warden Kit", kit.RelativePath);
        Assert.Equal(3, kit.Parts.Count);
    }

    [Fact]
    public void Layout_with_a_list_defined_twice_is_rejected()
    {
        Assert.Throws<FormatException>(() => LibraryLayout.Parse("""
            { "lists": { "a": ["x"], "A": ["y"] }, "rules": [ { "pattern": "{faction}/{model}" } ] }
            """));
    }

    [Fact]
    public void Model_files_outside_any_model_are_listed_as_unsorted_and_other_files_ignored()
    {
        _library.File("stray.stl");
        _library.File("Space Marines/Raven Guard/Named Characters/index.md", new byte[] { 1 });
        _library.File("Space Marines/Raven Guard/Named Characters/Ithren Sol/Neo/a.stl");

        var catalog = Scan();

        var unsorted = Assert.Single(catalog.Models, m => m.Section == Sections.Unsorted);
        Assert.Equal("stray", Assert.Single(unsorted.Parts).Name);
        Assert.Equal(2, catalog.Models.Count);
    }

    [Fact]
    public void Main_part_is_the_full_model_or_else_the_biggest_stl()
    {
        var big = StlFiles.Binary(StlFiles.Terrain(20));
        _library.File("Hobby Tools/Rack/small.stl");
        _library.File("Hobby Tools/Rack/large piece.stl", big);
        _library.File("Hobby Tools/Rack/plate.3mf", new byte[100]);
        _library.File("Hobby Tools/Kingy/King [Complete miniature].stl");
        _library.File("Hobby Tools/Kingy/King [Body].stl", big);
        _library.File("Hobby Tools/Hero/torso.stl");
        _library.File("Hobby Tools/Hero/left hand with sword.stl", big);

        var catalog = Scan();

        Assert.Equal("large piece", Model(catalog, "Hobby Tools/Rack").MainPart!.Name);
        Assert.Equal(PartType.FullModel, Model(catalog, "Hobby Tools/Kingy").MainPart!.Type);
        Assert.Equal("torso", Model(catalog, "Hobby Tools/Hero").MainPart!.Name);
    }

    [Fact]
    public void Missing_root_gives_a_warning_not_an_exception()
    {
        var catalog = new LibraryScanner(LibraryLayout.Default()).Scan(new[] { Path.Combine(_library.Path, "nope") });

        Assert.Empty(catalog.Models);
        Assert.Single(catalog.Warnings);
    }

    [Fact]
    public void Custom_layout_can_reorganise_without_moving_files()
    {
        _library.File("Minis/Necrons/Overlord/body.stl");
        var layout = LibraryLayout.Parse("""
            { "rules": [ { "pattern": "Minis/{faction}/{model}", "tags": { "section": "faction" } } ] }
            """);

        var catalog = new LibraryScanner(layout).Scan(new[] { _library.Path });

        var overlord = Assert.Single(catalog.Models);
        Assert.Equal("Necrons", overlord.Tag(TagKeys.Faction));
    }

    [Fact]
    public void Layout_with_unknown_list_is_rejected()
    {
        Assert.Throws<FormatException>(() => LibraryLayout.Parse("""
            { "rules": [ { "pattern": "{faction}/{category:nope}/{model}" } ] }
            """));
    }
}
