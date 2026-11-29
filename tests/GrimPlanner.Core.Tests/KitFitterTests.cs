using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class KitFitterTests
{
    /// <summary>A box whose faces are split into a fine grid, so its vertices cover the surface like a real STL.</summary>
    private static MeshData DenseBox(Vector3 min, Vector3 max, float spacing = 0.25f)
    {
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        void Face(Vector3 origin, Vector3 u, Vector3 v)
        {
            var nu = Math.Max(1, (int)MathF.Ceiling(u.Length() / spacing));
            var nv = Math.Max(1, (int)MathF.Ceiling(v.Length() / spacing));
            var start = vertices.Count;
            for (var j = 0; j <= nv; j++)
            {
                for (var i = 0; i <= nu; i++)
                {
                    vertices.Add(origin + u * (i / (float)nu) + v * (j / (float)nv));
                }
            }
            for (var j = 0; j < nv; j++)
            {
                for (var i = 0; i < nu; i++)
                {
                    var a = start + j * (nu + 1) + i;
                    indices.AddRange(new[] { a, a + 1, a + nu + 2, a, a + nu + 2, a + nu + 1 });
                }
            }
        }
        var s = max - min;
        // counter-clockwise seen from outside: u × v points out
        Face(min, new Vector3(0, s.Y, 0), new Vector3(s.X, 0, 0));                         // bottom (-Z)
        Face(min + new Vector3(0, 0, s.Z), new Vector3(s.X, 0, 0), new Vector3(0, s.Y, 0)); // top (+Z)
        Face(min, new Vector3(s.X, 0, 0), new Vector3(0, 0, s.Z));                         // front (-Y)
        Face(min + new Vector3(0, s.Y, 0), new Vector3(0, 0, s.Z), new Vector3(s.X, 0, 0)); // back (+Y)
        Face(min, new Vector3(0, 0, s.Z), new Vector3(0, s.Y, 0));                         // left (-X)
        Face(min + new Vector3(s.X, 0, 0), new Vector3(0, s.Y, 0), new Vector3(0, 0, s.Z)); // right (+X)
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }

    private static SlideResult? Slide(MeshData moving, MeshData target, Vector3 direction, float maxMm = 25f) =>
        KitFitter.Slide(KitFitter.Sample(moving, Matrix4x4.Identity), new[] { (target, Matrix4x4.Identity) }, direction, maxMm);

    [Fact]
    public void A_part_slides_until_it_sits_against_its_neighbour()
    {
        var target = DenseBox(new Vector3(0, 0, 0), new Vector3(10, 10, 10));
        var moving = DenseBox(new Vector3(20, 2, 2), new Vector3(26, 8, 8));

        var result = Slide(moving, target, -Vector3.UnitX);

        Assert.NotNull(result);
        Assert.InRange(result!.Distance, 9.5f, 10.7f);
        Assert.Equal(1, result.Touched);
        Assert.True(result.Contact > 50, $"contact {result.Contact}");
    }

    [Fact]
    public void Nothing_on_the_way_gives_no_result()
    {
        var target = DenseBox(new Vector3(0, 0, 0), new Vector3(10, 10, 10));
        var moving = DenseBox(new Vector3(20, 2, 2), new Vector3(26, 8, 8));

        Assert.Null(Slide(moving, target, Vector3.UnitX));
        Assert.Null(Slide(moving, target, -Vector3.UnitX, maxMm: 5));
    }

    [Fact]
    public void A_part_does_not_pass_through_a_plate()
    {
        // 3 mm thick: thinner than about 1.2 mm can be slid through (see KitFitter.DeepMm)
        var plate = DenseBox(new Vector3(-2, -5, -5), new Vector3(1, 15, 15));
        var moving = DenseBox(new Vector3(5, 2, 2), new Vector3(11, 8, 8));

        var result = Slide(moving, plate, -Vector3.UnitX);

        // it meets the plate after 4 mm; beyond it lies only more plate and then empty space
        Assert.NotNull(result);
        Assert.InRange(result!.Distance, 3.5f, 4.7f);
    }

    [Fact]
    public void A_coarse_neighbour_is_felt_across_its_faces()
    {
        // two triangles per face: no vertex anywhere near the middle of the face it meets
        var coarse = Shapes.Box(new Vector3(0, -20, -20), new Vector3(10, 20, 20));
        var moving = DenseBox(new Vector3(20, -2, -2), new Vector3(24, 2, 2));

        var result = Slide(moving, coarse, -Vector3.UnitX);

        Assert.NotNull(result);
        Assert.InRange(result!.Distance, 9.5f, 10.7f);
    }

    [Fact]
    public void Touching_two_neighbours_counts_both()
    {
        var left = DenseBox(new Vector3(0, 0, 0), new Vector3(10, 4, 10));
        var right = DenseBox(new Vector3(0, 6, 0), new Vector3(10, 10, 10));
        var moving = DenseBox(new Vector3(15, 2, 2), new Vector3(19, 8, 8));
        var targets = new[] { (left, Matrix4x4.Identity), (right, Matrix4x4.Identity) };

        var result = KitFitter.Slide(KitFitter.Sample(moving, Matrix4x4.Identity), targets, -Vector3.UnitX);

        Assert.NotNull(result);
        Assert.Equal(2, result!.Touched);
    }

    [Fact]
    public void Sampling_keeps_to_the_limit_and_applies_the_transform()
    {
        var box = DenseBox(new Vector3(0, 0, 0), new Vector3(10, 10, 10));
        var moved = KitFitter.Sample(box, Matrix4x4.CreateTranslation(100, 0, 0), 500);

        Assert.InRange(moved.Length, 1, 1000);
        Assert.All(moved, p => Assert.InRange(p.X, 100f, 110f));
        Assert.Empty(KitFitter.Sample(new MeshData(Array.Empty<Vector3>(), Array.Empty<int>()), Matrix4x4.Identity));
    }

    [Fact]
    public void A_big_part_slides_with_bounded_memory()
    {
        // a 150 mm block against a wall: the field would need ~500 MB at 0.4 mm cells
        var wall = DenseBox(new Vector3(-30, -100, -100), new Vector3(0, 100, 100), spacing: 2f);
        var big = DenseBox(new Vector3(20, -75, -75), new Vector3(170, 75, 75), spacing: 2f);
        var before = GC.GetTotalAllocatedBytes(precise: true);

        var result = Slide(big, wall, -Vector3.UnitX, 40f);

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Assert.NotNull(result);
        Assert.InRange(result!.Distance, 18.5f, 21.5f);
        Assert.True(allocated < 400L * 1024 * 1024, $"allocated {allocated / (1024 * 1024)} MB");
    }

    [Fact]
    public void Bad_input_gives_no_result()
    {
        var box = DenseBox(new Vector3(0, 0, 0), new Vector3(10, 10, 10));
        var points = KitFitter.Sample(box, Matrix4x4.Identity);
        var targets = new[] { (box, Matrix4x4.CreateTranslation(-20, 0, 0)) };

        Assert.Null(KitFitter.Slide(points, targets, Vector3.Zero));
        Assert.Null(KitFitter.Slide(points, targets, -Vector3.UnitX, float.NaN));
        Assert.Null(KitFitter.Slide(Array.Empty<Vector3>(), targets, -Vector3.UnitX));
        Assert.Null(KitFitter.Slide(points, Array.Empty<(MeshData, Matrix4x4)>(), -Vector3.UnitX));
    }
}
