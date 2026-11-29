using System.IO.Compression;

namespace GrimPlanner.Core.Army;

/// <summary>
/// Puts game data files into the app's game data folder: from a downloaded zip or a folder/zip the
/// user picks. Only .gst/.cat/.gstz/.catz files are taken, by plain file name (no folders from the
/// archive survive, so nothing can be written outside the target), with caps on count and size.
/// The old files are replaced only once every new one was written.
/// </summary>
public static class GameDataImport
{
    public const int MaxFiles = 400;
    public const long MaxArchiveBytes = 200L * 1024 * 1024;
    public const long MaxTotalBytes = 1024L * 1024 * 1024;

    /// <summary>Extracts the data files of a zip into <paramref name="target"/>; returns how many were taken.</summary>
    public static int FromZip(Stream zip, string target)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        var entries = archive.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name) && GameDataFiles.IsDataFile(e.Name))
            .ToList();
        if (entries.Count == 0)
        {
            throw new FormatException("the archive holds no game system or catalogue files");
        }
        if (entries.Count > MaxFiles)
        {
            throw new FormatException($"the archive holds more than {MaxFiles} data files");
        }
        return Replace(target, staging =>
        {
            long total = 0;
            foreach (var entry in entries)
            {
                var name = SafeName(entry.Name);
                using var source = entry.Open();
                using var output = File.Create(Path.Combine(staging, name));
                var before = output.Length;
                GameDataFiles.CopyCapped(source, output, GameDataFiles.MaxFileBytes, name);
                total += output.Length - before;
                if (total > MaxTotalBytes)
                {
                    throw new FormatException("the archive unpacks to more than 1 GB");
                }
            }
            return entries.Count;
        });
    }

    /// <summary>Copies the data files of a folder (not its subfolders) into <paramref name="target"/>.</summary>
    public static int FromFolder(string folder, string target)
    {
        var files = Directory.EnumerateFiles(folder).Where(GameDataFiles.IsDataFile).Take(MaxFiles + 1).ToList();
        if (files.Count == 0)
        {
            throw new FormatException("the folder holds no game system or catalogue files");
        }
        if (files.Count > MaxFiles)
        {
            throw new FormatException($"the folder holds more than {MaxFiles} data files");
        }
        return Replace(target, staging =>
        {
            foreach (var file in files)
            {
                if (new FileInfo(file).Length > GameDataFiles.MaxFileBytes)
                {
                    throw new FormatException($"{Path.GetFileName(file)} is too large");
                }
                File.Copy(file, Path.Combine(staging, SafeName(Path.GetFileName(file))), overwrite: true);
            }
            return files.Count;
        });
    }

    /// <summary>The bare file name, refusing anything that could point elsewhere.</summary>
    private static string SafeName(string name)
    {
        var bare = Path.GetFileName(name.Replace('\\', '/').Split('/').Last());
        if (string.IsNullOrWhiteSpace(bare) || bare is "." or ".." || bare.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new FormatException($"bad file name in game data: {name}");
        }
        return bare;
    }

    /// <summary>Writes into a fresh staging folder, then swaps it in for <paramref name="target"/>.</summary>
    private static int Replace(string target, Func<string, int> fill)
    {
        var full = Path.GetFullPath(target);
        var parent = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(parent);
        var name = Path.GetFileName(full);
        foreach (var leftover in Directory.GetDirectories(parent, name + ".new-*").Concat(Directory.GetDirectories(parent, name + ".old-*")))
        {
            TryDelete(leftover);
        }
        var staging = Path.Combine(parent, name + ".new-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        int count;
        try
        {
            count = fill(staging);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
        var old = Directory.Exists(full) ? full + ".old-" + Guid.NewGuid().ToString("N") : null;
        if (old is not null)
        {
            Directory.Move(full, old);
        }
        try
        {
            Directory.Move(staging, full);
        }
        catch
        {
            // put the old data back; the new files stay in staging and are removed next time
            if (old is not null && !Directory.Exists(full))
            {
                Directory.Move(old, full);
            }
            throw;
        }
        if (old is not null)
        {
            TryDelete(old); // a file still open elsewhere: removed on the next import
        }
        return count;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
