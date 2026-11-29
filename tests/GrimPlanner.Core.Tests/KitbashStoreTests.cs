using System.Numerics;
using GrimPlanner.Core.Kitbash;

namespace GrimPlanner.Core.Tests;

public sealed class KitbashStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly KitbashStore _store;

    public KitbashStoreTests() => _store = new KitbashStore(Path.Combine(_folder.Path, "data", "kitbash.db"));

    public void Dispose()
    {
        _store.Dispose();
        _folder.Dispose();
    }

    private static readonly Socket Neck = new(SocketKind.Neck, new Vector3(0, 0, 30), Vector3.UnitZ, -Vector3.UnitY, "neck");

    private static Build SampleBuild(string? modelId = "Space Marines/Raven Guard/Named Characters/Corvan Vael/Neo")
    {
        var build = new Build { Name = "Corvan Vael", ModelId = modelId };
        var body = build.Add("body-key", @"C:\lib\body.stl", "body");
        var head = build.Add("head-key", @"C:\lib\head.stl", "head", body);
        build.Attach(head, body, Neck, new Socket(SocketKind.Neck, new Vector3(5, 5, 0), -Vector3.UnitZ, -Vector3.UnitY), rollRadians: 0.3f);
        return build;
    }

    [Fact]
    public void Sockets_round_trip_by_part_key()
    {
        Assert.Null(_store.GetSockets("body-key"));

        _store.SaveSockets("body-key", @"C:\lib\body.stl", new[] { Neck });
        _store.SaveSockets("body-key", @"D:\moved\body.stl", new[] { Neck, Neck with { Kind = SocketKind.Back, Label = null } });

        var sockets = _store.GetSockets("body-key")!;
        Assert.Equal(2, sockets.Count);
        Assert.Equal(Neck, sockets[0]);
        Assert.Equal(SocketKind.Back, sockets[1].Kind);
    }

    [Fact]
    public void Builds_round_trip_with_transforms_and_attachments()
    {
        var build = SampleBuild();

        _store.SaveBuild(build);
        var loaded = _store.GetBuild(build.Id)!;

        Assert.Equal(build.Name, loaded.Name);
        Assert.Equal(2, loaded.Nodes.Count);
        var head = loaded.Nodes.Single(n => n.Name == "head");
        Assert.Equal(build.Nodes.Single(n => n.Name == "head").LocalTransform, head.LocalTransform);
        Assert.Equal(0.3f, head.Attachment!.RollRadians);
        Assert.Equal(SocketKind.Neck, head.Attachment.ParentKind);
        Assert.Equal(loaded.Root!.Id, head.ParentId);
    }

    [Fact]
    public void Only_one_preset_per_model()
    {
        var first = SampleBuild();
        first.IsPreset = true;
        _store.SaveBuild(first);
        var second = SampleBuild();
        second.Name = "Corvan Vael (bolter)";
        second.IsPreset = true;
        _store.SaveBuild(second);

        Assert.Equal(second.Id, _store.GetPreset(first.ModelId!)!.Id);
        Assert.False(_store.GetBuild(first.Id)!.IsPreset);
        Assert.Equal(1, _store.ListBuilds().Count(b => b.IsPreset));
    }

    [Fact]
    public void List_and_delete()
    {
        var build = SampleBuild(modelId: null);
        _store.SaveBuild(build);

        var summary = Assert.Single(_store.ListBuilds());
        Assert.Equal(2, summary.PartCount);
        Assert.True(_store.DeleteBuild(build.Id));
        Assert.Empty(_store.ListBuilds());
        Assert.False(_store.DeleteBuild(build.Id));
    }

    [Fact]
    public void Data_survives_reopening_the_database()
    {
        var path = Path.Combine(_folder.Path, "other.db");
        var build = SampleBuild();
        using (var store = new KitbashStore(path))
        {
            store.SaveBuild(build);
        }

        using var reopened = new KitbashStore(path);
        Assert.NotNull(reopened.GetBuild(build.Id));
    }
}

public sealed class UnitFileTests
{
    [Fact]
    public void Unit_file_carries_the_build_and_its_sockets()
    {
        var build = new Build { Name = "test" };
        var body = build.Add("k1", "body.stl", "body");
        build.Add("k2", "head.stl", "head", body, Matrix4x4.CreateTranslation(1, 2, 3));
        var sockets = new Dictionary<string, IReadOnlyList<Socket>> { ["k1"] = new[] { new Socket(SocketKind.Neck, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitY) } };

        var unit = KitbashJson.ReadUnit(KitbashJson.WriteUnit(build, sockets));

        Assert.Equal(2, unit.Build.Nodes.Count);
        Assert.Equal(new Vector3(1, 2, 3), unit.Build.Nodes[1].LocalTransform.Translation);
        Assert.Equal(SocketKind.Neck, Assert.Single(unit.Sockets["k1"]).Kind);
    }

    [Theory]
    [InlineData("""{ "format": "something", "version": 1, "build": { "nodes": [] } }""")]
    [InlineData("""{ "format": "grimunit", "version": 99, "build": { "nodes": [] } }""")]
    [InlineData("""{ "format": "grimunit", "version": 1, "build": { "nodes": [ { "partKey": "a", "filePath": "a", "localTransform": [1,0,0] } ] } }""")]
    [InlineData("not json")]
    public void Foreign_newer_or_broken_files_are_refused(string json)
    {
        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(json));
    }

    [Fact]
    public void Broken_part_tree_is_refused()
    {
        var json = """
            { "format": "grimunit", "version": 1, "build": { "nodes": [
              { "id": "00000000-0000-0000-0000-000000000001", "partKey": "a", "filePath": "a" },
              { "id": "00000000-0000-0000-0000-000000000002", "partKey": "b", "filePath": "b", "parentId": "00000000-0000-0000-0000-000000000009" } ] } }
            """;

        Assert.Throws<FormatException>(() => KitbashJson.ReadUnit(json));
    }
}
