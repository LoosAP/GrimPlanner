using System.Numerics;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// Conversions between file space (STL and slicers: Z up, used by builds and sockets) and Y-up
/// display space (Godot), for points and for part transforms. A transform here is row-vector
/// (System.Numerics) on both sides; the app turns the Y-up matrix into a Godot Transform3D.
/// </summary>
public static class SpaceConversion
{
    /// <summary>(x, y, z) → (x, z, -y): a proper rotation, so handedness and winding are kept.</summary>
    public static readonly Matrix4x4 ZUpToYUp = new(
        1, 0, 0, 0,
        0, 0, -1, 0,
        0, 1, 0, 0,
        0, 0, 0, 1);

    public static readonly Matrix4x4 YUpToZUp = Matrix4x4.Transpose(ZUpToYUp);

    public static Vector3 ToYUp(Vector3 v) => new(v.X, v.Z, -v.Y);

    public static Vector3 ToZUp(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>A file-space part transform as a Y-up transform (same motion, other axes).</summary>
    public static Matrix4x4 ToYUp(Matrix4x4 fileSpace) => YUpToZUp * fileSpace * ZUpToYUp;

    public static Matrix4x4 ToZUp(Matrix4x4 yUp) => ZUpToYUp * yUp * YUpToZUp;
}
