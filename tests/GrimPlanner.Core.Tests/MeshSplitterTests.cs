using System.Numerics;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;

namespace GrimPlanner.Core.Tests;

public sealed class MeshSplitterTests
{
    /// <summary>Several meshes in one, each keeping its own corners (separate shells).</summary>
    private static MeshData Combine(params MeshData[] meshes)
    {
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        foreach (var mesh in meshes)
        {
            var first = vertices.Count;
            vertices.AddRange(mesh.Vertices);
            indices.AddRange(mesh.Indices.Select(i => i + first));
        }
        return new MeshData(vertices.ToArray(), indices.ToArray());
    }

    private static MeshData Moved(MeshData mesh, Vector3 by) => new(mesh.Vertices.Select(v => v + by).ToArray(), mesh.Indices);

    [Fact]
    public void Two_separate_boxes_are_two_parts()
    {
        var mesh = Combine(Shapes.Box(new(0, 0, 0), new(10, 10, 10)), Shapes.Box(new(20, 0, 0), new(30, 10, 10)));

        var parts = MeshSplitter.Split(mesh);

        Assert.Equal(2, parts.Count);
        Assert.Equal(2, MeshSplitter.CountBodies(mesh));
        Assert.All(parts, p => Assert.Equal(12, p.TriangleCount));
        Assert.All(parts, p => Assert.Equal(8, p.Vertices.Length)); // each part has only its own corners
        Assert.Equal(new Vector3(20, 0, 0), parts[1].Bounds().Min); // pieces keep the file's coordinates
    }

    [Fact]
    public void A_crest_modelled_as_its_own_shell_on_top_of_a_helmet_stays_with_it()
    {
        var helmet = Shapes.Box(new(0, 0, 0), new(10, 10, 10));
        var crest = Shapes.Box(new(4, 2, 10.1f), new(6, 8, 14)); // 0.1 mm above the helmet: touching
        var other = Shapes.Box(new(30, 0, 0), new(40, 10, 10));

        var parts = MeshSplitter.Split(Combine(helmet, crest, other));

        Assert.Equal(2, parts.Count);
        Assert.Equal(24, parts[0].TriangleCount);
        Assert.Equal(1, MeshSplitter.CountBodies(Combine(helmet, crest)));
    }

    [Fact]
    public void A_tiny_loose_bit_joins_the_nearest_part()
    {
        var left = Shapes.Grid(20, 10); // 800 triangles each
        var right = Moved(Shapes.Grid(20, 10), new(30, 0, 0));
        var bit = Shapes.Box(new(33, 3, 2), new(34, 4, 3)); // 12 triangles, above the right plate but not touching it

        var parts = MeshSplitter.Split(Combine(left, right, bit));

        Assert.Equal(2, parts.Count);
        Assert.Equal(800, parts[0].TriangleCount);
        Assert.Equal(812, parts[1].TriangleCount);
    }

    [Fact]
    public void The_order_follows_position_not_the_order_in_the_file()
    {
        var a = Shapes.Box(new(0, 0, 0), new(10, 10, 10));
        var b = Shapes.Box(new(20, 0, 0), new(30, 10, 10));
        var c = Shapes.Box(new(20, 20, 0), new(30, 30, 10));

        var forward = MeshSplitter.Split(Combine(a, b, c));
        var backward = MeshSplitter.Split(Combine(c, b, a));

        Assert.Equal(new[] { 0f, 20f, 20f }, forward.Select(p => p.Bounds().Min.X));
        Assert.Equal(new[] { 0f, 0f, 20f }, forward.Select(p => p.Bounds().Min.Y));
        Assert.Equal(forward.Select(p => p.Bounds()), backward.Select(p => p.Bounds()));
        Assert.Equal(forward.Select(p => p.Bounds()), MeshSplitter.Split(Combine(a, b, c)).Select(p => p.Bounds()));
    }

    [Fact]
    public void A_single_part_returns_the_mesh_itself()
    {
        var box = Shapes.Box(new(0, 0, 0), new(10, 10, 10));

        Assert.Same(box, Assert.Single(MeshSplitter.Split(box)));
        Assert.Equal(1, MeshSplitter.CountBodies(box));
        Assert.Same(box, MeshSplitter.Body(box, 0));
        Assert.Equal(1, MeshSplitter.CountBodies(new MeshData(Array.Empty<Vector3>(), Array.Empty<int>())));
    }

    [Fact]
    public void A_body_that_is_not_there_throws()
    {
        var mesh = Combine(Shapes.Box(new(0, 0, 0), new(10, 10, 10)), Shapes.Box(new(20, 0, 0), new(30, 10, 10)));

        Assert.Equal(20, MeshSplitter.Body(mesh, 1).Bounds().Min.X);
        Assert.Throws<ArgumentOutOfRangeException>(() => MeshSplitter.Body(mesh, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => MeshSplitter.Body(mesh, -1));
    }

    [Fact]
    public void A_soup_of_tiny_shells_is_one_part()
    {
        var boxes = Enumerable.Range(0, MeshSplitter.MaxBodies + 1).Select(i => Shapes.Box(new(i * 3, 0, 0), new(i * 3 + 1, 1, 1))).ToArray();

        Assert.Equal(1, MeshSplitter.CountBodies(Combine(boxes)));
    }
}

public sealed class SplitBuildTests
{
    [Fact]
    public void A_body_key_differs_from_the_file_key_and_the_whole_file_keeps_its_own()
    {
        Assert.Equal("1a-abc", PartIdentity.ForBody("1a-abc", null));
        Assert.Equal("1a-abc:0", PartIdentity.ForBody("1a-abc", 0));
        Assert.NotEqual(PartIdentity.ForBody("1a-abc", 0), PartIdentity.ForBody("1a-abc", 1));
    }

    [Fact]
    public void Split_pieces_stay_where_the_file_was_and_children_hang_from_the_first()
    {
        var build = new Build();
        var body = build.Add("body", "body.stl", "Body");
        var plate = build.Add("plate", "plate.stl", "Helmets", body, Matrix4x4.CreateTranslation(5, 0, 0));
        var helmet = build.Add("helm", "helm.stl", "Helm", plate, Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateTranslation(1, 2, 3));
        var after = build.Add("arm", "arm.stl", "Arm", body);
        var plateWorld = build.WorldTransform(plate);
        var helmetWorld = build.WorldTransform(helmet);

        var pieces = build.Split(plate, 3);

        Assert.Equal(new[] { "Helmets · 1", "Helmets · 2", "Helmets · 3" }, pieces.Select(p => p.Name));
        Assert.Equal(new int?[] { 0, 1, 2 }, pieces.Select(p => p.Body));
        Assert.Equal(new[] { "plate:0", "plate:1", "plate:2" }, pieces.Select(p => p.PartKey));
        Assert.All(pieces, p => Assert.Equal("plate.stl", p.FilePath));
        Assert.All(pieces, p => Assert.Equal(body.Id, p.ParentId));
        Assert.All(pieces, p => Assert.Equal(plateWorld, build.WorldTransform(p)));
        Assert.Null(build.Find(plate.Id));
        Assert.Equal(new[] { body, pieces[0], pieces[1], pieces[2], helmet, after }, build.Nodes); // in the old node's place
        Assert.Equal(pieces[0].Id, helmet.ParentId);
        Assert.Null(helmet.Attachment);
        var moved = build.WorldTransform(helmet);
        Assert.True(Vector3.Distance(helmetWorld.Translation, moved.Translation) < 1e-4f);
    }

    [Fact]
    public void Splitting_the_root_keeps_one_root()
    {
        var build = new Build();
        var root = build.Add("plate", "plate.stl", "Plate", local: Matrix4x4.CreateTranslation(0, 0, 4));
        var arm = build.Add("arm", "arm.stl", "Arm", root);

        var pieces = build.Split(root, 2);

        Assert.Same(pieces[0], build.Root);
        Assert.Equal(pieces[0].Id, pieces[1].ParentId);
        Assert.Equal(pieces[0].Id, arm.ParentId);
        Assert.Equal(new Vector3(0, 0, 4), build.WorldTransform(pieces[1]).Translation);
    }

    [Fact]
    public void Only_a_whole_file_splits_and_into_at_least_two_pieces()
    {
        var build = new Build();
        var plate = build.Add("plate", "plate.stl", "Plate");

        Assert.Throws<ArgumentOutOfRangeException>(() => build.Split(plate, 1));
        var pieces = build.Split(plate, 2);
        Assert.Throws<InvalidOperationException>(() => build.Split(pieces[0], 2));
    }

    [Fact]
    public void A_piece_survives_saving_and_unit_files_and_old_builds_read_as_whole_files()
    {
        var build = new Build();
        var root = build.Add("body", "C:/lib/body.stl", "Body");
        var plate = build.Add("plate", "C:/lib/plate.stl", "Plate", root);
        var pieces = build.Split(plate, 2);

        var saved = KitbashJson.Read<Build>(KitbashJson.Write(build));
        var unit = KitbashJson.ReadUnit(KitbashJson.WriteUnit(build, new Dictionary<string, IReadOnlyList<Socket>>()));

        Assert.Equal(1, saved.Find(pieces[1].Id)!.Body);
        Assert.Null(saved.Find(root.Id)!.Body);
        Assert.Equal(1, unit.Build.Find(pieces[1].Id)!.Body);
        Assert.Equal(3, unit.Version);
        var old = KitbashJson.Read<Build>("{ \"nodes\": [ { \"partKey\": \"k\", \"filePath\": \"f.stl\" } ] }");
        Assert.Null(old.Nodes[0].Body);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(MeshSplitter.MaxBodies)]
    public void A_unit_file_with_a_bad_body_number_is_refused(int body)
    {
        var json = "{ \"format\": \"grimunit\", \"version\": 3, \"build\": { \"nodes\": [ { \"partKey\": \"k:0\", \"filePath\": \"f.stl\", \"body\": " + body + " } ] }, \"sockets\": {} }";

        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(json));
    }
}
