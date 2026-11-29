using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Xml;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Writes parts as one print-ready core 3MF file that Bambu Studio, OrcaSlicer and PrusaSlicer open
/// with everything already laid out. Parts keep their orientation (designers orient files for
/// printing), sit on z = 0 and are packed in rows by their footprint. When a plate is full the next
/// one starts; plates sit side by side along x, <see cref="PlateGap"/> apart, because core 3MF has no
/// notion of plates and every slicer can at least show and split such a layout.
/// </summary>
public static class ThreeMfWriter
{
    public const float DefaultPlateSize = 256f;
    public const float DefaultSpacing = 5f;
    public const float PlateGap = 20f;

    private const int CancelCheckInterval = 1 << 16;

    /// <param name="parts">Meshes in millimetres, Z up; the name becomes the object name in the slicer.</param>
    /// <param name="plateWidth">Usable plate size along x, millimetres.</param>
    /// <param name="plateDepth">Usable plate size along y, millimetres.</param>
    /// <param name="spacing">Gap between neighbouring parts, millimetres.</param>
    public static PlateLayout Write(
        string path,
        IReadOnlyList<(string Name, MeshData Mesh)> parts,
        float plateWidth = DefaultPlateSize,
        float plateDepth = DefaultPlateSize,
        float spacing = DefaultSpacing,
        CancellationToken cancel = default)
    {
        var layout = Arrange(parts, plateWidth, plateDepth, spacing);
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
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "[Content_Types].xml", WriteContentTypes);
                WriteEntry(archive, "_rels/.rels", WriteRelationships);
                WriteEntry(archive, ThreeMfReader.DefaultModelPath.TrimStart('/'), writer => WriteModel(writer, parts, layout, plateWidth, cancel));
            }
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
        return layout;
    }

    /// <summary>
    /// Shelf packing of axis-aligned footprints, deepest parts first so each row is filled by parts of
    /// similar depth. Not optimal, but predictable, and miniature bits are small next to a plate.
    /// </summary>
    internal static PlateLayout Arrange(IReadOnlyList<(string Name, MeshData Mesh)> parts, float plateWidth, float plateDepth, float spacing)
    {
        if (parts.Count == 0)
        {
            throw new ArgumentException("nothing to write", nameof(parts));
        }
        if (!(plateWidth > 0) || !float.IsFinite(plateWidth))
        {
            throw new ArgumentOutOfRangeException(nameof(plateWidth), "plate width must be positive");
        }
        if (!(plateDepth > 0) || !float.IsFinite(plateDepth))
        {
            throw new ArgumentOutOfRangeException(nameof(plateDepth), "plate depth must be positive");
        }
        if (!(spacing >= 0) || !float.IsFinite(spacing))
        {
            throw new ArgumentOutOfRangeException(nameof(spacing), "spacing must not be negative");
        }

        var bounds = new (Vector3 Min, Vector3 Max)[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var (name, mesh) = parts[i];
            if (mesh.TriangleCount == 0)
            {
                throw new ArgumentException($"part '{name}' has no triangles", nameof(parts));
            }
            bounds[i] = mesh.Bounds();
            if (!float.IsFinite(bounds[i].Min.X + bounds[i].Min.Y + bounds[i].Min.Z + bounds[i].Max.X + bounds[i].Max.Y + bounds[i].Max.Z))
            {
                throw new ArgumentException($"part '{name}' has a vertex that is not a finite number", nameof(parts));
            }
        }

        var placements = new PartPlacement[parts.Count];
        var order = Enumerable.Range(0, parts.Count).OrderByDescending(i => bounds[i].Max.Y - bounds[i].Min.Y);
        int plate = 0;
        float x = 0, y = 0, rowDepth = 0;
        var plateUsed = false;
        foreach (var i in order)
        {
            var (min, max) = bounds[i];
            var width = max.X - min.X;
            var depth = max.Y - min.Y;
            if (width > plateWidth || depth > plateDepth)
            {
                // Too big for any plate: alone on its own one, flagged, so the rest still gets written.
                if (plateUsed)
                {
                    plate++;
                }
                placements[i] = new PartPlacement(parts[i].Name, plate, new Vector3(-min.X, -min.Y, -min.Z), Oversize: true);
                plate++;
                (x, y, rowDepth, plateUsed) = (0, 0, 0, false);
                continue;
            }
            if (x > 0 && x + width > plateWidth)
            {
                (x, y, rowDepth) = (0, y + rowDepth + spacing, 0);
            }
            if (y > 0 && y + depth > plateDepth)
            {
                plate++;
                (x, y, rowDepth) = (0, 0, 0);
            }
            placements[i] = new PartPlacement(parts[i].Name, plate, new Vector3(x - min.X, y - min.Y, -min.Z), Oversize: false);
            x += width + spacing;
            rowDepth = Math.Max(rowDepth, depth);
            plateUsed = true;
        }
        return new PlateLayout(plateUsed ? plate + 1 : plate, placements);
    }

    private static void WriteEntry(ZipArchive archive, string name, Action<XmlWriter> write)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
        });
        writer.WriteStartDocument();
        write(writer);
        writer.WriteEndDocument();
    }

    private static void WriteContentTypes(XmlWriter writer)
    {
        const string ns = "http://schemas.openxmlformats.org/package/2006/content-types";
        writer.WriteStartElement("Types", ns);
        writer.WriteStartElement("Default", ns);
        writer.WriteAttributeString("Extension", "rels");
        writer.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml");
        writer.WriteEndElement();
        writer.WriteStartElement("Default", ns);
        writer.WriteAttributeString("Extension", "model");
        writer.WriteAttributeString("ContentType", "application/vnd.ms-package.3dmanufacturing-3dmodel+xml");
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteRelationships(XmlWriter writer)
    {
        writer.WriteStartElement("Relationships", ThreeMfReader.RelationshipsNamespace);
        writer.WriteStartElement("Relationship", ThreeMfReader.RelationshipsNamespace);
        writer.WriteAttributeString("Target", ThreeMfReader.DefaultModelPath);
        writer.WriteAttributeString("Id", "rel0");
        writer.WriteAttributeString("Type", ThreeMfReader.ModelRelationshipType);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteModel(XmlWriter writer, IReadOnlyList<(string Name, MeshData Mesh)> parts, PlateLayout layout, float plateWidth, CancellationToken cancel)
    {
        const string ns = ThreeMfReader.CoreNamespace;
        var number = new char[32];
        var work = 0;
        writer.WriteStartElement("model", ns);
        writer.WriteAttributeString("unit", "millimeter");
        writer.WriteAttributeString("xml", "lang", null, "en-US");
        writer.WriteStartElement("metadata", ns);
        writer.WriteAttributeString("name", "Application");
        writer.WriteString("GrimPlanner");
        writer.WriteEndElement();

        writer.WriteStartElement("resources", ns);
        for (var p = 0; p < parts.Count; p++)
        {
            var (name, mesh) = parts[p];
            writer.WriteStartElement("object", ns);
            writer.WriteAttributeString("id", (p + 1).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("type", "model");
            writer.WriteAttributeString("name", CleanName(name, p));
            writer.WriteStartElement("mesh", ns);
            writer.WriteStartElement("vertices", ns);
            foreach (var v in mesh.Vertices)
            {
                if (++work % CancelCheckInterval == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                }
                writer.WriteStartElement("vertex", ns);
                WriteNumber(writer, "x", v.X, number);
                WriteNumber(writer, "y", v.Y, number);
                WriteNumber(writer, "z", v.Z, number);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteStartElement("triangles", ns);
            var indices = mesh.Indices;
            for (var i = 0; i < indices.Length; i += 3)
            {
                if (++work % CancelCheckInterval == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                }
                writer.WriteStartElement("triangle", ns);
                WriteIndex(writer, "v1", indices[i], number);
                WriteIndex(writer, "v2", indices[i + 1], number);
                WriteIndex(writer, "v3", indices[i + 2], number);
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement(); // mesh
            writer.WriteEndElement(); // object
        }
        writer.WriteEndElement(); // resources

        writer.WriteStartElement("build", ns);
        var plateStarts = PlateStarts(layout, parts, plateWidth);
        for (var p = 0; p < parts.Count; p++)
        {
            var placement = layout.Parts[p];
            var offset = placement.Offset + new Vector3(plateStarts[placement.Plate], 0, 0);
            writer.WriteStartElement("item", ns);
            writer.WriteAttributeString("objectid", (p + 1).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("transform", string.Create(CultureInfo.InvariantCulture, $"1 0 0 0 1 0 0 0 1 {offset.X} {offset.Y} {offset.Z}"));
            writer.WriteEndElement();
        }
        writer.WriteEndElement(); // build
        writer.WriteEndElement(); // model
    }

    /// <summary>
    /// Where each plate starts along x in the file: plates are at least <paramref name="plateWidth"/>
    /// wide, wider when an oversize part sticks out, and <see cref="PlateGap"/> apart, so no plate's
    /// parts overlap the next plate's.
    /// </summary>
    internal static float[] PlateStarts(PlateLayout layout, IReadOnlyList<(string Name, MeshData Mesh)> parts, float plateWidth)
    {
        var widths = Enumerable.Repeat(plateWidth, layout.PlateCount).ToArray();
        for (var p = 0; p < parts.Count; p++)
        {
            var placement = layout.Parts[p];
            var (min, max) = parts[p].Mesh.Bounds();
            widths[placement.Plate] = MathF.Max(widths[placement.Plate], placement.Offset.X + max.X);
        }
        var starts = new float[layout.PlateCount];
        for (var plate = 1; plate < starts.Length; plate++)
        {
            starts[plate] = starts[plate - 1] + widths[plate - 1] + PlateGap;
        }
        return starts;
    }

    /// <summary>Formats into a reused buffer: a big mesh has millions of numbers and each string would be garbage.</summary>
    private static void WriteNumber(XmlWriter writer, string name, float value, char[] buffer)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentException($"vertex coordinate {value} is not a finite number");
        }
        value.TryFormat(buffer, out var length, provider: CultureInfo.InvariantCulture);
        writer.WriteStartAttribute(name);
        writer.WriteChars(buffer, 0, length);
        writer.WriteEndAttribute();
    }

    private static void WriteIndex(XmlWriter writer, string name, int value, char[] buffer)
    {
        value.TryFormat(buffer, out var length, provider: CultureInfo.InvariantCulture);
        writer.WriteStartAttribute(name);
        writer.WriteChars(buffer, 0, length);
        writer.WriteEndAttribute();
    }

    /// <summary>Part names come from file names, which may hold characters XML can't carry.</summary>
    private static string CleanName(string? name, int index)
    {
        var clean = new string((name ?? string.Empty).Where(c => !char.IsControl(c) && !char.IsSurrogate(c)).ToArray()).Trim();
        return clean.Length == 0 ? $"part {index + 1}" : clean;
    }
}

/// <summary>Where <see cref="ThreeMfWriter"/> put one part.</summary>
/// <param name="Plate">Zero-based plate index.</param>
/// <param name="Offset">
/// Translation from the part's own coordinates to its place on its plate (plate corner at the origin).
/// In the file, plates sit side by side along x, each at least the plate width wide (wider when an
/// oversize part sticks out) and <c>PlateGap</c> apart.
/// </param>
/// <param name="Oversize">The part is larger than the plate; it sits alone on its plate and will not fit the printer.</param>
public sealed record PartPlacement(string Name, int Plate, Vector3 Offset, bool Oversize);

/// <summary>The plates a <see cref="ThreeMfWriter"/> file holds; <see cref="Parts"/> is in input order.</summary>
public sealed record PlateLayout(int PlateCount, IReadOnlyList<PartPlacement> Parts);
