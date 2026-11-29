using GrimPlanner.Core.Kitbash;
using Godot;
using NVector3 = System.Numerics.Vector3;
using NMatrix = System.Numerics.Matrix4x4;

namespace GrimPlanner.App.Builder;

/// <summary>
/// Turns file-space build transforms into Godot transforms and back. Godot meshes are already
/// converted to Y up (MeshLoader), so a node shows as the Y-up version of its file transform.
/// </summary>
public static class SpaceGodot
{
    public static Transform3D ToGodot(NMatrix fileSpace)
    {
        var m = SpaceConversion.ToYUp(fileSpace);
        // row-vector matrix: its rows are the images of the axes, i.e. the basis columns
        return new Transform3D(
            new Basis(new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33)),
            new Vector3(m.M41, m.M42, m.M43));
    }

    public static NMatrix ToFileSpace(Transform3D godot)
    {
        var b = godot.Basis;
        var x = b.Column0;
        var y = b.Column1;
        var z = b.Column2;
        var o = godot.Origin;
        var yUp = new NMatrix(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, o.X, o.Y, o.Z, 1);
        return SpaceConversion.ToZUp(yUp);
    }

    public static Vector3 ToGodot(NVector3 fileSpace)
    {
        var v = SpaceConversion.ToYUp(fileSpace);
        return new Vector3(v.X, v.Y, v.Z);
    }

    public static NVector3 ToFileSpace(Vector3 godot) => SpaceConversion.ToZUp(new NVector3(godot.X, godot.Y, godot.Z));
}
