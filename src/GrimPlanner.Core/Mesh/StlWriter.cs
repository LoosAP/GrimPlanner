using System.Numerics;
using System.Text;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Writes parts as one binary STL, each placed by its own transform: a build exported assembled, as it
/// stands in the builder, or its parts laid out side by side for printing. The triangles are only
/// gathered into one file, not joined; slicers merge overlapping shells of one object when they slice.
/// The result sits on z = 0.
/// </summary>
public static class StlWriter
{
    private const int HeaderSize = 80;
    private const int CancelCheckInterval = 1 << 16;

    /// <summary>
    /// Writes the parts in their own (print) orientation, laid out as <see cref="ThreeMfWriter"/> lays them
    /// out: packed in rows on plates of the given size, plates side by side along x.
    /// </summary>
    /// <param name="parts">Meshes in millimetres, Z up; the name only labels errors and the layout.</param>
    public static PlateLayout WriteLaidOut(
        string path,
        IReadOnlyList<(string Name, MeshData Mesh)> parts,
        float plateWidth = ThreeMfWriter.DefaultPlateSize,
        float plateDepth = ThreeMfWriter.DefaultPlateSize,
        float spacing = ThreeMfWriter.DefaultSpacing,
        CancellationToken cancel = default)
    {
        var layout = ThreeMfWriter.Arrange(parts, plateWidth, plateDepth, spacing);
        var plateStarts = ThreeMfWriter.PlateStarts(layout, parts, plateWidth);
        var placed = parts.Select((p, i) =>
        {
            var placement = layout.Parts[i];
            return (p.Mesh, Matrix4x4.CreateTranslation(placement.Offset + new Vector3(plateStarts[placement.Plate], 0, 0)));
        }).ToList();
        Write(path, placed, cancel);
        return layout;
    }

    /// <param name="parts">Meshes in millimetres, Z up, each with the transform that places it.</param>
    /// <returns>The number of triangles written.</returns>
    public static long Write(string path, IReadOnlyList<(MeshData Mesh, Matrix4x4 World)> parts, CancellationToken cancel = default)
    {
        if (parts.Count == 0)
        {
            throw new ArgumentException("nothing to write", nameof(parts));
        }
        var count = parts.Sum(p => (long)p.Mesh.TriangleCount);
        if (count > uint.MaxValue)
        {
            throw new ArgumentException("too many triangles for one STL file", nameof(parts));
        }
        // the lowest point of the assembly goes to z = 0, so it stands on the bed
        var floor = float.MaxValue;
        foreach (var (mesh, world) in parts)
        {
            foreach (var v in mesh.Vertices)
            {
                floor = MathF.Min(floor, Vector3.Transform(v, world).Z);
            }
        }
        if (floor != float.MaxValue && !float.IsFinite(floor))
        {
            throw new ArgumentException("a part is placed at a coordinate that is not a finite number", nameof(parts));
        }
        var lift = Matrix4x4.CreateTranslation(0, 0, floor == float.MaxValue ? 0 : -floor);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
        // A slicer or file watcher must never see half a file, and an existing file survives a failure.
        var temp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var writer = new BinaryWriter(stream))
            {
                var header = new byte[HeaderSize];
                Encoding.ASCII.GetBytes("GrimPlanner build").CopyTo(header, 0); // must not start with "solid"
                writer.Write(header);
                writer.Write((uint)count);
                var written = 0L;
                foreach (var (mesh, world) in parts)
                {
                    var place = world * lift;
                    // a mirroring transform turns the faces inside out unless the winding turns with it
                    var mirrored = place.GetDeterminant() < 0;
                    var vertices = mesh.Vertices;
                    var indices = mesh.Indices;
                    for (var i = 0; i < indices.Length; i += 3)
                    {
                        if ((++written & (CancelCheckInterval - 1)) == 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                        }
                        var a = Vector3.Transform(vertices[indices[i]], place);
                        var b = Vector3.Transform(vertices[indices[i + 1]], place);
                        var c = Vector3.Transform(vertices[indices[i + 2]], place);
                        if (mirrored)
                        {
                            (b, c) = (c, b);
                        }
                        var normal = Vector3.Cross(b - a, c - a);
                        var length = normal.Length();
                        Write(writer, length > 1e-20f ? normal / length : Vector3.Zero);
                        Write(writer, a);
                        Write(writer, b);
                        Write(writer, c);
                        writer.Write((ushort)0);
                    }
                }
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
        return count;
    }

    private static void Write(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }
}
