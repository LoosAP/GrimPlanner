using System.Globalization;
using System.Numerics;
using System.Text;

namespace GrimPlanner.Core.Mesh;

/// <summary>Reads binary and ASCII STL files into an indexed mesh (identical corners are merged).</summary>
public static class StlReader
{
    private const int HeaderSize = 80;
    private const int TriangleSize = 50;

    private const int CancelCheckInterval = 1 << 16;

    public static MeshData Read(string path, CancellationToken cancel = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        return Read(stream, cancel);
    }

    public static MeshData Read(Stream stream, CancellationToken cancel = default)
    {
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            copy.Position = 0;
            stream = copy;
        }
        return LooksBinary(stream) ? ReadBinary(stream, cancel) : ReadAscii(stream, cancel);
    }

    /// <summary>
    /// Binary when the triangle count in the header explains the file size exactly, or when the start
    /// of the file is not plain text. Many binary files start with "solid" in their header, so the
    /// text prefix alone is not proof of ASCII.
    /// </summary>
    private static bool LooksBinary(Stream stream)
    {
        var start = stream.Position;
        try
        {
            if (stream.Length - start < HeaderSize + 4)
            {
                return false;
            }
            var header = new byte[HeaderSize + 4];
            stream.ReadExactly(header);
            var count = BitConverter.ToUInt32(header, HeaderSize);
            if (HeaderSize + 4 + (long)count * TriangleSize == stream.Length - start)
            {
                return true;
            }
            var bom = header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF ? 3 : 0;
            var text = Encoding.ASCII.GetString(header, bom, 5);
            if (!text.Equals("solid", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // "solid" but truncated or with a wrong count: text never contains NUL, binary data
            // has zero bytes every few records (attributes, small floats). High bytes prove
            // nothing: "solid Müller" is valid text.
            stream.Position = start;
            var sample = new byte[(int)Math.Min(1024, stream.Length - start)];
            stream.ReadExactly(sample);
            return sample.Contains((byte)0);
        }
        finally
        {
            stream.Position = start;
        }
    }

    private static MeshData ReadBinary(Stream stream, CancellationToken cancel)
    {
        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        reader.ReadBytes(HeaderSize);
        var declared = reader.ReadUInt32();
        var available = (stream.Length - stream.Position) / TriangleSize;
        var count = (int)Math.Min(declared, available); // tolerate truncated files
        var builder = new IndexedBuilder(count);
        var record = new byte[TriangleSize];
        for (var i = 0; i < count; i++)
        {
            if (i % CancelCheckInterval == 0)
            {
                cancel.ThrowIfCancellationRequested();
            }
            stream.ReadExactly(record);
            // 12 bytes normal (ignored, recomputed), 3 x 12 bytes vertices, 2 bytes attribute
            builder.AddTriangle(ReadVector(record, 12), ReadVector(record, 24), ReadVector(record, 36));
        }
        return builder.Build();
    }

    private static Vector3 ReadVector(byte[] buffer, int offset) => new(
        BitConverter.ToSingle(buffer, offset),
        BitConverter.ToSingle(buffer, offset + 4),
        BitConverter.ToSingle(buffer, offset + 8));

    private static MeshData ReadAscii(Stream stream, CancellationToken cancel)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var builder = new IndexedBuilder(1024);
        var corners = new Vector3[3];
        var n = 0;
        var triangles = 0;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var span = line.AsSpan().Trim();
            if (!span.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var parts = span[6..].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                throw new FormatException($"bad vertex line: {line}");
            }
            corners[n++] = new Vector3(
                float.Parse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture),
                float.Parse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture),
                float.Parse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture));
            if (n == 3)
            {
                builder.AddTriangle(corners[0], corners[1], corners[2]);
                n = 0;
                if (++triangles % CancelCheckInterval == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                }
            }
        }
        if (triangles == 0)
        {
            throw new FormatException("no triangles found (not an STL file, or an empty one)");
        }
        return builder.Build();
    }

    private sealed class IndexedBuilder
    {
        private readonly Dictionary<Vector3, int> _lookup;
        private readonly List<Vector3> _vertices;
        private readonly List<int> _indices;

        public IndexedBuilder(int triangles)
        {
            _lookup = new Dictionary<Vector3, int>(Math.Max(16, triangles / 2));
            _vertices = new List<Vector3>(Math.Max(16, triangles / 2));
            _indices = new List<int>(triangles * 3);
        }

        public void AddTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            int ia = IndexOf(a), ib = IndexOf(b), ic = IndexOf(c);
            if (ia == ib || ib == ic || ia == ic)
            {
                return; // degenerate
            }
            _indices.Add(ia);
            _indices.Add(ib);
            _indices.Add(ic);
        }

        private int IndexOf(Vector3 v)
        {
            if (!_lookup.TryGetValue(v, out var index))
            {
                index = _vertices.Count;
                _vertices.Add(v);
                _lookup[v] = index;
            }
            return index;
        }

        public MeshData Build() => new(_vertices.ToArray(), _indices.ToArray());
    }
}
