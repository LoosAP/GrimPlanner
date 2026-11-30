using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Tests;

public sealed class PartClassifierTests
{
    [Theory]
    [InlineData("head hero2.stl", "", PartType.Head)]
    [InlineData("BeakyHelm.stl", "", PartType.Head)]
    [InlineData("scout left arm with knife.stl", "", PartType.Arm)]
    [InlineData("Arm_nohand2A_L.stl", "Marine Builder/Arms", PartType.Arm)]
    [InlineData("HeavyBolter.stl", "Captain/Arms&Weapons/Guns", PartType.Weapon)]
    [InlineData("black sword gladius.stl", "", PartType.Weapon)]
    [InlineData("RG Pad.stl", "", PartType.Pauldron)]
    [InlineData("comms pack.stl", "", PartType.Backpack)]
    [InlineData("neo kill pack ashen.stl", "", PartType.Backpack)]
    [InlineData("Jet_Pack_Whole.stl", "", PartType.Backpack)]
    [InlineData("pack banner.stl", "", PartType.Decoration)]
    [InlineData("heads pack 2.stl", "", PartType.Head)]
    [InlineData("pack 3.stl", "Shoulder pads", PartType.Pauldron)]
    [InlineData("1.stl", "January Pack", PartType.Other)]
    [InlineData("sprue.stl", "Bonus packs", PartType.Other)]
    [InlineData("scout backpack.stl", "", PartType.Backpack)]
    [InlineData("Jump Pack L.stl", "", PartType.Backpack)]
    [InlineData("body and legs with base.stl", "", PartType.Body)]
    [InlineData("Stone_King_[Base_with_Footprints].stl", "", PartType.Base)]
    [InlineData("Stone_King_[Complete_miniature].stl", "", PartType.FullModel)]
    [InlineData("Storm Shield 3.stl", "", PartType.Shield)]
    [InlineData("Calf L.stl", "Walker/Supported Parts", PartType.Other)]
    [InlineData("x12.stl", "heads", PartType.Head)]
    [InlineData("Tolaedus.stl", "", PartType.Other)]
    [InlineData("Hound_Turbolaser_Solid.stl", "", PartType.Weapon)]
    [InlineData("CARAPACE LEFT SIDE (OPTIONAL).stl", "", PartType.Body)]
    [InlineData("HIP ARMOUR.stl", "", PartType.Legs)]
    [InlineData("plume (2).stl", "export", PartType.Decoration)]
    [InlineData("CAPE WHOLE (OPTIONAL).stl", "", PartType.Decoration)]
    public void Classifies_by_name_then_folder(string file, string folder, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, folder).Type);
    }

    [Theory]
    [InlineData("32x32.stl", "", "bases-all-sizes", "Bases & Bits", PartType.Base)]
    [InlineData("h-plain-top1-skull1 (repaired).stl", "RGhead", "RG Beaky prime era", "Heads", PartType.Head)]
    [InlineData("h-plain-top1.stl", "rghead2", "RG Beaky prime era (Raptors)", "Successors", PartType.Head)]
    [InlineData("Shield_RG Neo Indom Base_01.stl", "RG Crux 0.3.2", "RG Heavy Crux Pads", "Pauldrons", PartType.Pauldron)]
    [InlineData("EL1.stl", "", "purity-seals-brexit", "Bases & Bits", PartType.Decoration)]
    [InlineData("Feather1 gem.stl", "RG access set", "RG Accessories Set", "Bases & Bits", PartType.Other)]
    [InlineData("wulfen_pack.stl", "", "wolf-head-power-pack", "", PartType.Backpack)]
    [InlineData("x1.stl", "", "wolf-head-power-pack", "", PartType.Other)]
    [InlineData("pack.stl", "", "Odds", "Heads", PartType.Head)]
    [InlineData("x1.stl", "", "Raven jump pack", "", PartType.Backpack)]
    [InlineData("plume.stl", "", "Odds", "Bases & Bits", PartType.Decoration)]
    [InlineData("left arm skull.stl", "", "Odds", "Heads", PartType.Arm)]
    [InlineData("new banner no topper.stl", "", "Banners", "Decoration", PartType.Base)]
    [InlineData("base 25mm.stl", "", "Odds", "Heads", PartType.Base)]
    [InlineData("Storm Shield 3.stl", "", "Odds", "Weapons & Shields", PartType.Shield)]
    [InlineData("x1.stl", "", "Odds", "Weapons & Shields", PartType.Other)]
    [InlineData("x1.stl", "", "Odds", "Torsos, Legs & Pauldrons", PartType.Other)]
    [InlineData("x1.stl", "", "Odds", "Hands & Arms", PartType.Arm)]
    [InlineData("x1.stl", "", "Fulcrum Cannon Neo", "Vehicle Weapons", PartType.Weapon)]
    public void Model_name_and_category_help_when_the_file_name_does_not(string file, string folder, string model, string category, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, folder, model, category).Type);
    }

    [Theory]
    [InlineData("RGhead2.stl", PartType.Head)]
    [InlineData("RG pad.stl", PartType.Pauldron)]
    [InlineData("RGpad.stl", PartType.Pauldron)]
    [InlineData("rgb lamp.stl", PartType.Other)]
    [InlineData("RGandALL logo.stl", PartType.Other)]
    public void Glued_rg_prefix_is_taken_off_known_words_only(string file, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, "").Type);
    }

    [Fact]
    public void Weapon_words_are_kept_as_keywords_even_on_arms()
    {
        var (type, keywords) = PartClassifier.Classify("right arm plasma pistol.stl", "");

        Assert.Equal(PartType.Arm, type);
        Assert.Contains("plasma", keywords);
        Assert.Contains("pistol", keywords);
    }

    [Theory]
    [InlineData("shin_L.stl", PartType.Legs)]
    [InlineData("shins left.stl", PartType.Legs)]
    [InlineData("hunter_killer.stl", PartType.Weapon)]
    [InlineData("missiles.stl", PartType.Weapon)]
    [InlineData("Jet_bike_Captain_Salvo.stl", PartType.Vehicle)]
    [InlineData("_Jet_bike_1.stl", PartType.Vehicle)]
    [InlineData("jetbikes.stl", PartType.Vehicle)]
    [InlineData("bike back.stl", PartType.Vehicle)]
    [InlineData("Jet_bike_Helm.stl", PartType.Head)]
    [InlineData("Jet_bike_R_Arm.stl", PartType.Arm)]
    [InlineData("Soukhounou biker body.stl", PartType.Body)]
    [InlineData("raven icon backwards.stl", PartType.Decoration)]
    [InlineData("The_Teeth_of_Terra_-_Handless.stl", PartType.Weapon)]
    [InlineData("The_Teeth_of_Terra_2_Left_hand.stl", PartType.Arm)]
    [InlineData("multimelta.stl", PartType.Weapon)]
    [InlineData("banetrike combiplasma.stl", PartType.Weapon)]
    [InlineData("fleshborer2.stl", PartType.Weapon)]
    [InlineData("spikerifle1.stl", PartType.Weapon)]
    [InlineData("spine1.stl", PartType.Other)]
    public void Reads_shins_missiles_bikes_and_handless_weapons(string file, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, "").Type);
    }

    [Theory]
    [InlineData("1.stl", "Angry Dinosaur with Guns (j4roid)", PartType.Other)]
    [InlineData("spine1.stl", "Angry Dinosaur with Guns (j4roid)", PartType.Other)]
    [InlineData("x1.stl", "Gun Shaker Bottle", PartType.Other)]
    [InlineData("x1.stl", "Shoulder pads", PartType.Pauldron)]
    [InlineData("x1.stl", "Heads 2", PartType.Head)]
    [InlineData("x1.stl", "RG Heavy pads", PartType.Pauldron)]
    [InlineData("x1.stl", "Gravis Heads (marta_PunkGirl)", PartType.Head)]
    [InlineData("x1.stl", "Helmet Pack", PartType.Head)]
    [InlineData("x1.stl", "Set of heads", PartType.Head)]
    [InlineData("0-1.stl", "RG deredeo hull upgrades1", PartType.Vehicle)]
    [InlineData("x1.stl", "bases-all-sizes", PartType.Base)]
    [InlineData("x1.stl", "dreadnought", PartType.Vehicle)]
    public void Model_name_gives_a_type_only_when_its_head_names_one(string file, string model, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, "", model).Type);
    }

    [Theory]
    [InlineData("Angry Dinosaur with Guns (j4roid)", null)]
    [InlineData("Gun Shaker Bottle", null)]
    [InlineData("Shoulder pads", PartType.Pauldron)]
    [InlineData("purity-seals-brexit", PartType.Decoration)]
    [InlineData("Raven jump pack", PartType.Backpack)]
    [InlineData("Box of bits", null)]
    [InlineData("Malum-Caedo-v1.1", null)]
    public void Head_type_of_a_model_name(string model, PartType? expected)
    {
        Assert.Equal(expected, PartClassifier.HeadType(model));
    }

    [Fact]
    public void Hobby_tools_get_no_part_type()
    {
        var (type, keywords) = PartClassifier.Classify("Gun+Shaker+Bottle.3mf", "", "Gun+Shaker+Bottle", "", Sections.Tools);

        Assert.Equal(PartType.Other, type);
        Assert.Empty(keywords);
        Assert.Equal(PartType.Weapon, PartClassifier.Classify("Gun+Shaker+Bottle.3mf", "").Type);
    }

    [Theory]
    [InlineData("Malum Caedo.stl", "Whole")]
    [InlineData("body.stl", "assembled")]
    [InlineData("Malum Caedo.stl", "COMPLETE")]
    public void Whole_assembled_or_complete_folder_holds_the_full_model(string file, string folder)
    {
        Assert.Equal(PartType.FullModel, PartClassifier.Classify(file, folder).Type);
    }

    [Fact]
    public void Only_a_whole_folder_name_counts_not_a_word_in_a_file_or_folder()
    {
        Assert.Equal(PartType.Backpack, PartClassifier.Classify("Jet_Pack_Whole.stl", "").Type);
        Assert.Equal(PartType.Body, PartClassifier.Classify("body.stl", "Assembly").Type);
        Assert.Equal(PartType.Body, PartClassifier.Classify("body.stl", "Whole body parts").Type);
    }

    [Theory]
    [InlineData("base 32mm.stl", "Whole")]
    [InlineData("Malum base.stl", "Assembled")]
    public void A_base_in_a_whole_folder_stays_a_base(string file, string folder)
    {
        Assert.Equal(PartType.Base, PartClassifier.Classify(file, folder).Type);
    }

    [Theory]
    [InlineData("Torso_handless.stl", PartType.Body)]
    [InlineData("Legs_handless.stl", PartType.Legs)]
    [InlineData("Arm_handless.stl", PartType.Arm)]
    [InlineData("The_Teeth_of_Terra_-_Handless.stl", PartType.Weapon)]
    public void Handless_makes_a_weapon_only_when_nothing_else_names_a_type(string file, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, "").Type);
    }

    [Theory]
    [InlineData("land mine1.stl", "Soukhounou Bike Collected", "", PartType.Other)]
    [InlineData("rg mk6 stud.stl", "Soukhounou Bike Collected", "", PartType.Other)]
    [InlineData("Searchlight.stl", "Collected/Bike", "", PartType.Other)]
    [InlineData("x1.stl", "", "RG Jetbikes", PartType.Other)]
    [InlineData("bike back.stl", "Collected/Bike", "", PartType.Vehicle)]
    [InlineData("Bike_And_Rider.stl", "Build Plates", "", PartType.Vehicle)]
    [InlineData("heavy bolter.stl", "Collected/Bike", "", PartType.Weapon)]
    public void Bike_words_count_only_in_the_file_name(string file, string folder, string model, PartType expected)
    {
        Assert.Equal(expected, PartClassifier.Classify(file, folder, model).Type);
    }
}

public sealed class VariantGrouperTests
{
    private static List<PartEntry> Group(params string[] relative)
    {
        var root = Path.Combine(Path.GetTempPath(), "model");
        return VariantGrouper.Group(root, relative.Select(r => (Path.Combine(root, r.Replace('/', Path.DirectorySeparatorChar)), 10L)), "m");
    }

    [Fact]
    public void Supported_suffix_joins_the_plain_file()
    {
        var parts = Group("Grisk Warboss body.stl", "Grisk Warboss body Supported.stl", "Grisk Warboss left arm.stl");

        Assert.Equal(2, parts.Count);
        var body = parts.Single(p => p.Name == "Grisk Warboss body");
        Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported }, body.Files.Select(f => f.Kind));
        Assert.EndsWith("Grisk Warboss body.stl", body.PreferredFile.Path);
    }

    [Fact]
    public void Presupported_folder_and_prefix_join_the_plain_file()
    {
        var parts = Group(
            "Stone_King_[Body].stl",
            "Pre-supported files/PRS_Stone_King_[Body].stl");

        var part = Assert.Single(parts);
        Assert.Equal(VariantKind.Supported, part.Files[1].Kind);
    }

    [Fact]
    public void Non_supported_folder_is_the_standard_version()
    {
        var parts = Group(
            "Non-supported STLs/morvane_the_sorcerer.stl",
            "Pre-supported STLs/morvane_the_sorcerer_supported.stl");

        var part = Assert.Single(parts);
        Assert.Equal(VariantKind.Standard, part.PreferredFile.Kind);
        Assert.Contains("Non-supported", part.PreferredFile.Path);
    }

    [Fact]
    public void Unsupported_folder_and_suffix_join_their_supported_sibling()
    {
        var parts = Group(
            "Unsupported/body.stl", "Supported/body_supported.stl",
            "arm_unsupported.stl", "arm_supported.stl");

        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported }, p.Files.Select(f => f.Kind)));
    }

    [Fact]
    public void Headless_file_is_a_version_of_the_full_one()
    {
        var parts = Group("R1_Plain.stl", "R1_Plain_Hless.stl");

        var part = Assert.Single(parts);
        Assert.Equal(VariantKind.Headless, part.Files[1].Kind);
    }

    [Fact]
    public void Folders_that_only_share_a_word_stay_apart()
    {
        var parts = Group("No hand/arm.stl", "Hand/arm.stl");

        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void Slicer_files_and_images_are_not_parts()
    {
        var parts = Group("body.stl", "body.lys", "render.jpg", "notes.pdf");

        Assert.Single(parts);
    }

    private static List<PartEntry> Sized(string section, params (string Relative, long Size)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "model");
        return VariantGrouper.Group(root, files.Select(f => (Path.Combine(root, f.Relative.Replace('/', Path.DirectorySeparatorChar)), f.Size)), "m", section: section);
    }

    [Fact]
    public void Pres_prefix_in_a_misspelled_presupport_folder_is_the_supported_version()
    {
        // Dark Angels "DA Knight Shoulder Pads": 10 files, 5 parts, no "Presuport" loadout
        var parts = Group(
            "DA_shoulder_1.stl", "DA_shoulder_2.stl",
            "Presuport/PRES_DA_shoulder_1.stl", "Presuport/PRES_DA_shoulder_2.stl");

        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported }, p.Files.Select(f => f.Kind)));
        Assert.All(parts, p => Assert.Equal("", p.SubFolder));
    }

    [Theory]
    [InlineData("PRESUPORT Angels HELMETS-HEADS/PRES_helmet_1.stl", "Angels HELMETS-HEADS/helmet_1.stl")]
    [InlineData("PRESUPPORT free/PRES_torso.stl", "torso.stl")]
    [InlineData("Pre-supported bits/torso.stl", "torso.stl")]
    [InlineData("Supported/torso.stl", "torso.stl")]
    [InlineData("presupports/torso.stl", "torso.stl")]
    [InlineData("PRES torso.stl", "torso.stl")]
    public void Presupport_spellings_join_the_plain_file(string supported, string plain)
    {
        var part = Assert.Single(Group(plain, supported));

        Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported }, part.Files.Select(f => f.Kind));
        Assert.EndsWith(Path.GetFileName(plain), part.PreferredFile.Path);
    }

    [Fact]
    public void Presupported_file_without_a_plain_partner_is_its_own_supported_part()
    {
        var parts = Group("torso.stl", "PRESUPPORT free/PRES_torso.stl", "PRESUPPORT free/PRES_extra.stl");

        Assert.Equal(2, parts.Count);
        var extra = parts.Single(p => p.Name == "PRES extra");
        Assert.Equal(VariantKind.Supported, Assert.Single(extra.Files).Kind);
        Assert.Equal("PRESUPPORT free", extra.SubFolder);
    }

    [Fact]
    public void Folder_with_more_words_than_presupport_only_joins_when_nothing_plain_sits_under_those_words()
    {
        // "PRESUPPORT free/torso" pairs with "free/torso" when there is one, not with the root "torso"
        var parts = Group("torso.stl", "free/torso.stl", "PRESUPPORT free/PRES_torso.stl");

        Assert.Equal(2, parts.Count);
        var free = parts.Single(p => p.SubFolder == "free");
        Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported }, free.Files.Select(f => f.Kind));
    }

    [Fact]
    public void Alts_no_presupports_is_a_plain_folder()
    {
        var part = Assert.Single(Group("Bits/Alts no presupports/Captain Body.stl"));

        Assert.Equal(VariantKind.Standard, part.PreferredFile.Kind);
        Assert.False(VariantGrouper.IsVersionFolder("Alts no presupports"));
    }

    [Theory]
    [InlineData("Presuport", true)]
    [InlineData("PRESUPPORT", true)]
    [InlineData("Pre-supported STLs", true)]
    [InlineData("Non-supported STLs", true)]
    [InlineData("Unsupported Parts", true)]
    [InlineData("Supported", true)]
    [InlineData("100%", true)]
    [InlineData("80 %", true)]
    [InlineData("Original 100%", true)]
    [InlineData("Resized", true)]
    [InlineData("PRESUPPORT free", false)]
    [InlineData("Original", false)]
    [InlineData("Bits", false)]
    [InlineData("STL", false)]
    [InlineData("Whole", false)]
    [InlineData("Supressed Bolters Fixed", false)]
    public void Version_folders_only_name_a_version(string folder, bool expected)
    {
        Assert.Equal(expected, VariantGrouper.IsVersionFolder(folder));
    }

    [Fact]
    public void Scale_copy_next_to_the_original_is_its_scaled_version()
    {
        // the dino as first downloaded: complete figures at the root and their 100% copies in a folder
        var parts = Group(
            "1.stl", "2.stl", "head1.stl",
            "Original 100%/1.stl", "Original 100%/2.stl",
            "80%/head1.stl",
            "body.stl", "body_scaled.stl",
            "arm 80percent.stl", "arm.stl");

        Assert.Equal(5, parts.Count);
        Assert.All(parts, p => Assert.Equal(new[] { VariantKind.Standard, VariantKind.Scaled }, p.Files.Select(f => f.Kind)));
        Assert.All(parts, p => Assert.Equal("", p.SubFolder));
    }

    [Fact]
    public void Scale_copy_that_is_the_only_version_stays_standard()
    {
        var parts = Group("Legs/Legs_1A_RESIZED.stl", "Legs/Legs_1B_RESIZED.stl", "EPIC_CARNIFEX_REDUCED.stl", "100%/arm.stl", "SCALE THE BUGS down to 80percent.stl");

        Assert.Equal(5, parts.Count);
        Assert.All(parts, p => Assert.Equal(VariantKind.Standard, Assert.Single(p.Files).Kind));
        Assert.Contains(parts, p => p.Name == "Legs 1A RESIZED" && p.Type == PartType.Legs);
    }

    [Fact]
    public void Scaled_and_supported_copies_of_one_part_are_all_versions_of_it()
    {
        var part = Assert.Single(Group("body.stl", "Presuport/PRES_body.stl", "80%/body.stl"));

        Assert.Equal(new[] { VariantKind.Standard, VariantKind.Supported, VariantKind.Scaled }, part.Files.Select(f => f.Kind));
    }

    [Fact]
    public void Nameless_file_twice_the_size_of_every_named_part_is_a_complete_figure()
    {
        // "Angry Dinosaur with Guns": 1..8.stl are 23-27 MB, the biggest named part 8.4 MB
        const long Mb = 1 << 20;
        var parts = Sized(Sections.Faction,
            ("1.stl", 25 * Mb), ("2.stl", 26 * Mb), ("torso2.stl", 4 * Mb + Mb / 2), ("head1.stl", 2 * Mb),
            ("fleshborer2.stl", 8 * Mb + Mb / 2), ("spine1.stl", 4 * Mb + Mb / 2), ("tiny.stl", Mb));

        Assert.Equal(PartType.FullModel, parts.Single(p => p.Name == "1").Type);
        Assert.Equal(PartType.FullModel, parts.Single(p => p.Name == "2").Type);
        Assert.Equal(PartType.Other, parts.Single(p => p.Name == "spine1").Type);
        Assert.Equal(PartType.Weapon, parts.Single(p => p.Name == "fleshborer2").Type);
    }

    [Fact]
    public void Nameless_file_is_no_complete_figure_without_a_named_part_to_compare_with()
    {
        var parts = Sized(Sections.Faction, ("abattoir back half.stl", 4), ("abattoir front half.stl", 12), ("abattoir.stl", 36));

        Assert.All(parts, p => Assert.Equal(PartType.Other, p.Type));
    }

    [Theory]
    [InlineData(Sections.Faction, PartType.FullModel)]
    [InlineData("", PartType.FullModel)]
    [InlineData(Sections.Tools, PartType.Other)]
    [InlineData(Sections.Unsorted, PartType.Other)]
    public void The_only_file_of_a_model_is_a_complete_figure_unless_a_tool_or_unsorted(string section, PartType expected)
    {
        var part = Assert.Single(Sized(section, ("Term_SpaceBug.stl", 260), ("Term_SpaceBug_supported.stl", 300)));

        Assert.Equal(expected, part.Type);
    }

    [Fact]
    public void The_only_file_keeps_a_type_its_name_gives()
    {
        var part = Assert.Single(Sized(Sections.Faction, ("HIEROPHANT BODY SCALED.stl", 80)));

        Assert.Equal(PartType.Body, part.Type);
    }

    [Fact]
    public void Folder_with_a_size_and_other_words_holds_scale_copies_of_the_folder_without_the_size()
    {
        var part = Assert.Single(Group("Heads/helmet.stl", "Heads 80%/helmet.stl"));

        Assert.Equal(new[] { VariantKind.Standard, VariantKind.Scaled }, part.Files.Select(f => f.Kind));
        Assert.EndsWith(Path.Combine("Heads", "helmet.stl"), part.PreferredFile.Path);
        Assert.Equal("Heads", part.SubFolder);
        Assert.False(VariantGrouper.IsVersionFolder("Heads 80%"));
    }

    [Fact]
    public void Url_encoded_names_are_no_percentages()
    {
        var parts = Group("x_%C3%A9_1.stl", "x_%C2%A9_1.stl");

        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.Equal(VariantKind.Standard, Assert.Single(p.Files).Kind));
    }

    [Fact]
    public void Scale_word_inside_a_name_is_part_of_the_name()
    {
        var parts = Group("Cloak.stl", "Scaled Cloak.stl", "Reduced plume.stl", "plume.stl");

        Assert.Equal(4, parts.Count);
        Assert.All(parts, p => Assert.Equal(VariantKind.Standard, Assert.Single(p.Files).Kind));
    }

    [Fact]
    public void Scale_word_before_a_version_word_still_ends_the_name()
    {
        var part = Assert.Single(Group("Legs_1A.stl", "Legs_1A_RESIZED_supported.stl"));

        Assert.Equal(VariantKind.Scaled, part.Files[1].Kind);
    }

    [Theory]
    [InlineData("base 32mm.stl")]
    [InlineData("track.stl")]
    [InlineData("hull.stl")]
    public void Bases_and_vehicle_parts_are_no_yardstick_for_a_complete_figure(string named)
    {
        var parts = Sized(Sections.Faction, ("1.stl", 50), ("2.stl", 50), ("3.stl", 50), (named, 10));

        Assert.All(parts.Where(p => p.Name.Length == 1), p => Assert.Equal(PartType.Other, p.Type));
    }

    [Fact]
    public void Nameless_file_in_a_model_with_a_vehicle_is_no_complete_figure()
    {
        // Firstborn Beef on Hog: "Build Plates/Sidecar_And_HB.stl" (60 MB) next to the bike and rider parts of 12 MB at most
        var parts = Sized(Sections.Universal,
            ("Build Plates/Sidecar_And_HB.stl", 60), ("STL/Bike/AB_Bike_r.obj", 21),
            ("STL/Rider Parts/AB_Legs_Uncut_r.obj", 12), ("STL/Rider Parts/AB_Rider_Torso_r.obj", 2));

        Assert.Equal(PartType.Other, parts.Single(p => p.Name == "Sidecar And HB").Type);
    }

    [Fact]
    public void A_lone_plate_is_still_the_only_file_of_its_model()
    {
        var part = Assert.Single(Sized(Sections.Faction, ("Templar Plate.stl", 60)));

        Assert.Equal(PartType.FullModel, part.Type);
    }

    [Fact]
    public void A_name_of_only_a_scale_word_is_the_name()
    {
        var parts = Group("Resized.stl", "Reduced.stl", "a/Scaled_supported.stl");

        Assert.Equal(new[] { "Reduced", "Resized", "Scaled supported" }, parts.Select(p => p.Name).OrderBy(n => n));
        Assert.All(parts.Where(p => p.Name != "Scaled supported"), p => Assert.Equal(VariantKind.Standard, Assert.Single(p.Files).Kind));
    }
}
