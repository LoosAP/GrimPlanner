using System.Numerics;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class MeshPickingTests
{
    private static MeshData Cube() => ThreeMfWriterTests.Box(new Vector3(-5, -5, 0), new Vector3(10));

    [Fact]
    public void Hits_the_nearest_face_with_its_outward_normal()
    {
        var hit = MeshPicking.Raycast(Cube(), new Vector3(0, -50, 5), Vector3.UnitY);

        Assert.NotNull(hit);
        Assert.Equal(45f, hit.Value.Distance, 3);
        Assert.True(Vector3.Distance(new Vector3(0, -5, 5), hit.Value.Point) < 1e-3f);
        Assert.True(MathF.Abs(MathF.Abs(hit.Value.Normal.Y) - 1) < 1e-3f);
    }

    [Fact]
    public void Misses_return_null_and_rays_behind_the_mesh_do_not_hit()
    {
        Assert.Null(MeshPicking.Raycast(Cube(), new Vector3(20, -50, 5), Vector3.UnitY));
        Assert.Null(MeshPicking.Raycast(Cube(), new Vector3(0, -50, 5), -Vector3.UnitY));
        Assert.Null(MeshPicking.Raycast(Cube(), Vector3.Zero, Vector3.Zero));
    }
}
