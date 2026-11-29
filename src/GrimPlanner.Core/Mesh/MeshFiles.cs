namespace GrimPlanner.Core.Mesh;

/// <summary>Picks the reader for a mesh file by its extension, so callers need not know the formats.</summary>
public static class MeshFiles
{
    public static bool CanRead(string path) => Path.GetExtension(path).ToLowerInvariant() is ".stl" or ".obj" or ".3mf";

    /// <param name="maxUnpackedBytes">Cap on what a 3MF may unpack to; null uses the reader's own limit.</param>
    /// <exception cref="NotSupportedException">The extension is not one of .stl, .obj or .3mf.</exception>
    public static MeshData Read(string path, CancellationToken cancel = default, long? maxUnpackedBytes = null) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".stl" => StlReader.Read(path, cancel),
            ".obj" => ObjReader.Read(path, cancel),
            ".3mf" => maxUnpackedBytes is { } max ? ThreeMfReader.Read(path, max, cancel) : ThreeMfReader.Read(path, cancel),
            var other => throw new NotSupportedException($"cannot read '{other}' mesh files: {path}"),
        };
}
