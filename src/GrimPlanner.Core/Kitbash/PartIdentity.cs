using System.Security.Cryptography;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// A stable key for a part file that survives renames and moves: the file size plus a hash of its
/// first and last megabyte. Sockets and builds refer to parts by this key, so reorganising the
/// library does not lose them. Reading 2 MB is fast even for 500 MB files.
/// </summary>
public static class PartIdentity
{
    private const int SampleBytes = 1 << 20;

    /// <summary>
    /// The key of one split part of a file (see <see cref="Mesh.MeshSplitter"/>): the file's key plus
    /// the body index, so sockets and regions are kept per piece. Null is the whole file: its own key.
    /// </summary>
    public static string ForBody(string fileKey, int? body) => body is { } index ? $"{fileKey}:{index}" : fileKey;

    public static string Compute(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Compute(stream);
    }

    public static string Compute(Stream stream)
    {
        var length = stream.Length;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[(int)Math.Min(SampleBytes, length)];

        stream.Position = 0;
        stream.ReadExactly(buffer);
        hash.AppendData(buffer);
        if (length > SampleBytes)
        {
            var tail = (int)Math.Min(SampleBytes, length - SampleBytes);
            stream.Position = length - tail;
            stream.ReadExactly(buffer.AsSpan(0, tail));
            hash.AppendData(buffer.AsSpan(0, tail));
        }
        return $"{length:x}-{Convert.ToHexString(hash.GetHashAndReset())[..32].ToLowerInvariant()}";
    }
}
