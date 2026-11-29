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
}
