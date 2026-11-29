using System.Security.Cryptography;
using System.Text;

namespace GrimPlanner.Core.Cache;

/// <summary>
/// Where thumbnails live on disk. The file name is a hash of the source path, its size, its
/// modification time and the thumbnail size, so an edited or replaced model gets a new picture.
/// </summary>
public sealed class ThumbnailCache
{
    private readonly string _folder;

    public ThumbnailCache(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder => _folder;

    public string PathFor(string sourcePath, int thumbnailSize)
    {
        var info = new FileInfo(sourcePath);
        var stamp = info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "missing";
        var text = $"{Path.GetFullPath(sourcePath).ToLowerInvariant()}|{stamp}|{thumbnailSize}";
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        return Path.Combine(_folder, hash[..2], hash + ".png");
    }

    public bool TryGet(string sourcePath, int thumbnailSize, out string cachedPath)
    {
        cachedPath = PathFor(sourcePath, thumbnailSize);
        if (!File.Exists(cachedPath))
        {
            return false;
        }
        File.SetLastAccessTimeUtc(cachedPath, DateTime.UtcNow);
        return true;
    }

    /// <summary>Deletes least recently used thumbnails until the folder fits the limit.</summary>
    public int Trim(long maxBytes)
    {
        if (!Directory.Exists(_folder))
        {
            return 0;
        }
        var files = new DirectoryInfo(_folder).EnumerateFiles("*.png", SearchOption.AllDirectories)
            .OrderBy(f => f.LastAccessTimeUtc)
            .ToList();
        var total = files.Sum(f => f.Length);
        var removed = 0;
        foreach (var file in files)
        {
            if (total <= maxBytes)
            {
                break;
            }
            var length = file.Length;
            try
            {
                file.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue; // being written or locked; try again next time
            }
            total -= length;
            removed++;
        }
        return removed;
    }
}
