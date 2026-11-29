using System.Numerics;
using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Tests;

public sealed class BasePlacementTests
{
    [Fact]
    public void The_base_top_centre_meets_the_bottom_centre_of_the_figure()
    {
        var figure = new PartBounds("figure", new Vector3(-10, -9, 0), new Vector3(10, 9, 48));
        var baseBounds = new PartBounds("base", new Vector3(-126, -135, 0), new Vector3(-94, -103, 4));

        var shift = BasePlacement.ShiftFor(figure, baseBounds);

        Assert.Equal(new Vector3(110, 119, -4), shift);
    }

    [Fact]
    public void The_footprint_is_what_stands_on_the_ground()
    {
        // two feet at x -6..6, a spear reaching far out at x 40 higher up
        var points = new[]
        {
            new Vector3(-6, -2, 0), new Vector3(-2, 2, 0.5f), new Vector3(2, -2, 0.2f), new Vector3(6, 2, 1),
            new Vector3(0, 0, 20), new Vector3(40, 0, 30),
        };

        var footprint = BasePlacement.Footprint(points);

        Assert.Equal(-6, footprint.Min.X);
        Assert.Equal(6, footprint.Max.X);
        Assert.Equal(0, footprint.Min.Z);
        Assert.Equal(new Vector3(0, 0, -4), BasePlacement.ShiftFor(footprint, new PartBounds("base", new Vector3(-16, -16, 0), new Vector3(16, 16, 4))));
    }

    [Fact]
    public void World_bounds_follow_a_turn_and_a_move()
    {
        var local = new PartBounds("arm", new Vector3(0, 0, 0), new Vector3(10, 2, 4));
        var world = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(5, 0, 1);

        var box = BasePlacement.WorldBounds(local, world);

        Assert.Equal(3, box.Min.X, 3);
        Assert.Equal(5, box.Max.X, 3);
        Assert.Equal(0, box.Min.Y, 3);
        Assert.Equal(10, box.Max.Y, 3);
        Assert.Equal(1, box.Min.Z, 3);
        Assert.Equal(5, box.Max.Z, 3);
    }

    [Fact]
    public void Union_holds_every_box()
    {
        var union = BasePlacement.Union(new[]
        {
            new PartBounds("a", new Vector3(0, 0, 0), new Vector3(1, 1, 1)),
            new PartBounds("b", new Vector3(-2, 3, -1), new Vector3(0, 4, 0)),
        });

        Assert.Equal(new Vector3(-2, 0, -1), union.Min);
        Assert.Equal(new Vector3(1, 4, 1), union.Max);
    }
}
