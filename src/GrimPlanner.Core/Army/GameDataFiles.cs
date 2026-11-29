using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace GrimPlanner.Core.Army;

/// <summary>What a game data file is, read from its root element without loading the whole file.</summary>
public sealed record GameDataFile(string Path, string Id, string Name, bool IsGameSystem, bool IsLibrary, string? GameSystemId, int Revision);

/// <summary>
/// Reads BattleScribe data files: game systems (.gst) and catalogues (.cat), plain or zipped
/// (.gstz, .catz). They come from the internet, so DTDs and external entities are refused and sizes
/// are capped.
/// </summary>
public static class GameDataFiles
{
    public const long MaxFileBytes = 64L * 1024 * 1024;
    /// <summary>Real data nests about 20 levels; much deeper is a crafted file (and slow or worse to walk).</summary>
    public const int MaxXmlDepth = 64;
    public static readonly string[] Extensions = { ".gst", ".cat", ".gstz", ".catz" };

    public static bool IsDataFile(string path) => Extensions.Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    /// <summary>The game data files in a folder (not its subfolders), with their ids; unreadable ones are skipped.</summary>
    public static IReadOnlyList<GameDataFile> Scan(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return Array.Empty<GameDataFile>();
        }
        var found = new List<GameDataFile>();
        foreach (var path in Directory.EnumerateFiles(folder).Where(IsDataFile).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                found.Add(ReadHeader(path));
            }
            catch (Exception e) when (e is FormatException or IOException or XmlException or InvalidDataException or UnauthorizedAccessException)
            {
                // a broken file should not hide the others
            }
        }
        return found;
    }

    public static GameDataFile ReadHeader(string path)
    {
        using var stream = Open(path);
        using var reader = XmlReader.Create(stream, Settings());
        reader.MoveToContent();
        var isSystem = reader.LocalName switch
        {
            "gameSystem" => true,
            "catalogue" => false,
            _ => throw new FormatException($"{System.IO.Path.GetFileName(path)}: not a game system or catalogue"),
        };
        var id = reader.GetAttribute("id") ?? throw new FormatException($"{System.IO.Path.GetFileName(path)}: no id");
        return new GameDataFile(
            path,
            id,
            reader.GetAttribute("name") ?? id,
            isSystem,
            string.Equals(reader.GetAttribute("library"), "true", StringComparison.OrdinalIgnoreCase),
            reader.GetAttribute("gameSystemId"),
            int.TryParse(reader.GetAttribute("revision"), out var revision) ? revision : 0);
    }

    public static XElement Load(string path)
    {
        using (var scan = Open(path))
        using (var reader = XmlReader.Create(scan, Settings()))
        {
            while (reader.Read())
            {
                if (reader.Depth > MaxXmlDepth)
                {
                    throw new FormatException($"{System.IO.Path.GetFileName(path)} is nested deeper than {MaxXmlDepth} levels");
                }
            }
        }
        using var stream = Open(path);
        using var xml = XmlReader.Create(stream, Settings());
        return XDocument.Load(xml).Root ?? throw new FormatException($"{System.IO.Path.GetFileName(path)}: empty");
    }

    /// <summary>The XML of a data file; zipped files hold one XML entry.</summary>
    private static Stream Open(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes)
        {
            throw new FormatException($"{info.Name} is too large");
        }
        var extension = info.Extension.ToLowerInvariant();
        if (extension is not (".gstz" or ".catz"))
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.Entries.FirstOrDefault(e => e.Length > 0) ?? throw new FormatException($"{info.Name}: empty archive");
        if (entry.Length > MaxFileBytes)
        {
            throw new FormatException($"{info.Name}: entry too large");
        }
        // copied out with a hard cap: the entry's declared size can lie
        var buffer = new MemoryStream();
        using (var source = entry.Open())
        {
            CopyCapped(source, buffer, MaxFileBytes, info.Name);
        }
        buffer.Position = 0;
        return buffer;
    }

    internal static void CopyCapped(Stream source, Stream target, long max, string name)
    {
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > max)
            {
                throw new FormatException($"{name} is too large");
            }
            target.Write(chunk, 0, read);
        }
    }

    private static XmlReaderSettings Settings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreWhitespace = true,
        MaxCharactersInDocument = MaxFileBytes,
    };
}
