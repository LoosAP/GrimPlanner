using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;

namespace GrimPlanner.Core.Tests;

public sealed class BuildStarterTests : IDisposable
{
    private readonly TempFolder _library = new();
    private readonly Dictionary<string, PartBounds> _bounds = new(StringComparer.OrdinalIgnoreCase);

    public void Dispose() => _library.Dispose();

    private void Part(string relative, float cx, float cy, float cz, float size, int bytes = 1000)
    {
        var path = _library.File(relative, new byte[bytes]);
        var half = new Vector3(size / 2);
        var centre = new Vector3(cx, cy, cz);
        _bounds[path] = new PartBounds(relative, centre - half, centre + half);
    }

    private void PartBox(string relative, Vector3 min, Vector3 max, int bytes = 1000)
    {
        var path = _library.File(relative, new byte[bytes]);
        _bounds[path] = new PartBounds(relative, min, max);
    }

    /// <summary>The Malum Caedo "Boltgun" loadout as measured: in place, except the left arm and its chainsword 9 mm off.</summary>
    private void MalumBoltgun()
    {
        PartBox("Hobby Tools/Malum/Boltgun/FixedBodyFullFINAL.stl", new(-23, -18, 0), new(0, 10, 35), bytes: 9000);
        PartBox("Hobby Tools/Malum/Boltgun/BeakyHelm.stl", new(-9, -10, 30), new(-2, -1, 39));
        PartBox("Hobby Tools/Malum/Boltgun/BackPack.stl", new(-16, 0, 24), new(3, 8, 40));
        PartBox("Hobby Tools/Malum/Boltgun/LeftVetPauldron.stl", new(-1, -7, 24), new(7, 4, 34));
        PartBox("Hobby Tools/Malum/Boltgun/RightVetPauldron.stl", new(-18, -11, 25), new(-11, -1, 35));
        PartBox("Hobby Tools/Malum/Boltgun/RightArmVet.stl", new(-17, -15, 26), new(-11, -2, 33));
        PartBox("Hobby Tools/Malum/Boltgun/Boltgun.stl", new(-18, -31, 25), new(-13, -15, 36));
        PartBox("Hobby Tools/Malum/Boltgun/LeftArmVet2.0.stl", new(11, -6, 19), new(19, 2, 32));
        PartBox("Hobby Tools/Malum/Boltgun/FixedChainsaw.stl", new(5, -27, 5), new(10, 7, 21));
    }

    private ModelEntry Model() =>
        Assert.Single(new LibraryScanner(LibraryLayout.Default()).Scan(new[] { _library.Path }).Models);

    private BuildStarter.Result Start() =>
        BuildStarter.Start(Model(), path => _bounds[path], path => "key:" + Path.GetFileName(path));

    [Fact]
    public void Picks_the_first_loadout_that_is_in_assembled_pose()
    {
        // "Heavy" holds a body exported far away (like a print layout); "Bolter" is in place
        Part("Hobby Tools/Kit/Heavy/body seals.stl", -43, 0, 17, 30, bytes: 5000);
        Part("Hobby Tools/Kit/Heavy/head.stl", -5, -5, 34, 8);
        Part("Hobby Tools/Kit/Bolter/body.stl", -11, -4, 17, 30, bytes: 4000);
        Part("Hobby Tools/Kit/Bolter/head.stl", -5, -5, 34, 8);
        Part("Hobby Tools/Kit/Bolter/left arm.stl", 6, -1, 26, 10);

        var result = Start();

        Assert.Equal(KitLayout.AssembledPose, result.Layout);
        Assert.Equal("Bolter", result.Loadout);
        Assert.Equal(3, result.Build.Nodes.Count);
        Assert.Equal("body", result.Build.Root!.Name);
        Assert.All(result.Build.Nodes.Where(n => n != result.Build.Root), n => Assert.Equal(result.Build.Root!.Id, n.ParentId));
    }

    [Fact]
    public void Print_layout_starts_with_the_main_part_alone()
    {
        Part("Hobby Tools/Kit/body.stl", 0, 0, 7, 14, bytes: 5000);
        Part("Hobby Tools/Kit/left arm.stl", 184, -13, 26, 9);
        Part("Hobby Tools/Kit/shoulder pad.stl", 19, -27, 154, 10);

        var result = Start();

        Assert.Equal(KitLayout.PrintLayout, result.Layout);
        var root = Assert.Single(result.Build.Nodes);
        Assert.Equal("body", root.Name);
        Assert.Equal("key:body.stl", root.PartKey);
        Assert.Equal("Hobby Tools/Kit", result.Build.ModelId);
    }

    [Fact]
    public void Complete_figure_is_used_alone()
    {
        Part("Hobby Tools/King/King [Complete miniature].stl", 0, 0, 20, 40, bytes: 9000);
        Part("Hobby Tools/King/King [Body].stl", 0, 0, 22, 30);
        Part("Hobby Tools/King/King [Hand with Scepter].stl", 8, 0, 30, 10);

        var result = Start();

        var root = Assert.Single(result.Build.Nodes);
        Assert.Equal(PartType.FullModel, PartClassifier.Classify(root.Name + ".stl", "").Type);
    }

    [Fact]
    public void Lists_the_loadouts_in_the_order_they_are_tried()
    {
        Part("Hobby Tools/Kit/Heavy/body seals.stl", -43, 0, 17, 30, bytes: 5000);
        Part("Hobby Tools/Kit/Bolter/body.stl", -11, -4, 17, 30, bytes: 4000);
        Part("Hobby Tools/Kit/Assault/body.stl", -11, -4, 17, 30, bytes: 3000);

        // the main part (largest body) is in "Heavy", so it comes first; the rest by name
        Assert.Equal(new[] { "Heavy", "Assault", "Bolter" }, BuildStarter.Loadouts(Model()));
    }

    [Fact]
    public void A_chosen_loadout_is_the_only_one_tried()
    {
        Part("Hobby Tools/Kit/Heavy/body seals.stl", -43, 0, 17, 30, bytes: 5000);
        Part("Hobby Tools/Kit/Heavy/head.stl", -5, -5, 34, 8);
        Part("Hobby Tools/Kit/Bolter/body.stl", -11, -4, 17, 30, bytes: 4000);
        Part("Hobby Tools/Kit/Bolter/head.stl", -5, -5, 34, 8);

        var heavy = BuildStarter.Start(Model(), path => _bounds[path], path => "key:" + Path.GetFileName(path), default, "Heavy");

        // Heavy is laid out for printing: it starts with its own body, not with another loadout's parts
        Assert.Equal(KitLayout.PrintLayout, heavy.Layout);
        Assert.Equal("Heavy", heavy.Loadout);
        Assert.Equal("body seals", Assert.Single(heavy.Build.Nodes).Name);
        Assert.Throws<ArgumentException>(() => BuildStarter.Start(Model(), path => _bounds[path], path => "key:" + Path.GetFileName(path), default, "Missing"));
    }

    [Fact]
    public void Folders_of_extra_parts_are_not_loadouts()
    {
        // like Primaris Builder: a torso at the root, then folders of arms, weapons and legs to pick from
        Part("Hobby Tools/Kit/torso.stl", 0, 0, 38, 14, bytes: 5000);
        Part("Hobby Tools/Kit/Arms/arm left.stl", 0, 0, 8, 12);
        Part("Hobby Tools/Kit/Weapons/bolt rifle.stl", 0, 0, 0, 20);
        Part("Hobby Tools/Kit/Legs/legs 1.stl", 0, 0, 13, 27);

        Assert.Equal(new[] { "" }, BuildStarter.Loadouts(Model()));
        Assert.Throws<ArgumentException>(() => BuildStarter.Start(Model(), path => _bounds[path], path => "key:" + Path.GetFileName(path), default, "Arms"));
    }

    [Fact]
    public void A_chosen_print_layout_loadout_starts_with_its_own_body()
    {
        Part("Hobby Tools/Kit/Heavy/body seals.stl", -43, 0, 17, 30, bytes: 5000);
        Part("Hobby Tools/Kit/Melta/body.stl", 0, 0, 17, 30, bytes: 4000);
        Part("Hobby Tools/Kit/Melta/melta arms.stl", -60, -20, 25, 20);

        var melta = BuildStarter.Start(Model(), path => _bounds[path], path => "key:" + Path.GetFileName(path), default, "Melta");

        Assert.Equal(KitLayout.PrintLayout, melta.Layout);
        Assert.Equal("body", Assert.Single(melta.Build.Nodes).Name);
    }

    [Fact]
    public void A_loadout_with_a_few_parts_elsewhere_builds_the_rest_and_names_them()
    {
        MalumBoltgun();

        var result = Start();

        Assert.Equal(KitLayout.AssembledPose, result.Layout);
        Assert.Equal(7, result.Build.Nodes.Count);
        Assert.Equal("FixedBodyFullFINAL", result.Build.Root!.Name);
        Assert.Equal(new[] { "FixedChainsaw", "LeftArmVet2.0" }, result.LeftOut.OrderBy(n => n));
    }

    [Fact]
    public void Core_group_needs_three_parts_around_the_anchor_and_something_left_out()
    {
        var body = new PartBounds("body", new Vector3(0, 0, 0), new Vector3(10, 10, 30));
        var head = new PartBounds("head", new Vector3(3, 3, 29), new Vector3(7, 7, 35));
        var arm = new PartBounds("arm", new Vector3(9, 3, 18), new Vector3(14, 7, 28));
        var far = new PartBounds("far", new Vector3(60, 0, 0), new Vector3(70, 10, 10));

        Assert.Equal(new[] { 0, 1, 2 }, KitLayoutDetector.CoreGroup(new[] { body, head, arm, far }));
        Assert.Null(KitLayoutDetector.CoreGroup(new[] { body, head, far }));          // only two in the group
        Assert.Null(KitLayoutDetector.CoreGroup(new[] { body, head, arm }));          // nothing left out: the whole loadout decides
        Assert.Null(KitLayoutDetector.CoreGroup(new[] { far, body, head, arm }));     // the anchor is the stray one
        // a print layout where three parts touch by chance and four lie apart: under half, no core
        var apart = Enumerable.Range(1, 4).Select(i => new PartBounds("bit" + i, new Vector3(60 * i, 0, 0), new Vector3(60 * i + 8, 8, 8)));
        Assert.Null(KitLayoutDetector.CoreGroup(new[] { body, head, arm }.Concat(apart).ToList()));
    }

    [Fact]
    public void Named_alternatives_and_optional_parts_are_left_out_and_named()
    {
        // like the Imperial General kit: everything in place, but capes A/B/C are one choice
        Part("Hobby Tools/General/HIP.stl", 0, 0, 20, 30, bytes: 9000);
        Part("Hobby Tools/General/CAPE A.stl", 0, 8, 30, 20);
        Part("Hobby Tools/General/CAPE B.stl", 0, 9, 31, 22);
        Part("Hobby Tools/General/CAPE C.stl", 0, 10, 29, 21);
        Part("Hobby Tools/General/CAPE WHOLE (OPTIONAL).stl", 0, 9, 30, 24);
        Part("Hobby Tools/General/HEAD MASK.stl", 0, 0, 38, 8);

        var result = Start();

        Assert.Equal(KitLayout.AssembledPose, result.Layout);
        Assert.Equal(new[] { "CAPE A", "HEAD MASK", "HIP" }, result.Build.Nodes.Select(n => n.Name).OrderBy(n => n));
        Assert.Equal(new[] { "CAPE B", "CAPE C", "CAPE WHOLE (OPTIONAL)" }, result.LeftOut.OrderBy(n => n));
    }

    [Theory]
    [InlineData("CAPE B.stl", "cape")]
    [InlineData("HAND RIGHT C.stl", "hand right")]
    [InlineData("Legs_1A_RESIZED.stl", "legs 1a resized")]
    [InlineData("helmet 2.stl", "helmet")]
    [InlineData("Arm_nohandA_L.stl", "arm nohanda l")]
    [InlineData("LEG LEFT A.stl", "leg left")]
    public void Variant_letters_and_numbers_name_one_family(string file, string family)
    {
        Assert.Equal(family, KitLayoutDetector.Family(file));
    }

    [Fact]
    public void Numbered_pieces_side_by_side_are_both_placed()
    {
        // "right arm 1" and "right arm 2" are two pieces of one arm: they touch, they don't overlap
        Part("Hobby Tools/Rider/body.stl", 0, 0, 20, 30, bytes: 9000);
        Part("Hobby Tools/Rider/right arm 1.stl", -18, 0, 28, 8);
        Part("Hobby Tools/Rider/right arm 2.stl", -24, 0, 22, 6);

        var result = Start();

        Assert.Equal(3, result.Build.Nodes.Count);
        Assert.Empty(result.LeftOut);
    }
}
