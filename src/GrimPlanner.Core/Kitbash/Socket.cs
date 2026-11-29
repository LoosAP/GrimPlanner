using System.Numerics;
using System.Text.Json.Serialization;

namespace GrimPlanner.Core.Kitbash;

/// <summary>Where on a model a part connects. Two sockets of the same kind mate.</summary>
public enum SocketKind
{
    Custom,
    Neck,
    ShoulderLeft,
    ShoulderRight,
    Hand,
    Waist,
    Back,
    Base,
    /// <summary>Where a separate hand holds a weapon: a weapon's Hand socket fits here.</summary>
    Grip,
}

/// <summary>
/// A connection point on a part, in the part file's own coordinates (millimetres, Z up): the centre
/// of the cut face, the direction the face looks (out of the part), and an "up" direction across
/// the face that fixes the rotation around that axis.
/// </summary>
public sealed record Socket(SocketKind Kind, Vector3 Position, Vector3 Normal, Vector3 Up, string? Label = null)
{
    /// <summary>Same socket with a unit normal and an up direction made perpendicular to it.</summary>
    public Socket Normalized()
    {
        var n = SafeNormalize(Normal, Vector3.UnitZ);
        var up = Up - n * Vector3.Dot(Up, n);
        if (up.LengthSquared() < 1e-8f)
        {
            up = MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ - n * n.Z : Vector3.UnitX - n * n.X;
        }
        return this with { Normal = n, Up = Vector3.Normalize(up) };
    }

    /// <summary>
    /// The socket's own frame as a matrix (System.Numerics row-vector convention): socket space
    /// (x across, y = up, z = out of the face) to part space.
    /// </summary>
    public Matrix4x4 Frame()
    {
        var s = Normalized();
        var right = Vector3.Cross(s.Up, s.Normal);
        return new Matrix4x4(
            right.X, right.Y, right.Z, 0,
            s.Up.X, s.Up.Y, s.Up.Z, 0,
            s.Normal.X, s.Normal.Y, s.Normal.Z, 0,
            s.Position.X, s.Position.Y, s.Position.Z, 1);
    }

    [JsonIgnore]
    public string DisplayName => Label ?? Kind.ToString();

    private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback) =>
        v.LengthSquared() < 1e-12f ? fallback : Vector3.Normalize(v);
}

/// <summary>The math of joining two parts at their sockets.</summary>
public static class Mating
{
    /// <summary>
    /// Transform that places the child part (child file space → parent file space, row-vector
    /// convention) so the child socket sits on the parent socket, facing it, turned by
    /// <paramref name="rollRadians"/> around the joint axis.
    /// </summary>
    public static Matrix4x4 ChildTransform(Socket parentSocket, Socket childSocket, float rollRadians = 0f)
    {
        Matrix4x4.Invert(childSocket.Frame(), out var childInverse);
        // facing each other: turn half a circle around the socket's up axis (z -> -z, x -> -x)
        var flip = Matrix4x4.CreateRotationY(MathF.PI);
        var roll = Matrix4x4.CreateRotationZ(rollRadians);
        return childInverse * roll * flip * parentSocket.Frame();
    }

    /// <summary>Moves a socket by a part transform (e.g. to see where it ended up in the build).</summary>
    public static Socket Transform(Socket socket, Matrix4x4 transform) => socket with
    {
        Position = Vector3.Transform(socket.Position, transform),
        Normal = Vector3.TransformNormal(socket.Normal, transform),
        Up = Vector3.TransformNormal(socket.Up, transform),
    };
}
