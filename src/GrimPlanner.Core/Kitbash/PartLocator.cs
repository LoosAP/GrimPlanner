using System.Globalization;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// Finds a part file again by its <see cref="PartIdentity"/> key, for builds whose files were moved
/// or renamed and for unit files from another computer. Only files inside the library are opened:
/// a path written in a unit file is never trusted on its own (it could point to a network share or
/// a device).
/// </summary>
public static class PartLocator
{
    /// <summary>The file size encoded at the start of a part key, or null for a malformed key.</summary>
    public static long? SizeOf(string partKey)
    {
        var dash = partKey.IndexOf('-');
        return dash > 0 && long.TryParse(partKey.AsSpan(0, dash), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size)
            ? size
            : null;
    }

    /// <param name="recordedPath">Where the part was seen last (may be just a file name).</param>
    /// <param name="libraryRoots">Library folders; only files under them are opened.</param>
    /// <param name="libraryFiles">Every model file of the library with its size.</param>
    /// <param name="keyOf">Computes a file's key (reads it).</param>
    public static string? Locate(string partKey, string recordedPath, IEnumerable<string> libraryRoots,
        IEnumerable<(string Path, long Size)> libraryFiles, Func<string, string> keyOf)
    {
        var roots = libraryRoots.Select(Normalise).Where(r => r.Length > 0).ToList();
        if (Path.IsPathFullyQualified(recordedPath) && IsUnder(recordedPath, roots) && Matches(recordedPath, partKey, keyOf))
        {
            return recordedPath;
        }
        if (SizeOf(partKey) is not { } size)
        {
            return null;
        }
        var name = Path.GetFileName(recordedPath);
        var candidates = libraryFiles
            .Where(f => f.Size == size && IsUnder(f.Path, roots))
            .OrderByDescending(f => string.Equals(Path.GetFileName(f.Path), name, StringComparison.OrdinalIgnoreCase));
        foreach (var (path, _) in candidates)
        {
            if (Matches(path, partKey, keyOf))
            {
                return path;
            }
        }
        return null;
    }

    private static bool Matches(string path, string partKey, Func<string, string> keyOf)
    {
        try
        {
            return File.Exists(path) && keyOf(path) == partKey;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false; // locked, unreadable or odd path: treat as not this part
        }
    }

    private static bool IsUnder(string path, IReadOnlyList<string> roots)
    {
        var full = Normalise(path);
        return roots.Any(root =>
        {
            // "C:\" and "/" already end with a separator; other roots get one so "lib2" isn't inside "lib"
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static string Normalise(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Empty;
        }
    }
}
