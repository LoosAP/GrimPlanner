using System.Numerics;
using System.Text.Json.Serialization;

namespace GrimPlanner.Core.Kitbash;

/// <summary>
/// One part placed in a build. Its transform is relative to its parent (child file space → parent
/// file space, row-vector convention); the root's parent is the build itself.
/// </summary>
public sealed class BuildNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary><see cref="PartIdentity"/> key of the part file.</summary>
    public required string PartKey { get; set; }
    /// <summary>Where the file was last seen; used to find it again, the key decides identity.</summary>
    public required string FilePath { get; set; }
    /// <summary>Which split part of the file this node shows (see <see cref="Mesh.MeshSplitter"/>); null is the whole file.</summary>
    public int? Body { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    /// <summary>The parent socket this node is snapped to, if any (otherwise placed freely).</summary>
    public SocketRef? Attachment { get; set; }
    public Matrix4x4 LocalTransform { get; set; } = Matrix4x4.Identity;
    /// <summary>How this part is painted; null means auto-painted from the build's scheme.</summary>
    public Painting.NodePaint? Paint { get; set; }
}

/// <summary>
/// Which sockets a snapped node uses, and the turn around the joint. A loose joint (an estimated
/// socket on either side) only records where the part sits: its transform was seated by sliding,
/// not computed from the sockets, so it is never re-snapped from them.
/// </summary>
public sealed record SocketRef(SocketKind ParentKind, string? ParentLabel, SocketKind ChildKind, string? ChildLabel, float RollRadians, bool Loose = false);

/// <summary>An assembled miniature: a tree of parts. A preset is the default build of a model.</summary>
public sealed class Build
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    /// <summary>Library model id (relative path) the build was started from, if any.</summary>
    public string? ModelId { get; set; }
    public bool IsPreset { get; set; }
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public List<BuildNode> Nodes { get; init; } = new();
    /// <summary>Chapter scheme the build is painted with; null picks one from the model's chapter.</summary>
    public string? SchemeId { get; set; }

    [JsonIgnore]
    public BuildNode? Root => Nodes.FirstOrDefault(n => n.ParentId is null);

    public BuildNode? Find(Guid id) => Nodes.FirstOrDefault(n => n.Id == id);

    public IEnumerable<BuildNode> Children(BuildNode node) => Nodes.Where(n => n.ParentId == node.Id);

    /// <summary>Node file space → build space.</summary>
    public Matrix4x4 WorldTransform(BuildNode node)
    {
        var transform = node.LocalTransform;
        var guard = 0;
        for (var parent = node.ParentId is { } id ? Find(id) : null; parent is not null; parent = parent.ParentId is { } next ? Find(next) : null)
        {
            transform *= parent.LocalTransform;
            if (++guard > Nodes.Count)
            {
                throw new InvalidOperationException("build has a parent cycle");
            }
        }
        return transform;
    }

    public BuildNode Add(string partKey, string filePath, string name, BuildNode? parent = null, Matrix4x4? local = null)
    {
        var node = new BuildNode
        {
            PartKey = partKey,
            FilePath = filePath,
            Name = name,
            ParentId = parent?.Id,
            LocalTransform = local ?? Matrix4x4.Identity,
        };
        Nodes.Add(node);
        Touch();
        return node;
    }

    /// <summary>Snaps <paramref name="node"/> to <paramref name="parent"/> at the given sockets.</summary>
    public void Attach(BuildNode node, BuildNode parent, Socket parentSocket, Socket childSocket, float rollRadians = 0f)
    {
        if (node == parent || IsAncestor(node, parent))
        {
            throw new InvalidOperationException("a part can't be attached to itself or to a part attached to it");
        }
        node.ParentId = parent.Id;
        node.LocalTransform = Mating.ChildTransform(parentSocket, childSocket, rollRadians);
        node.Attachment = new SocketRef(parentSocket.Kind, parentSocket.Label, childSocket.Kind, childSocket.Label, rollRadians);
        Touch();
    }

    /// <summary>
    /// Hangs <paramref name="node"/> on <paramref name="parent"/> at the given build-space transform
    /// and records the sockets as a loose joint, so they count as taken.
    /// </summary>
    public void AttachLoose(BuildNode node, BuildNode parent, Socket parentSocket, Socket childSocket, Matrix4x4 world)
    {
        if (node == parent || IsAncestor(node, parent))
        {
            throw new InvalidOperationException("a part can't be attached to itself or to a part attached to it");
        }
        node.ParentId = parent.Id;
        node.LocalTransform = ToLocal(world, parent.Id);
        node.Attachment = new SocketRef(parentSocket.Kind, parentSocket.Label, childSocket.Kind, childSocket.Label, 0f, Loose: true);
        Touch();
    }

    /// <summary>Hangs a node on another part without a joint (a pauldron on its arm), leaving it where it is.</summary>
    public void MoveUnder(BuildNode node, BuildNode parent)
    {
        if (node == parent || IsAncestor(node, parent))
        {
            throw new InvalidOperationException("a part can't be attached to itself or to a part attached to it");
        }
        var world = WorldTransform(node);
        node.ParentId = parent.Id;
        node.Attachment = null;
        node.LocalTransform = ToLocal(world, parent.Id);
        Touch();
    }

    /// <summary>Unsnaps a node but leaves it where it is in the build.</summary>
    public void Detach(BuildNode node)
    {
        var world = WorldTransform(node);
        node.ParentId = Root is { } root && root != node ? root.Id : null;
        node.Attachment = null;
        node.LocalTransform = ToLocal(world, node.ParentId);
        Touch();
    }

    /// <summary>Sets a node's position in build space (gizmo moves), keeping its parent.</summary>
    public void SetWorldTransform(BuildNode node, Matrix4x4 world)
    {
        node.LocalTransform = ToLocal(world, node.ParentId);
        node.Attachment = null; // moved by hand: no longer exactly on the socket
        Touch();
    }

    /// <summary>
    /// Replaces the part of a node (e.g. another weapon arm). If the node was snapped, the new part
    /// snaps to the same parent socket with its own socket of the same kind; children keep their
    /// place in the build.
    /// </summary>
    public void Swap(BuildNode node, string partKey, string filePath, string name, Socket? parentSocket = null, Socket? newChildSocket = null, int? body = null)
    {
        var childWorld = Children(node).ToDictionary(c => c, WorldTransform);
        node.PartKey = partKey;
        node.FilePath = filePath;
        node.Name = name;
        node.Body = body;
        if (node.Attachment is { Loose: true })
        {
            node.Attachment = null; // a loose joint was seated for the old part, not the new one
        }
        else if (node.Attachment is { } attachment && parentSocket is not null && newChildSocket is not null && node.ParentId is not null)
        {
            node.LocalTransform = Mating.ChildTransform(parentSocket, newChildSocket, attachment.RollRadians);
            node.Attachment = attachment with { ChildKind = newChildSocket.Kind, ChildLabel = newChildSocket.Label };
        }
        foreach (var (child, world) in childWorld)
        {
            child.LocalTransform = ToLocal(world, child.ParentId);
            child.Attachment = null; // the old part's sockets are gone
        }
        Touch();
    }

    /// <summary>
    /// Replaces a whole-file node by one node per split part of its file (Body 0 .. count-1), in
    /// its place in the part list. The pieces keep the node's parent and its place in the build
    /// (a split part keeps the file's coordinates, so they stay exactly where they were in the
    /// file) but not its snap, which used the whole file's sockets. Its children hang from the
    /// first piece and stay where they are.
    /// </summary>
    /// <returns>The pieces in body order.</returns>
    public IReadOnlyList<BuildNode> Split(BuildNode node, int count)
    {
        if (node.Body is not null)
        {
            throw new InvalidOperationException("only a whole file can be split");
        }
        if (count < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "a split makes at least two pieces");
        }
        var index = Nodes.IndexOf(node);
        if (index < 0)
        {
            throw new InvalidOperationException("the node is not in this build");
        }
        var world = WorldTransform(node);
        var childWorld = Children(node).ToDictionary(c => c, WorldTransform);
        var pieces = Enumerable.Range(0, count).Select(body => new BuildNode
        {
            PartKey = PartIdentity.ForBody(node.PartKey, body),
            FilePath = node.FilePath,
            Body = body,
            Name = $"{node.Name} · {body + 1}",
            ParentId = node.ParentId,
            LocalTransform = node.LocalTransform,
        }).ToList();
        Nodes.RemoveAt(index);
        Nodes.InsertRange(index, pieces);
        if (node.ParentId is null)
        {
            // splitting the root: the first piece is the new root, the others hang from it
            foreach (var piece in pieces.Skip(1))
            {
                piece.ParentId = pieces[0].Id;
                piece.LocalTransform = ToLocal(world, pieces[0].Id);
            }
        }
        foreach (var (child, childAt) in childWorld)
        {
            child.ParentId = pieces[0].Id;
            child.Attachment = null; // the whole file's sockets are gone
            child.LocalTransform = ToLocal(childAt, child.ParentId);
        }
        Touch();
        return pieces;
    }

    /// <summary>Removes a node; its children move up to its parent and stay where they are.</summary>
    public void Remove(BuildNode node)
    {
        foreach (var child in Children(node).ToList())
        {
            var world = WorldTransform(child);
            child.ParentId = node.ParentId;
            child.Attachment = null;
            child.LocalTransform = ToLocal(world, child.ParentId);
        }
        if (node.ParentId is null)
        {
            // removing the root: the first child becomes the new root, the others hang from it
            var orphans = Nodes.Where(n => n.ParentId is null && n != node).ToList();
            if (orphans.Count > 0)
            {
                var newRoot = orphans[0];
                foreach (var other in orphans.Skip(1))
                {
                    var world = other.LocalTransform;
                    other.ParentId = newRoot.Id;
                    other.LocalTransform = ToLocal(world, newRoot.Id);
                }
            }
        }
        Nodes.Remove(node);
        Touch();
    }

    private bool IsAncestor(BuildNode candidate, BuildNode node)
    {
        for (var current = node.ParentId is { } id ? Find(id) : null; current is not null; current = current.ParentId is { } next ? Find(next) : null)
        {
            if (current == candidate)
            {
                return true;
            }
        }
        return false;
    }

    private Matrix4x4 ToLocal(Matrix4x4 world, Guid? parentId)
    {
        if (parentId is not { } id || Find(id) is not { } parent)
        {
            return world;
        }
        Matrix4x4.Invert(WorldTransform(parent), out var parentInverse);
        return world * parentInverse;
    }

    /// <summary>Marks the build changed (painting edits nodes directly).</summary>
    public void Touch() => ModifiedUtc = DateTime.UtcNow;
}
