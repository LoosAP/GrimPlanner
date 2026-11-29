using System.Globalization;
using System.Numerics;
using System.Text;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Reads the geometry of Wavefront OBJ files into an indexed mesh (identical positions are merged).
/// Only positions and faces matter for printing and previews: texture coordinates, normals (recomputed
/// later), groups, materials and smoothing groups are skipped.
/// </summary>
public static class ObjReader
{
    private const int CancelCheckInterval = 1 << 16;

    public static MeshData Read(string path, CancellationToken cancel = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        return Read(stream, cancel);
    }

    public static MeshData Read(Stream stream, CancellationToken cancel = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var positions = new List<Vector3>(1024);
        var builder = new IndexedBuilder(1024);
        var face = new List<int>(8);
        var faces = 0;
        var lineNumber = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (++lineNumber % CancelCheckInterval == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
            var rest = line.AsSpan();
            var comment = rest.IndexOf('#');
            if (comment >= 0)
            {
                rest = rest[..comment];
            }
            var keyword = NextToken(ref rest);
            if (keyword is "v")
            {
                positions.Add(ReadPosition(ref rest, lineNumber));
            }
            else if (keyword is "f")
            {
                ReadFace(ref rest, positions.Count, face, lineNumber);
                // Fan from the first corner: exact for the convex polygons modelling tools export.
                for (var i = 1; i + 1 < face.Count; i++)
                {
                    builder.AddTriangle(positions[face[0]], positions[face[i]], positions[face[i + 1]]);
                }
                faces++;
            }
            // vt, vn, o, g, usemtl, mtllib, s, l, p and unknown statements carry nothing we need.
        }
        if (faces == 0)
        {
            throw new FormatException("no faces found (not an OBJ file, or one with only points or lines)");
        }
        return builder.Build();
    }

    /// <summary>
    /// "v x y z [w]": the optional w is a weight for rational curves and means nothing for polygons;
    /// some exporters append vertex colours instead ("v x y z r g b"). Both are ignored.
    /// </summary>
    private static Vector3 ReadPosition(ref ReadOnlySpan<char> rest, int lineNumber) => new(
        ReadFloat(NextToken(ref rest), lineNumber),
        ReadFloat(NextToken(ref rest), lineNumber),
        ReadFloat(NextToken(ref rest), lineNumber));

    private static float ReadFloat(ReadOnlySpan<char> token, int lineNumber)
    {
        if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"line {lineNumber}: bad vertex coordinate '{token.ToString()}'");
        }
        return value;
    }

    /// <summary>
    /// Fills <paramref name="face"/> with zero-based position indices. Corners are "v", "v/vt",
    /// "v//vn" or "v/vt/vn"; only v is used. Negative indices count back from the last position
    /// defined so far (-1 is the latest), as the format allows.
    /// </summary>
    private static void ReadFace(ref ReadOnlySpan<char> rest, int positionCount, List<int> face, int lineNumber)
    {
        face.Clear();
        while (true)
        {
            var corner = NextToken(ref rest);
            if (corner.IsEmpty)
            {
                break;
            }
            var slash = corner.IndexOf('/');
            var vertex = slash >= 0 ? corner[..slash] : corner;
            if (!int.TryParse(vertex, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index) || index == 0)
            {
                throw new FormatException($"line {lineNumber}: bad face corner '{corner.ToString()}'");
            }
            var resolved = index > 0 ? index - 1 : positionCount + index;
            if (resolved < 0 || resolved >= positionCount)
            {
                throw new FormatException(
                    $"line {lineNumber}: face refers to vertex {index}, but only {positionCount} vertices are defined before it");
            }
            face.Add(resolved);
        }
        if (face.Count < 3)
        {
            throw new FormatException($"line {lineNumber}: a face needs at least 3 corners, found {face.Count}");
        }
    }

    /// <summary>Splits on spaces and tabs without allocating (OBJ files run to millions of lines).</summary>
    private static ReadOnlySpan<char> NextToken(ref ReadOnlySpan<char> rest)
    {
        rest = rest.TrimStart();
        var end = 0;
        while (end < rest.Length && !char.IsWhiteSpace(rest[end]))
        {
            end++;
        }
        var token = rest[..end];
        rest = rest[end..];
        return token;
    }
}
