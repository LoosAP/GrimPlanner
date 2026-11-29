using GrimPlanner.App.Painting;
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
    private readonly Dictionary<Guid, (ArrayMesh Mesh, ShaderMaterial Material)> _painted = new();
    private readonly Dictionary<Guid, bool> _highlighted = new();
    private bool _paintMode;
    private bool _hideHighlights;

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
            _painted.Remove(gone);
            _highlighted.Remove(gone);
        }
        foreach (var node in build.Nodes)
        {
            if (!_parts.TryGetValue(node.Id, out var instance))
            {
                instance = new MeshInstance3D { MaterialOverride = MaterialFor(node.Id) };
                AddChild(instance);
                _parts[node.Id] = instance;
            }
            instance.Transform = SpaceGodot.ToGodot(build.WorldTransform(node));
        }
        // start every load first, then wait for them: parts load in parallel
        var pending = build.Nodes
            .Where(n => !_warned.Contains(PartCache.PieceKey(n.FilePath, n.Body)))
            .Where(n => !(_assets.TryGetValue(n.Id, out var known) && string.Equals(known.Piece, PartCache.PieceKey(n.FilePath, n.Body), StringComparison.OrdinalIgnoreCase)))
            .Select(n => (Node: n, Load: cache.Get(n.FilePath, n.Body)))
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
                if (!_meshes.TryGetValue(assets.Piece, out var mesh))
                {
                    _meshes[assets.Piece] = mesh = assets.Display.ToArrayMesh();
                }
                if (_assets.TryGetValue(node.Id, out var old) && !string.Equals(old.Piece, assets.Piece, StringComparison.OrdinalIgnoreCase))
                {
                    _painted.Remove(node.Id); // a swapped part: its old paint doesn't fit the new mesh
                }
                _assets[node.Id] = assets;
                ShowMesh(node.Id, instance);
                PartLoaded?.Invoke(node.Id);
            }
            catch (Exception error)
            {
                if (_warned.Add(PartCache.PieceKey(node.FilePath, node.Body)))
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
            ShowMesh(partId, instance);
        }
        PlaceGizmo(build);
    }

    /// <summary>Raised when a part's mesh has loaded (painting colours it then).</summary>
    public event Action<Guid>? PartLoaded;

    /// <summary>The loaded meshes of a part, or null while it is still loading.</summary>
    public PartAssets? AssetsOf(Guid id) => _assets.TryGetValue(id, out var assets) ? assets : null;

    /// <summary>In paint mode parts show their paint instead of grey, and the gizmo is hidden.</summary>
    public bool PaintMode
    {
        get => _paintMode;
        set
        {
            _paintMode = value;
            foreach (var (id, instance) in _parts)
            {
                ShowMesh(id, instance);
            }
            if (value)
            {
                Gizmo.Visible = false;
            }
        }
    }

    /// <summary>Shows a part painted: one colour per display vertex (linear), metal in UV2.x.</summary>
    public void SetPaint(Guid id, Color[] colors, Vector2[] metal, IReadOnlyList<(GrimPlanner.Core.Painting.Decal Decal, Texture2D Image)> decals, bool highlight)
    {
        if (!_assets.TryGetValue(id, out var assets) || colors.Length != assets.Display.Vertices.Length)
        {
            return;
        }
        var material = _painted.TryGetValue(id, out var existing) ? existing.Material : PaintShader.Material();
        PaintShader.SetDecals(material, decals);
        _highlighted[id] = highlight;
        PaintShader.SetHighlight(material, highlight && !_hideHighlights);
        _painted[id] = (assets.Display.ToArrayMesh(colors, metal), material);
        if (_parts.TryGetValue(id, out var instance))
        {
            ShowMesh(id, instance);
        }
    }

    private void ShowMesh(Guid id, MeshInstance3D instance)
    {
        if (_paintMode && _painted.TryGetValue(id, out var painted))
        {
            instance.Mesh = painted.Mesh;
            instance.MaterialOverride = painted.Material;
            return;
        }
        if (_assets.TryGetValue(id, out var assets) && _meshes.TryGetValue(assets.Piece, out var mesh))
        {
            instance.Mesh = mesh;
        }
        instance.MaterialOverride = MaterialFor(id);
    }

    private Material MaterialFor(Guid id) => id == _selection && !_paintMode && !_hideHighlights ? _selected : _normal;

    /// <summary>Hides the selection tint and the region highlight (for a picture), or shows them again.</summary>
    public void HideHighlights(bool hide)
    {
        _hideHighlights = hide;
        foreach (var (id, painted) in _painted)
        {
            PaintShader.SetHighlight(painted.Material, !hide && _highlighted.GetValueOrDefault(id));
        }
        foreach (var (id, instance) in _parts)
        {
            ShowMesh(id, instance);
        }
    }

    public void PlaceGizmo(Build build)
    {
        if (_paintMode)
        {
            Gizmo.Visible = false;
            return;
        }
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
        _painted.Clear();
        _highlighted.Clear();
        _selection = null;
        ShowSockets(new Build(), null, Array.Empty<Socket>());
        Gizmo.Visible = false;
    }
}
