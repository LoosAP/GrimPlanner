using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml;

namespace GrimPlanner.Core.Mesh;

/// <summary>
/// Reads a 3MF file (a ZIP package of XML model parts) into one mesh in millimetres: every build item,
/// with its components and transforms applied, merged as the slicer would place them. Objects that
/// slicers keep in separate model parts (the Production extension, used by Bambu Studio and OrcaSlicer)
/// are followed. Colours, materials and slicer settings are ignored.
/// </summary>
/// <remarks>
/// 3MF files come from the internet, so the reader limits what a hostile file can cost: entry sizes
/// (zip bombs), component nesting (cycles), and no DTDs or external XML resources.
/// </remarks>
public static class ThreeMfReader
{
    internal const string CoreNamespace = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
    internal const string ProductionNamespace = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
    internal const string ModelRelationshipType = "http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel";
    internal const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    internal const string DefaultModelPath = "/3D/3dmodel.model";

    internal const long MaxEntryBytes = 1L << 30;
    internal const long MaxTotalBytes = 4L << 30;
    internal const int MaxComponentDepth = 16;
    /// <summary>Upper bound on triangles after expanding components (a big figure has a few million).</summary>
    internal const long MaxOutputTriangles = 50_000_000;
    /// <summary>Upper bound on object placements after expanding components (real files have thousands).</summary>
    internal const long MaxPlacements = 1_000_000;

    private const int CancelCheckInterval = 1 << 16;

    public static MeshData Read(string path, CancellationToken cancel = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return Read(stream, cancel);
    }

    public static MeshData Read(Stream stream, CancellationToken cancel = default) =>
        Read(stream, cancel, MaxEntryBytes, MaxTotalBytes);

    /// <summary>Reads with a smaller cap on unpacked bytes, for callers on a budget (thumbnails).</summary>
    public static MeshData Read(string path, long maxUnpackedBytes, CancellationToken cancel = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var total = Math.Clamp(maxUnpackedBytes, 1, MaxTotalBytes);
        return Read(stream, cancel, Math.Min(MaxEntryBytes, total), total);
    }

    /// <summary>The limits are parameters so tests can trigger them without gigabytes of data.</summary>
    internal static MeshData Read(Stream stream, CancellationToken cancel, long maxEntryBytes, long maxTotalBytes)
    {
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException error)
        {
            throw new FormatException("not a 3MF file (not a ZIP archive)", error);
        }
        using (archive)
        {
            try
            {
                return new Package(archive, maxEntryBytes, maxTotalBytes, cancel).ReadBuild();
            }
            catch (XmlException error)
            {
                throw new FormatException($"broken XML in 3MF file: {error.Message}", error);
            }
            catch (InvalidDataException error)
            {
                throw new FormatException($"broken ZIP entry in 3MF file: {error.Message}", error);
            }
        }
    }

    /// <summary>"m00 m01 m02 m10 m11 m12 m20 m21 m22 m30 m31 m32"; 3MF uses row vectors, like System.Numerics.</summary>
    private static Matrix4x4 ParseTransform(string? text, string where)
    {
        if (text is null)
        {
            return Matrix4x4.Identity;
        }
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 12)
        {
            throw new FormatException($"{where}: transform needs 12 numbers, found {parts.Length}");
        }
        var m = new float[12];
        for (var i = 0; i < 12; i++)
        {
            m[i] = ParseFloat(parts[i], "transform", where);
        }
        return new Matrix4x4(
            m[0], m[1], m[2], 0,
            m[3], m[4], m[5], 0,
            m[6], m[7], m[8], 0,
            m[9], m[10], m[11], 1);
    }

    private static float ParseFloat(string? text, string name, string where)
    {
        if (text is null)
        {
            throw new FormatException($"{where}: attribute '{name}' is missing");
        }
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"{where}: attribute '{name}' is not a number: '{text}'");
        }
        return value;
    }

    private static int ParseIndex(string? text, string name, string where)
    {
        if (text is null)
        {
            throw new FormatException($"{where}: attribute '{name}' is missing");
        }
        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"{where}: attribute '{name}' is not an integer: '{text}'");
        }
        return value;
    }

    /// <summary>Millimetres per model unit; the core spec lists exactly these six.</summary>
    private static float UnitScale(string? unit) => unit switch
    {
        null or "millimeter" => 1f,
        "micron" => 0.001f,
        "centimeter" => 10f,
        "inch" => 25.4f,
        "foot" => 304.8f,
        "meter" => 1000f,
        _ => throw new FormatException($"unknown 3MF unit '{unit}'"),
    };

    private sealed record Reference(int ObjectId, string? Path, Matrix4x4 Transform);

    private sealed class ModelObject
    {
        public ModelObject(int id, string type)
        {
            Id = id;
            Type = type;
        }

        public int Id { get; }
        public string Type { get; }
        public List<Vector3> Vertices { get; } = new();
        public List<int> Triangles { get; } = new();
        public List<Reference> Components { get; } = new();
    }

    private sealed class ModelPart
    {
        public string? Unit { get; set; }
        public Dictionary<int, ModelObject> Objects { get; } = new();
        public List<Reference> Build { get; } = new();
    }

    private sealed class Package
    {
        private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ModelPart> _parts = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<(string Part, int Id)> _expanding = new();
        private readonly long _maxEntryBytes;
        private readonly ReadBudget _budget;
        private readonly CancellationToken _cancel;
        private float _scale = 1f;
        private int _work;

        public Package(ZipArchive archive, long maxEntryBytes, long maxTotalBytes, CancellationToken cancel)
        {
            foreach (var entry in archive.Entries)
            {
                _entries.TryAdd(entry.FullName.Replace('\\', '/').TrimStart('/'), entry);
            }
            _maxEntryBytes = maxEntryBytes;
            _budget = new ReadBudget(maxTotalBytes);
            _cancel = cancel;
        }

        public MeshData ReadBuild()
        {
            var rootPath = FindRootModel();
            var root = LoadPart(rootPath);
            // Translations in the root build are in the root's unit, and the Production extension
            // composes transforms across parts, so one unit has to apply to all geometry: the root's.
            _scale = UnitScale(root.Unit);
            if (root.Build.Count == 0)
            {
                throw new FormatException("the 3MF build is empty (nothing to print)");
            }
            // components can reuse one object many times at every level, so a small file can ask
            // for billions of triangles, or billions of placements of empty objects: count both first
            // (memoised), refuse before building any
            var memo = new Dictionary<(string, int), (long Triangles, long Placements)>();
            var expected = 0L;
            var placements = 0L;
            foreach (var item in root.Build)
            {
                var count = CountTriangles(item.Path ?? rootPath, item.ObjectId, 0, memo);
                expected += count.Triangles;
                placements += count.Placements;
                if (expected > MaxOutputTriangles)
                {
                    throw new FormatException($"the 3MF expands to more than {MaxOutputTriangles:N0} triangles");
                }
                if (placements > MaxPlacements)
                {
                    throw new FormatException($"the 3MF places objects more than {MaxPlacements:N0} times");
                }
            }
            var builder = new IndexedBuilder((int)Math.Min(expected, 1 << 24));
            foreach (var item in root.Build)
            {
                Expand(item.Path ?? rootPath, item.ObjectId, item.Transform, 0, builder);
            }
            var mesh = builder.Build();
            if (mesh.TriangleCount == 0)
            {
                throw new FormatException("no triangles found in the 3MF build");
            }
            return mesh;
        }

        /// <summary>The part named by the package relationship, or the conventional path when that is missing.</summary>
        private string FindRootModel()
        {
            if (TryOpen("/_rels/.rels") is { } rels)
            {
                using (rels)
                using (var reader = XmlReader.Create(rels, XmlSettings()))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType == XmlNodeType.Element
                            && reader.LocalName == "Relationship"
                            && reader.NamespaceURI == RelationshipsNamespace
                            && reader.GetAttribute("Type") == ModelRelationshipType
                            && reader.GetAttribute("Target") is { Length: > 0 } target)
                        {
                            var path = NormalizePath(target);
                            if (_entries.ContainsKey(path.TrimStart('/')))
                            {
                                return path;
                            }
                            break;
                        }
                    }
                }
            }
            if (_entries.ContainsKey(DefaultModelPath.TrimStart('/')))
            {
                return DefaultModelPath;
            }
            throw new FormatException("no 3D model found in the 3MF file");
        }

        /// <summary>
        /// Triangles an object produces with all its components, and how many object placements that
        /// takes (each costs work even when it adds no triangles); saturates instead of overflowing.
        /// </summary>
        private (long Triangles, long Placements) CountTriangles(string partPath, int objectId, int depth,
            Dictionary<(string, int), (long Triangles, long Placements)> memo)
        {
            if (depth > MaxComponentDepth)
            {
                throw new FormatException($"components nested deeper than {MaxComponentDepth} levels (object {objectId} in {partPath})");
            }
            var key = (partPath, objectId);
            if (memo.TryGetValue(key, out var known))
            {
                return known;
            }
            var part = LoadPart(partPath);
            if (!part.Objects.TryGetValue(objectId, out var model))
            {
                throw new FormatException($"object {objectId} not found in {partPath}");
            }
            if (model.Type != "model")
            {
                return memo[key] = (0, 1);
            }
            if (!_expanding.Add(key))
            {
                throw new FormatException($"component cycle: object {objectId} in {partPath} contains itself");
            }
            long total = model.Triangles.Count / 3;
            long placements = 1;
            foreach (var component in model.Components)
            {
                var count = CountTriangles(component.Path ?? partPath, component.ObjectId, depth + 1, memo);
                total += count.Triangles;
                placements += count.Placements;
                if (total > MaxOutputTriangles || placements > MaxPlacements)
                {
                    // enough to refuse; stop growing
                    total = Math.Min(total, MaxOutputTriangles + 1);
                    placements = Math.Min(placements, MaxPlacements + 1);
                    break;
                }
            }
            _expanding.Remove(key);
            return memo[key] = (total, placements);
        }

        private void Expand(string partPath, int objectId, Matrix4x4 transform, int depth, IndexedBuilder builder)
        {
            if (depth > MaxComponentDepth)
            {
                throw new FormatException($"components nested deeper than {MaxComponentDepth} levels (object {objectId} in {partPath})");
            }
            var part = LoadPart(partPath);
            if (!part.Objects.TryGetValue(objectId, out var model))
            {
                throw new FormatException($"object {objectId} not found in {partPath}");
            }
            // Support, surface and "other" objects are not part of the printed model.
            if (model.Type != "model")
            {
                return;
            }
            var key = (partPath, objectId);
            if (!_expanding.Add(key))
            {
                throw new FormatException($"component cycle: object {objectId} in {partPath} contains itself");
            }

            if (model.Triangles.Count > 0)
            {
                var placed = new Vector3[model.Vertices.Count];
                for (var i = 0; i < placed.Length; i++)
                {
                    Tick();
                    placed[i] = Vector3.Transform(model.Vertices[i], transform) * _scale;
                }
                var triangles = model.Triangles;
                for (var i = 0; i < triangles.Count; i += 3)
                {
                    Tick();
                    builder.AddTriangle(placed[triangles[i]], placed[triangles[i + 1]], placed[triangles[i + 2]]);
                }
            }
            foreach (var component in model.Components)
            {
                // Without p:path a component refers to an object in its own part.
                Expand(component.Path ?? partPath, component.ObjectId, component.Transform * transform, depth + 1, builder);
            }
            _expanding.Remove(key);
        }

        private ModelPart LoadPart(string path)
        {
            if (_parts.TryGetValue(path, out var cached))
            {
                return cached;
            }
            using var stream = TryOpen(path) ?? throw new FormatException($"model part {path} is missing from the 3MF file");
            var part = ParsePart(stream, path);
            _parts[path] = part;
            return part;
        }

        private ModelPart ParsePart(Stream stream, string path)
        {
            var part = new ModelPart();
            ModelObject? current = null;
            using var reader = XmlReader.Create(stream, XmlSettings());
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (current is not null && reader.LocalName == "object" && IsCore(reader))
                    {
                        current = null;
                    }
                    continue;
                }
                if (reader.NodeType != XmlNodeType.Element || !IsCore(reader))
                {
                    continue;
                }
                Tick();
                switch (reader.LocalName)
                {
                    case "model":
                        part.Unit = reader.GetAttribute("unit");
                        break;
                    case "object":
                        if (current is not null)
                        {
                            throw new FormatException($"{path}: object inside object {current.Id}");
                        }
                        var id = ParseIndex(reader.GetAttribute("id"), "id", $"{path}: object");
                        var created = new ModelObject(id, reader.GetAttribute("type") ?? "model");
                        if (!part.Objects.TryAdd(id, created))
                        {
                            throw new FormatException($"{path}: object id {id} is used twice");
                        }
                        current = reader.IsEmptyElement ? null : created;
                        break;
                    case "vertex" when current is not null:
                        var where = $"{path}: object {current.Id} vertex";
                        current.Vertices.Add(new Vector3(
                            ParseFloat(reader.GetAttribute("x"), "x", where),
                            ParseFloat(reader.GetAttribute("y"), "y", where),
                            ParseFloat(reader.GetAttribute("z"), "z", where)));
                        break;
                    case "triangle" when current is not null:
                        var at = $"{path}: object {current.Id} triangle";
                        current.Triangles.Add(ParseIndex(reader.GetAttribute("v1"), "v1", at));
                        current.Triangles.Add(ParseIndex(reader.GetAttribute("v2"), "v2", at));
                        current.Triangles.Add(ParseIndex(reader.GetAttribute("v3"), "v3", at));
                        break;
                    case "component" when current is not null:
                        current.Components.Add(ReadReference(reader, $"{path}: object {current.Id} component"));
                        break;
                    case "item":
                        part.Build.Add(ReadReference(reader, $"{path}: build item"));
                        break;
                }
            }
            // every object is checked, however the tags were nested
            foreach (var model in part.Objects.Values)
            {
                Validate(model, path);
                DropUnusedVertices(model);
            }
            return part;
        }

        /// <summary>
        /// Keeps only vertices that triangles use. Every placed copy of an object transforms all its
        /// vertices, so after this the work per copy is bounded by its triangles, which are capped.
        /// </summary>
        private static void DropUnusedVertices(ModelObject model)
        {
            if (model.Vertices.Count <= model.Triangles.Count)
            {
                return; // already at most three vertices per triangle
            }
            var map = new int[model.Vertices.Count];
            Array.Fill(map, -1);
            var kept = new List<Vector3>(model.Triangles.Count);
            for (var i = 0; i < model.Triangles.Count; i++)
            {
                var vertex = model.Triangles[i];
                if (map[vertex] < 0)
                {
                    map[vertex] = kept.Count;
                    kept.Add(model.Vertices[vertex]);
                }
                model.Triangles[i] = map[vertex];
            }
            model.Vertices.Clear();
            model.Vertices.AddRange(kept);
        }

        private static Reference ReadReference(XmlReader reader, string where)
        {
            var objectId = ParseIndex(reader.GetAttribute("objectid"), "objectid", where);
            var path = reader.GetAttribute("path", ProductionNamespace);
            return new Reference(objectId, path is null ? null : NormalizePath(path), ParseTransform(reader.GetAttribute("transform"), where));
        }

        private static void Validate(ModelObject model, string path)
        {
            var count = model.Vertices.Count;
            foreach (var index in model.Triangles)
            {
                if (index < 0 || index >= count)
                {
                    throw new FormatException($"{path}: object {model.Id} has a triangle corner {index}, but only {count} vertices");
                }
            }
        }

        private static bool IsCore(XmlReader reader) => reader.NamespaceURI is CoreNamespace or "";

        /// <summary>Opens an entry within the size limits, or returns null when the package has no such part.</summary>
        private Stream? TryOpen(string path)
        {
            if (!_entries.TryGetValue(path.TrimStart('/'), out var entry))
            {
                return null;
            }
            // Length comes from the archive's directory and can lie; LimitedStream counts the real bytes.
            if (entry.Length > _maxEntryBytes)
            {
                throw new FormatException($"{path} is too large to read ({entry.Length} bytes uncompressed)");
            }
            return new LimitedStream(entry.Open(), path, _maxEntryBytes, _budget);
        }

        private void Tick()
        {
            if (++_work % CancelCheckInterval == 0)
            {
                _cancel.ThrowIfCancellationRequested();
            }
        }

        private static XmlReaderSettings XmlSettings() => new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            IgnoreProcessingInstructions = true,
            CloseInput = false,
        };

        /// <summary>
        /// Part names are absolute and URI-escaped ("/3D/Objects/object_1.model"); a few writers leave
        /// off the leading slash, which is read as relative to the package root.
        /// </summary>
        private static string NormalizePath(string target)
        {
            var path = Uri.UnescapeDataString(target).Replace('\\', '/');
            return path.StartsWith('/') ? path : "/" + path;
        }
    }

    /// <summary>Uncompressed bytes left for the whole package, shared by all entries.</summary>
    private sealed class ReadBudget
    {
        public ReadBudget(long maxTotalBytes)
        {
            Remaining = maxTotalBytes;
        }

        public long Remaining { get; set; }
    }

    /// <summary>Counts what is really decompressed and stops at the per-entry and package limits.</summary>
    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private readonly string _path;
        private readonly long _maxBytes;
        private readonly ReadBudget _budget;
        private long _read;

        public LimitedStream(Stream inner, string path, long maxBytes, ReadBudget budget)
        {
            _inner = inner;
            _path = path;
            _maxBytes = maxBytes;
            _budget = budget;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var n = _inner.Read(buffer);
            _read += n;
            _budget.Remaining -= n;
            if (_read > _maxBytes)
            {
                throw new FormatException($"{_path} is too large to read (more than {_maxBytes} bytes uncompressed)");
            }
            if (_budget.Remaining < 0)
            {
                throw new FormatException("the 3MF file is too large to read (zip bomb?)");
            }
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
