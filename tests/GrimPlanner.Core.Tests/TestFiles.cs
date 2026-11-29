using System.Globalization;
using System.Numerics;
using System.Text;

namespace GrimPlanner.Core.Tests;

/// <summary>Temporary folders and tiny generated STL files, so no real (licensed) model is needed.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "grimplanner-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>Creates a file (and its folders) at a '/'-separated path below the temp folder.</summary>
    public string File(string relative, byte[]? content = null)
    {
        var full = System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, content ?? StlFiles.Binary(StlFiles.Tetrahedron()));
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal static class StlFiles
{
    public static List<(Vector3, Vector3, Vector3)> Tetrahedron()
    {
        var a = new Vector3(0, 0, 0);
        var b = new Vector3(10, 0, 0);
        var c = new Vector3(0, 10, 0);
        var d = new Vector3(0, 0, 10);
        return new() { (a, c, b), (a, b, d), (a, d, c), (b, c, d) };
    }

    /// <summary>A wavy height field of 2 * n * n triangles; big enough to test reduction.</summary>
    public static List<(Vector3, Vector3, Vector3)> Terrain(int n)
    {
        Vector3 P(int x, int y) => new(x, y, MathF.Sin(x * 0.3f) * MathF.Cos(y * 0.2f) * 3f);
        var triangles = new List<(Vector3, Vector3, Vector3)>(2 * n * n);
        for (var x = 0; x < n; x++)
        {
            for (var y = 0; y < n; y++)
            {
                triangles.Add((P(x, y), P(x + 1, y), P(x + 1, y + 1)));
                triangles.Add((P(x, y), P(x + 1, y + 1), P(x, y + 1)));
            }
        }
        return triangles;
    }

    /// <param name="header">Header text; real files often start with "solid" even when binary.</param>
    public static byte[] Binary(List<(Vector3 A, Vector3 B, Vector3 C)> triangles, string header = "solid binary file from a test", uint? declaredCount = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var headerBytes = new byte[80];
        Encoding.ASCII.GetBytes(header).AsSpan(0, Math.Min(80, header.Length)).CopyTo(headerBytes);
        writer.Write(headerBytes);
        writer.Write(declaredCount ?? (uint)triangles.Count);
        foreach (var (a, b, c) in triangles)
        {
            Write(writer, Vector3.Normalize(Vector3.Cross(b - a, c - a)));
            Write(writer, a);
            Write(writer, b);
            Write(writer, c);
            writer.Write((ushort)0);
        }
        writer.Flush();
        return stream.ToArray();
    }

    public static byte[] Ascii(List<(Vector3 A, Vector3 B, Vector3 C)> triangles)
    {
        var text = new StringBuilder("solid test\n");
        foreach (var (a, b, c) in triangles)
        {
            text.Append("  facet normal 0 0 0\n    outer loop\n");
            foreach (var v in new[] { a, b, c })
            {
                text.Append(CultureInfo.InvariantCulture, $"      vertex {v.X:R} {v.Y:R} {v.Z:R}\n");
            }
            text.Append("    endloop\n  endfacet\n");
        }
        text.Append("endsolid test\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    private static void Write(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }
}
