using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

/// <summary>Untrusted unit files, locating moved parts, and plate layout edge cases.</summary>
public sealed class KitbashSafetyTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private const string A = "00000000-0000-0000-0000-00000000000a";
    private const string B = "00000000-0000-0000-0000-00000000000b";
    private const string C = "00000000-0000-0000-0000-00000000000c";

    private static string Unit(string nodes) =>
        "{ \"format\": \"grimunit\", \"version\": 1, \"build\": { \"nodes\": [" + nodes + "] }, \"sockets\": {} }";

    private static string Node(string id, string? parent = null) =>
        $"{{ \"id\": \"{id}\", \"partKey\": \"k\", \"filePath\": \"f.stl\"{(parent is null ? "" : $", \"parentId\": \"{parent}\"")} }}";

    [Theory]
    [InlineData("cycle away from the root")]
    [InlineData("self parent")]
    [InlineData("duplicate ids")]
    public void Hostile_part_trees_are_refused(string kind)
    {
        var nodes = kind switch
        {
            "cycle away from the root" => string.Join(",", Node(A), Node(B, C), Node(C, B)),
            "self parent" => string.Join(",", Node(A), Node(B, B)),
            _ => string.Join(",", Node(A), Node(A, A)),
        };

        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(Unit(nodes)));
    }

    [Theory]
    [InlineData("{ \"format\": \"grimunit\", \"version\": 1, \"build\": null }")]
    [InlineData("{ \"format\": \"grimunit\", \"version\": 1, \"build\": { \"nodes\": null } }")]
    [InlineData("{ \"format\": \"grimunit\", \"version\": 1, \"build\": { \"nodes\": [ null ] } }")]
    [InlineData("{ \"format\": \"grimunit\", \"version\": 1, \"build\": { \"nodes\": [] }, \"sockets\": { \"k\": null } }")]
    public void Missing_pieces_give_a_format_error_not_a_crash(string json)
    {
        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(json));
    }

    [Fact]
    public void Exported_units_carry_file_names_only_and_no_derived_fields()
    {
        var build = new Build { Name = "x" };
        build.Add("k", Path.Combine(_folder.Path, "private", "user", "body.stl"), "body");

        var json = KitbashJson.WriteUnit(build, new Dictionary<string, IReadOnlyList<Socket>>());

        Assert.Contains("\"filePath\": \"body.stl\"", json);
        Assert.DoesNotContain("private", json);
        Assert.DoesNotContain("\"root\"", json);
        Assert.DoesNotContain("displayName", KitbashJson.Write(new Socket(SocketKind.Neck, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY)));
        Assert.Equal(Path.Combine(_folder.Path, "private", "user", "body.stl"), build.Nodes[0].FilePath); // original untouched
    }

    [Fact]
    public void Renamed_part_is_found_by_content_inside_the_library_only()
    {
        var library = Path.Combine(_folder.Path, "library");
        var original = _folder.File("library/kit/head.stl", StlFiles.Binary(StlFiles.Tetrahedron(), header: "head"));
        var key = PartIdentity.Compute(original);
        var renamed = Path.Combine(library, "other", "helmet v2.stl");
        Directory.CreateDirectory(Path.GetDirectoryName(renamed)!);
        File.Move(original, renamed);
        var outside = _folder.File("outside/head.stl", StlFiles.Binary(StlFiles.Tetrahedron(), header: "head"));
        var files = new[] { (renamed, new FileInfo(renamed).Length) };

        Assert.Equal(renamed, PartLocator.Locate(key, "head.stl", new[] { library }, files, PartIdentity.Compute));
        // a path outside the library is not returned, even when it holds the right content
        Assert.Equal(renamed, PartLocator.Locate(key, outside, new[] { library }, files, PartIdentity.Compute));
        Assert.Null(PartLocator.Locate(key, outside, new[] { library }, Array.Empty<(string, long)>(), PartIdentity.Compute));
        Assert.Null(PartLocator.Locate("not-a-key", "head.stl", new[] { library }, files, PartIdentity.Compute));
    }

    [Fact]
    public void Library_folder_with_a_trailing_separator_still_contains_its_files()
    {
        var library = Path.Combine(_folder.Path, "library") + Path.DirectorySeparatorChar;
        var part = _folder.File("library/kit/a.stl");
        var key = PartIdentity.Compute(part);

        Assert.Equal(part, PartLocator.Locate(key, part, new[] { library }, Array.Empty<(string, long)>(), PartIdentity.Compute));
        Assert.Null(PartLocator.Locate(key, part, new[] { library.TrimEnd(Path.DirectorySeparatorChar) + "2" }, Array.Empty<(string, long)>(), PartIdentity.Compute));
    }

    [Fact]
    public void Unreadable_candidates_are_skipped()
    {
        var library = Path.Combine(_folder.Path, "library");
        var part = _folder.File("library/a.stl");
        var key = PartIdentity.Compute(part);
        var files = new[] { (part, new FileInfo(part).Length) };

        var found = PartLocator.Locate(key, "a.stl", new[] { library }, files, _ => throw new IOException("locked"));

        Assert.Null(found);
    }

    [Fact]
    public void Oversize_part_does_not_overlap_the_next_plate()
    {
        var path = Path.Combine(_folder.Path, "plates.3mf");
        var parts = new List<(string, MeshData)>
        {
            ("wide", ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(400, 50, 10))),
            ("small", ThreeMfWriterTests.Box(Vector3.Zero, new Vector3(20, 20, 10))),
        };

        var layout = ThreeMfWriter.Write(path, parts, plateWidth: 256, plateDepth: 256);
        var starts = ThreeMfWriter.PlateStarts(layout, parts, 256);

        Assert.Equal(2, layout.PlateCount);
        Assert.True(starts[1] >= 400 + ThreeMfWriter.PlateGap, $"second plate starts at {starts[1]}");
    }

    [Fact]
    public void Non_finite_coordinates_are_rejected()
    {
        var obj = "v 0 0 0\nv 1 0 0\nv nan 1 0\nf 1 2 3\n";

        Assert.Throws<FormatException>(() => ObjReader.Read(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(obj))));
    }
}
