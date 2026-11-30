using System.Collections.Concurrent;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.App.Builder;

/// <summary>Everything the builder needs about one part file (or one split part of it), read once.</summary>
public sealed record PartAssets(
    string Path,
    int? Body,
    string Key,
    PreparedMesh Display,
    MeshData Working,
    System.Numerics.Vector3 Min,
    System.Numerics.Vector3 Max)
{
    public PartBounds Bounds(string name) => new(name, Min, Max);

    /// <summary>The file and body together (<see cref="PartCache.PieceKey"/>).</summary>
    public string Piece => PartCache.PieceKey(Path, Body);
}

/// <summary>
/// Loads part files for the builder off the main thread and keeps them: the display mesh (reduced
/// on weak machines), a lighter working copy in file space for clicking and socket finding, the
/// part key and bounds. Sockets come from the store, or are proposed from the working copy. A split
/// part of a file (<see cref="MeshSplitter"/>) is cached on its own, next to the whole file.
/// </summary>
public sealed class PartCache
{
    private const int WorkingTriangles = 80_000;
    private readonly ConcurrentDictionary<string, Lazy<Task<PartAssets>>> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PartBounds> _bounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<int>>> _bodyCounts = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// A file's split parts while its pieces load: split once, not once per piece (a 2.4 M-triangle
    /// plate took about 1 s and 200 MB per piece). Dropped as soon as no piece load is using it, so
    /// the pieces opened together share one split and nothing outlives them.
    /// </summary>
    private readonly ConcurrentDictionary<string, SplitFile> _splits = new(StringComparer.OrdinalIgnoreCase);

    private sealed class SplitFile
    {
        public required Lazy<IReadOnlyList<MeshData>> Parts { get; init; }
        public int Loading;
    }
    private volatile Box? _displayLimit;

    private sealed record Box(int? Value);

    /// <summary>
    /// Triangle limit for display meshes. Set it on the main thread (it depends on the GPU name the
    /// renderer reports); loading reads only this value.
    /// </summary>
    public int? DisplayLimit
    {
        get => _displayLimit?.Value;
        set => _displayLimit = new Box(value);
    }

    /// <summary>A part file, or split part <paramref name="body"/> of it when set.</summary>
    public Task<PartAssets> Get(string path, int? body = null)
    {
        var piece = PieceKey(path, body);
        var task = _assets.GetOrAdd(piece, _ => new Lazy<Task<PartAssets>>(() => Task.Run(() => Load(path, body)))).Value;
        // a failed load is not kept: the next request tries again (the file may have been fixed)
        task.ContinueWith(t => _assets.TryRemove(piece, out _), TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return task;
    }

    /// <summary>
    /// The cache key of a file or of one split part of it; a whole file is its path. "|" can't be
    /// part of a Windows path, so a piece never collides with a file.
    /// </summary>
    public static string PieceKey(string path, int? body) => body is { } index ? $"{path}|{index}" : path;

    /// <summary>How many split parts a file has (<see cref="MeshSplitter.CountBodies"/>, 1 for one part); counted once per file, off the main thread.</summary>
    public Task<int> BodiesOf(string path)
    {
        var task = _bodyCounts.GetOrAdd(path, p => new Lazy<Task<int>>(() => Task.Run(() => MeshSplitter.CountBodies(MeshFiles.Read(p))))).Value;
        task.ContinueWith(t => _bodyCounts.TryRemove(path, out _), TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return task;
    }

    /// <summary>The part key without loading the mesh (reads 2 MB at most).</summary>
    public string KeyOf(string path) => _keys.GetOrAdd(path, PartIdentity.Compute);

    /// <summary>
    /// Bounds of a part file. Reads the mesh but keeps only the box (auto-assembly measures every part
    /// of every loadout; keeping all their meshes would fill the memory). Blocking: call off the main thread.
    /// </summary>
    public PartBounds BoundsOf(string path)
    {
        if (_assets.TryGetValue(path, out var loaded) && loaded.IsValueCreated && loaded.Value.IsCompletedSuccessfully)
        {
            return loaded.Value.Result.Bounds(System.IO.Path.GetFileName(path));
        }
        return _bounds.GetOrAdd(path, p =>
        {
            var (min, max) = MeshFiles.Read(p).Bounds();
            return new PartBounds(System.IO.Path.GetFileName(p), min, max);
        });
    }

    /// <summary>
    /// Saved sockets of a part, or proposals when the part was never set up (with the joints it
    /// learned, which are saved without setting it up: see <see cref="JointMemory.IsSetUp"/>).
    /// </summary>
    public async Task<(IReadOnlyList<Socket> Sockets, bool Saved)> SocketsFor(string path, KitbashStore store, PartType type, string name, int? body = null)
    {
        var assets = await Get(path, body);
        var saved = store.GetSockets(assets.Key);
        if (JointMemory.IsSetUp(saved))
        {
            return (saved!, true);
        }
        var proposals = await Task.Run(() => SocketFinder.Propose(assets.Working, type, name));
        return (JointMemory.WithJoints(proposals.Select(p => p.Socket), saved), false);
    }

    private PartAssets Load(string path, int? body)
    {
        var source = body is { } index ? PieceOf(path, index) : MeshFiles.Read(path);
        var (min, max) = source.Bounds();
        var working = source.TriangleCount > WorkingTriangles ? MeshReducer.Reduce(source, WorkingTriangles) : source;
        var display = MeshLoader.FromMesh(source, DisplayLimit);
        return new PartAssets(path, body, PartIdentity.ForBody(KeyOf(path), body), display, working, min, max);
    }

    /// <summary>Split part <paramref name="index"/> of a file, from a split made once for all its pieces.</summary>
    private MeshData PieceOf(string path, int index)
    {
        SplitFile split;
        while (true)
        {
            split = _splits.GetOrAdd(path, p => new SplitFile { Parts = new Lazy<IReadOnlyList<MeshData>>(() => MeshSplitter.Split(MeshFiles.Read(p))) });
            if (Interlocked.Increment(ref split.Loading) > 0)
            {
                break;
            }
            // the entry was just being dropped: take a fresh one
            Interlocked.Decrement(ref split.Loading);
            _splits.TryRemove(new KeyValuePair<string, SplitFile>(path, split));
        }
        try
        {
            var parts = split.Parts.Value; // a broken file throws here and is read again next time
            if (index < 0 || index >= parts.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), $"the file has {parts.Count} parts");
            }
            return parts[index];
        }
        finally
        {
            if (Interlocked.Decrement(ref split.Loading) == 0 && Interlocked.CompareExchange(ref split.Loading, int.MinValue, 0) == 0)
            {
                _splits.TryRemove(new KeyValuePair<string, SplitFile>(path, split)); // only this entry, not a newer one
            }
        }
    }
}
