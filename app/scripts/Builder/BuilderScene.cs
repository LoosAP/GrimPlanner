using GrimPlanner.App.Services;
using GrimPlanner.App.Viewer;
using GrimPlanner.Core.Kitbash;
using GrimPlanner.Core.Mesh;
using Godot;

namespace GrimPlanner.App.Builder;

/// <summary>
/// The 3D view of a build: one mesh per part at its build transform, the selected part tinted,
/// and the sockets of the selected part shown as discs. Lights and the orbit camera come from
/// <see cref="StudioScene"/>.
/// </summary>
public partial class BuilderScene : StudioScene
{
    private readonly Dictionary<Guid, MeshInstance3D> _parts = new();
    private readonly Dictionary<Guid, PartAssets> _assets = new();
    private readonly List<Node3D> _markers = new();
    private readonly Dictionary<string, ArrayMesh> _meshes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);
    private int _generation;
    private StandardMaterial3D _normal = null!;
    private StandardMaterial3D _selected = null!;
    private Guid? _selection;

    public TransformGizmo Gizmo { get; private set; } = null!;

    public override void _Ready()
    {
        base._Ready();
        _normal = PartMaterial();
        _selected = PartMaterial(new Color(0.80f, 0.70f, 0.42f));
        Gizmo = new TransformGizmo { Visible = false };
        AddChild(Gizmo);
    }

    /// <summary>Makes the scene match the build: adds, removes and moves part meshes.</summary>
    public async void Sync(Build build, PartCache cache, bool frame)
    {
        var generation = _generation;
        foreach (var gone in _parts.Keys.Where(id => build.Find(id) is null).ToList())
        {
            _parts[gone].QueueFree();
            _parts.Remove(gone);
            _assets.Remove(gone);
        }
        foreach (var node in build.Nodes)
        {
            if (!_parts.TryGetValue(node.Id, out var instance))
            {
                instance = new MeshInstance3D { MaterialOverride = node.Id == _selection ? _selected : _normal };
                AddChild(instance);
                _parts[node.Id] = instance;
            }
            instance.Transform = SpaceGodot.ToGodot(build.WorldTransform(node));
        }
        // start every load first, then wait for them: parts load in parallel
        var pending = build.Nodes
            .Where(n => !_warned.Contains(n.FilePath))
            .Where(n => !(_assets.TryGetValue(n.Id, out var known) && string.Equals(known.Path, n.FilePath, StringComparison.OrdinalIgnoreCase)))
            .Select(n => (Node: n, Load: cache.Get(n.FilePath)))
            .ToList();
        foreach (var (node, load) in pending)
        {
            try
            {
                var assets = await load;
                if (generation != _generation || !IsInstanceValid(this))
                {
                    return; // another build was opened meanwhile
                }
                if (!_parts.TryGetValue(node.Id, out var instance) || !IsInstanceValid(instance))
                {
                    continue;
                }
                if (!_meshes.TryGetValue(assets.Path, out var mesh))
                {
                    _meshes[assets.Path] = mesh = assets.Display.ToArrayMesh();
                }
                instance.Mesh = mesh;
                _assets[node.Id] = assets;
            }
            catch (Exception error)
            {
                if (_warned.Add(node.FilePath))
                {
                    GD.PushWarning($"Part failed to load: {node.FilePath}: {error.Message}");
                }
            }
        }
        if (generation != _generation || !IsInstanceValid(this))
        {
            return;
        }
        if (frame)
        {
            FrameAll(build);
        }
        PlaceGizmo(build);
    }

    public void FrameAll(Build build)
    {
        Aabb? box = null;
        foreach (var (id, assets) in _assets)
        {
            if (build.Find(id) is not { } node)
            {
                continue;
            }
            var transform = SpaceGodot.ToGodot(build.WorldTransform(node));
            var local = assets.Display.Bounds;
            var placed = transform * local;
            box = box is { } b ? b.Merge(placed) : placed;
        }
        if (box is { } bounds)
        {
            FrameBounds(bounds);
        }
    }

    public void Select(Build build, Guid? id)
    {
        _selection = id;
        foreach (var (partId, instance) in _parts)
        {
            instance.MaterialOverride = partId == id ? _selected : _normal;
        }
        PlaceGizmo(build);
    }

    public void PlaceGizmo(Build build)
    {
        if (_selection is { } id && build.Find(id) is { } node)
        {
            // on the middle of the part, not its file origin (often far below or beside it)
            var transform = SpaceGodot.ToGodot(build.WorldTransform(node));
            Gizmo.Visible = true;
            Gizmo.GlobalPosition = _assets.TryGetValue(id, out var assets)
                ? transform * assets.Display.Bounds.GetCenter()
                : transform.Origin;
        }
        else
        {
            Gizmo.Visible = false;
        }
    }

    /// <summary>The part under the mouse, and where on it (file space of that part).</summary>
    public (Guid Node, MeshHit Hit)? Pick(Build build, Vector2 screen)
    {
        var origin = Camera.ProjectRayOrigin(screen);
        var direction = Camera.ProjectRayNormal(screen);
        (Guid, MeshHit)? best = null;
        var bestDistance = float.MaxValue;
        foreach (var (id, assets) in _assets)
        {
            if (build.Find(id) is not { } node)
            {
                continue;
            }
            var inverse = SpaceGodot.ToGodot(build.WorldTransform(node)).AffineInverse();
            var localOrigin = SpaceGodot.ToFileSpace(inverse * origin);
            var localDirection = SpaceGodot.ToFileSpace(inverse.Basis * direction);
            if (MeshPicking.Raycast(assets.Working, localOrigin, localDirection) is { } hit)
            {
                var world = SpaceGodot.ToGodot(build.WorldTransform(node)) * SpaceGodot.ToGodot(hit.Point);
                var distance = world.DistanceTo(origin);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = (id, hit);
                }
            }
        }
        return best;
    }

    /// <summary>Shows sockets of one part as discs facing out of the cut, with their names.</summary>
    public void ShowSockets(Build build, BuildNode? node, IReadOnlyList<Socket> sockets, int highlighted = -1)
    {
        foreach (var marker in _markers)
        {
            marker.QueueFree();
        }
        _markers.Clear();
        if (node is null)
        {
            return;
        }
        var world = SpaceGodot.ToGodot(build.WorldTransform(node));
        for (var i = 0; i < sockets.Count; i++)
        {
            var socket = sockets[i];
            var position = world * SpaceGodot.ToGodot(socket.Position);
            var normal = (world.Basis * SpaceGodot.ToGodot(socket.Normal)).Normalized();
            var colour = i == highlighted ? AppTheme.Accent : new Color(0.35f, 0.75f, 0.95f);
            var disc = new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 1.6f, BottomRadius = 1.6f, Height = 0.25f, RadialSegments = 24 },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = colour, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true },
            };
            AddChild(disc);
            // the cylinder's axis is +Y; turn it onto the socket normal
            var axis = Vector3.Up.Cross(normal);
            var basis = axis.LengthSquared() < 1e-6f
                ? (normal.Y < 0 ? new Basis(Vector3.Right, Mathf.Pi) : Basis.Identity)
                : new Basis(axis.Normalized(), Vector3.Up.AngleTo(normal));
            disc.GlobalTransform = new Transform3D(basis, position + normal * 0.15f);
            var label = new Label3D
            {
                Text = Localization.T("socket." + socket.Kind),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                FontSize = 28,
                PixelSize = 0.02f,
                Modulate = colour,
            };
            AddChild(label);
            label.GlobalPosition = position + normal * 2.5f;
            _markers.Add(disc);
            _markers.Add(label);
        }
    }

    /// <summary>A part that failed before but has just loaded on request is shown again.</summary>
    public void Retry(string path) => _warned.Remove(path);

    public void Clear()
    {
        _generation++;
        _meshes.Clear();
        _warned.Clear();
        foreach (var instance in _parts.Values)
        {
            instance.QueueFree();
        }
        _parts.Clear();
        _assets.Clear();
        _selection = null;
        ShowSockets(new Build(), null, Array.Empty<Socket>());
        Gizmo.Visible = false;
    }
}
