using System.Numerics;
using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Tests;

/// <summary>Boxes taken from real kits measured in the library (rounded), see KitLayoutDetector.</summary>
public sealed class KitLayoutTests
{
    private static PartBounds Box(string name, float cx, float cy, float cz, float sx, float sy, float sz) =>
        new(name, new Vector3(cx - sx / 2, cy - sy / 2, cz - sz / 2), new Vector3(cx + sx / 2, cy + sy / 2, cz + sz / 2));

    [Fact]
    public void Kit_exported_in_place_is_an_assembled_pose()
    {
        var parts = new[]
        {
            Box("body", -11.6f, -4, 17.4f, 22.9f, 27.7f, 34.7f),
            Box("helm", -5.5f, -5.6f, 34.5f, 7.2f, 9.6f, 8.4f),
            Box("backpack", -6.4f, 4.1f, 31.7f, 18.3f, 7.7f, 16),
            Box("left arm", 15.1f, -1.5f, 25.7f, 8.7f, 8, 12.9f),
            Box("right arm", -14, -8.6f, 29.3f, 6.6f, 13, 7),
            Box("boltgun", -15.7f, -23, 30.6f, 4.8f, 16.6f, 11.5f),
        };

        Assert.Equal(KitLayout.AssembledPose, KitLayoutDetector.Detect(parts));
    }

    [Fact]
    public void Parts_spread_for_printing_are_a_print_layout()
    {
        var parts = new[]
        {
            Box("body", -0.2f, 1.5f, 6.3f, 11.9f, 13.6f, 14),
            Box("left pad", 19.2f, -27.5f, 154.6f, 11.4f, 5.6f, 9.4f),
            Box("arm", 184.4f, -12.9f, 26.5f, 9.6f, 8.5f, 8),
            Box("assault arm", 82, -9.5f, 62.9f, 9.6f, 8.8f, 7.8f),
            Box("head", 0, 3.7f, 33, 6.7f, 9.2f, 7.7f),
        };

        Assert.Equal(KitLayout.PrintLayout, KitLayoutDetector.Detect(parts));
    }

    [Fact]
    public void Parts_each_centred_on_the_origin_carry_no_placement()
    {
        var parts = new[]
        {
            Box("arm a", 0, 0, 7.8f, 7.4f, 11.2f, 12.4f),
            Box("arm b", 0, 0, 8.8f, 7.4f, 7.8f, 13.9f),
            Box("arm c", 0, 0, 5.5f, 13.9f, 13.2f, 8.6f),
            Box("holster", -32.9f, 7.7f, 1.6f, 7, 9.5f, 2.9f),
        };

        Assert.Equal(KitLayout.PrintLayout, KitLayoutDetector.Detect(parts.Take(3).ToList()));
    }

    [Fact]
    public void Alternative_parts_in_the_same_place_are_not_placed_twice()
    {
        var parts = new[]
        {
            Box("torso", 0, 0, 20, 36, 39, 42),
            Box("torso alt", 0, 0, 20.2f, 36, 39, 42.1f),
            Box("head", 0, -2, 44, 7, 8, 8),
            Box("head alt", 0, -2, 44, 7, 8.2f, 8),
            Box("bolter", 16, -20, 30, 11, 18, 10),
        };

        Assert.Equal(new[] { 0, 2, 4 }, KitLayoutDetector.PartsToPlace(parts));
    }

    [Fact]
    public void Auto_place_takes_only_a_complete_figure_or_an_assembled_loadout()
    {
        var assembled = new[] { Box("body", 0, 0, 17, 22, 27, 34), Box("helm", 0, -1, 34, 7, 9, 8), Box("arm", 12, 0, 26, 8, 8, 12) };
        var spread = new[] { Box("body", 0, 0, 7, 12, 13, 14), Box("arm", 184, -13, 26, 9, 8, 8), Box("pad", 19, -27, 154, 11, 5, 9) };

        Assert.Equal(new[] { 0, 1, 2 }, KitLayoutDetector.AutoPlace(assembled, mainIsCompleteFigure: false));
        Assert.Equal(new[] { 0 }, KitLayoutDetector.AutoPlace(assembled, mainIsCompleteFigure: true));
        Assert.Equal(new[] { 0 }, KitLayoutDetector.AutoPlace(spread, mainIsCompleteFigure: false));
        Assert.Empty(KitLayoutDetector.AutoPlace(Array.Empty<PartBounds>(), false));
    }

    [Fact]
    public void Single_part_counts_as_assembled()
    {
        Assert.Equal(KitLayout.AssembledPose, KitLayoutDetector.Detect(new[] { Box("mini", 0, 0, 10, 10, 10, 20) }));
    }
}
