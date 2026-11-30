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
}
