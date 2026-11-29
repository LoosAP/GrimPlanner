using System.Collections.Concurrent;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Library;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.App.Builder;

/// <summary>Everything the builder needs about one part file, read once.</summary>
public sealed record PartAssets(
    string Path,
    string Key,
    PreparedMesh Display,
    MeshData Working,
    System.Numerics.Vector3 Min,
    System.Numerics.Vector3 Max)
{
    public PartBounds Bounds(string name) => new(name, Min, Max);
}

/// <summary>
/// Loads part files for the builder off the main thread and keeps them: the display mesh (reduced
/// on weak machines), a lighter working copy in file space for clicking and socket finding, the
/// part key and bounds. Sockets come from the store, or are proposed from the working copy.
/// </summary>
public sealed class PartCache
{
    private const int WorkingTriangles = 80_000;
    private readonly ConcurrentDictionary<string, Lazy<Task<PartAssets>>> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PartBounds> _bounds = new(StringComparer.OrdinalIgnoreCase);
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

    public Task<PartAssets> Get(string path)
    {
        var task = _assets.GetOrAdd(path, p => new Lazy<Task<PartAssets>>(() => Task.Run(() => Load(p)))).Value;
        // a failed load is not kept: the next request tries again (the file may have been fixed)
        task.ContinueWith(t => _assets.TryRemove(path, out _), TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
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

    /// <summary>Saved sockets of a part, or proposals when the part was never set up.</summary>
    public async Task<(IReadOnlyList<Socket> Sockets, bool Saved)> SocketsFor(string path, KitbashStore store, PartType type, string name)
    {
        var assets = await Get(path);
        if (store.GetSockets(assets.Key) is { } saved)
        {
            return (saved, true);
        }
        var proposals = await Task.Run(() => SocketFinder.Propose(assets.Working, type, name));
        return (proposals.Select(p => p.Socket).ToList(), false);
    }

    private PartAssets Load(string path)
    {
        var source = MeshFiles.Read(path);
        var (min, max) = source.Bounds();
        var working = source.TriangleCount > WorkingTriangles ? MeshReducer.Reduce(source, WorkingTriangles) : source;
        var display = MeshLoader.FromMesh(source, DisplayLimit);
        return new PartAssets(path, KeyOf(path), display, working, min, max);
    }
}
