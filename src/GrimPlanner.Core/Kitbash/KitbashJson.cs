using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using GrimPlanner.Core.Painting;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// JSON for sockets, builds and .grimunit files. Vectors are [x, y, z], matrices 16 numbers in
/// row order, so files stay readable and diffable.
/// </summary>
public static class KitbashJson
{
    public const string UnitFormat = "grimunit";
    /// <summary>
    /// 2: sockets of kind Grip and loose joints; 3: parts that are one split piece of a file (body).
    /// Older GrimPlanners say the file is newer instead of failing (or showing a whole plate).
    /// </summary>
    public const int UnitVersion = 3;
    /// <summary>A unit is one miniature; this keeps a hostile file from building a huge tree.</summary>
    public const int MaxUnitParts = 500;
    /// <summary>Unit files are small JSON; anything larger is not one.</summary>
    public const long MaxUnitFileBytes = 8L * 1024 * 1024;

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new Vector3Converter(), new Matrix4x4Converter() },
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options) ?? throw new FormatException($"empty {typeof(T).Name} JSON");

    /// <summary>A shareable unit: the build plus the sockets of every part it uses.</summary>
    public sealed class UnitFile
    {
        public string Format { get; set; } = UnitFormat;
        public int Version { get; set; } = UnitVersion;
        public required Build Build { get; set; }
        public Dictionary<string, List<Socket>> Sockets { get; set; } = new();
        /// <summary>The build's paint scheme, so the receiver sees the same colours.</summary>
        public ChapterScheme? Scheme { get; set; }
        /// <summary>User paints the build uses (built-in ones are known on every machine).</summary>
        public List<Paint> Paints { get; set; } = new();
        /// <summary>Region roles per part key; the receiver finds the same regions and applies these.</summary>
        public Dictionary<string, List<RegionRole>> Roles { get; set; } = new();
    }

    public const int MaxUnitPaints = 500;

    /// <summary>
    /// Writes a shareable unit. Part files are recorded by file name only: the receiver finds them in
    /// their own library by content, and the sender's folder layout and user name stay private.
    /// </summary>
    public static string WriteUnit(Build build, IReadOnlyDictionary<string, IReadOnlyList<Socket>> sockets,
        ChapterScheme? scheme = null, IEnumerable<Paint>? customPaints = null, IReadOnlyDictionary<string, PartRegions>? regions = null)
    {
        var copy = Read<Build>(Write(build));
        foreach (var node in copy.Nodes)
        {
            node.FilePath = Path.GetFileName(node.FilePath);
        }
        return Write(new UnitFile
        {
            Build = copy,
            Sockets = sockets.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()),
            Scheme = scheme,
            Paints = customPaints?.Where(p => p.IsCustom).ToList() ?? new List<Paint>(),
            Roles = regions?.ToDictionary(kv => kv.Key, kv => kv.Value.Regions.Select(r => r.Role).ToList()) ?? new Dictionary<string, List<RegionRole>>(),
        });
    }

    /// <summary>Reads a .grimunit file; refuses other formats and newer versions instead of guessing.</summary>
    public static UnitFile ReadUnit(string json)
    {
        UnitFile unit;
        try
        {
            unit = Read<UnitFile>(json);
        }
        catch (JsonException error)
        {
            throw new FormatException($"not a valid unit file: {error.Message}", error);
        }
        if (unit.Format != UnitFormat)
        {
            throw new FormatException($"not a unit file (format '{unit.Format}')");
        }
        if (unit.Version > UnitVersion)
        {
            throw new FormatException($"unit file version {unit.Version} is newer than this GrimPlanner understands ({UnitVersion})");
        }
        CheckTree(unit);
        return unit;
    }

    /// <summary>A unit file comes from anywhere: refuse anything that is not one clean tree of parts.</summary>
    private static void CheckTree(UnitFile unit)
    {
        if (unit.Build is null || unit.Build.Nodes is null || unit.Sockets is null)
        {
            throw new FormatException("unit file is missing its build, parts or sockets");
        }
        var nodes = unit.Build.Nodes;
        if (nodes.Count > MaxUnitParts)
        {
            throw new FormatException($"unit file has more than {MaxUnitParts} parts");
        }
        if (nodes.Any(n => n is null || string.IsNullOrEmpty(n.PartKey) || n.FilePath is null))
        {
            throw new FormatException("unit file has a part without a key or file");
        }
        if (nodes.Any(n => n.Body is < 0 or >= Mesh.MeshSplitter.MaxBodies))
        {
            throw new FormatException("unit file has a part with a bad body number");
        }
        if (nodes.Select(n => n.Id).Distinct().Count() != nodes.Count)
        {
            throw new FormatException("unit file has two parts with the same id");
        }
        if (nodes.Count(n => n.ParentId is null) > 1)
        {
            throw new FormatException("unit file has more than one root part");
        }
        var byId = nodes.ToDictionary(n => n.Id);
        foreach (var node in nodes)
        {
            // walk up: every chain must end at the root without meeting a part twice
            var steps = 0;
            for (var current = node; current.ParentId is { } parent; current = byId[parent])
            {
                if (!byId.ContainsKey(parent) || ++steps > nodes.Count)
                {
                    throw new FormatException("unit file has a broken part tree");
                }
            }
        }
        if (unit.Sockets.Values.Any(list => list is null || list.Any(s => s is null)))
        {
            throw new FormatException("unit file has an empty socket list");
        }
        CheckPaint(unit);
    }

    /// <summary>Paint data in a unit file is untrusted too: bounded sizes, valid ids, no paths.</summary>
    private static void CheckPaint(UnitFile unit)
    {
        unit.Paints ??= new List<Paint>();
        unit.Roles ??= new Dictionary<string, List<RegionRole>>();
        foreach (var node in unit.Build.Nodes)
        {
            node.Paint?.Validate();
        }
        unit.Scheme?.Validate();
        if (unit.Paints.Count > MaxUnitPaints || unit.Paints.Any(p => !Paint.IsValidCustom(p)))
        {
            throw new FormatException("unit file has a bad paint");
        }
        unit.Paints = unit.Paints.Select(p => p.Normalized()).ToList();
        if (unit.Roles.Count > MaxUnitParts
            || unit.Roles.Values.Any(list => list is null || list.Count > PartRegions.MaxRegions || list.Any(r => !Enum.IsDefined(r))))
        {
            throw new FormatException("unit file has bad region roles");
        }
    }

    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var values = ReadFloats(ref reader, 3);
            return new Vector3(values[0], values[1], values[2]);
        }

        public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteNumberValue(value.Z);
            writer.WriteEndArray();
        }
    }

    private sealed class Matrix4x4Converter : JsonConverter<Matrix4x4>
    {
        public override Matrix4x4 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var m = ReadFloats(ref reader, 16);
            return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }

        public override void Write(Utf8JsonWriter writer, Matrix4x4 m, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var v in new[] { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 })
            {
                writer.WriteNumberValue(v);
            }
            writer.WriteEndArray();
        }
    }

    private static float[] ReadFloats(ref Utf8JsonReader reader, int count)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"expected an array of {count} numbers");
        }
        var values = new float[count];
        for (var i = 0; i < count; i++)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException($"expected {count} numbers");
            }
            values[i] = reader.GetSingle();
            if (!float.IsFinite(values[i]))
            {
                throw new JsonException("numbers must be finite");
            }
        }
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException($"expected exactly {count} numbers");
        }
        return values;
    }
}
