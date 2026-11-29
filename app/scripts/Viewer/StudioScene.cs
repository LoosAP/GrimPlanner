using Godot;

namespace GrimPlanner.App.Viewer;

/// <summary>
/// The 3D set shared by the interactive viewer and the thumbnail renderer: lights, a neutral
/// environment, one mesh, and a camera that frames whatever mesh is shown.
/// </summary>
public partial class StudioScene : Node3D
{
    private MeshInstance3D _mesh = null!;
    private Camera3D _camera = null!;
    private Aabb _bounds;

    public float Yaw { get; set; } = Mathf.DegToRad(-35f);
    public float Pitch { get; set; } = Mathf.DegToRad(-18f);
    public float Distance { get; private set; } = 100f;
    public Godot.Vector3 Target { get; set; }
    public bool HasMesh => _mesh.Mesh is not null;

    public override void _Ready()
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.10f, 0.105f, 0.115f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.55f, 0.56f, 0.6f),
            AmbientLightEnergy = 0.45f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = environment });

        AddChild(Light(new Godot.Vector3(-50, -35, 0), 1.25f, new Color(1f, 0.97f, 0.92f)));
        AddChild(Light(new Godot.Vector3(-20, 140, 0), 0.55f, new Color(0.8f, 0.86f, 1f)));
        AddChild(Light(new Godot.Vector3(30, -170, 0), 0.35f, Colors.White));

        _mesh = new MeshInstance3D { MaterialOverride = PartMaterial() };
        AddChild(_mesh);

        _camera = new Camera3D { Fov = 35f, Current = true };
        AddChild(_camera);
        UpdateCamera();
    }

    /// <summary>The unpainted grey used for every part.</summary>
    public static StandardMaterial3D PartMaterial(Color? tint = null) => new()
    {
        AlbedoColor = tint ?? new Color(0.62f, 0.63f, 0.66f),
        Roughness = 0.55f,
        Metallic = 0.05f,
    };

    public Camera3D Camera => _camera;

    /// <summary>Frames an arbitrary box (several parts at once) instead of the single mesh.</summary>
    public void FrameBounds(Aabb bounds)
    {
        _bounds = bounds;
        Frame();
    }

    private static DirectionalLight3D Light(Godot.Vector3 rotationDegrees, float energy, Color color) => new()
    {
        RotationDegrees = rotationDegrees,
        LightEnergy = energy,
        LightColor = color,
        ShadowEnabled = false,
    };

    public void Show(PreparedMesh? prepared)
    {
        _mesh.Mesh = prepared?.ToArrayMesh();
        _bounds = prepared?.Bounds ?? new Aabb();
        Frame();
    }

    /// <summary>Points the camera at the whole mesh from the current angle.</summary>
    public void Frame()
    {
        Target = _bounds.GetCenter();
        var radius = Mathf.Max(_bounds.Size.Length() * 0.5f, 1f);
        Distance = radius / Mathf.Sin(Mathf.DegToRad(_camera.Fov * 0.5f)) * 1.05f;
        UpdateCamera();
    }

    public void Orbit(float deltaYaw, float deltaPitch)
    {
        Yaw += deltaYaw;
        Pitch = Mathf.Clamp(Pitch + deltaPitch, Mathf.DegToRad(-89f), Mathf.DegToRad(89f));
        UpdateCamera();
    }

    public void Zoom(float factor)
    {
        var radius = Mathf.Max(_bounds.Size.Length() * 0.5f, 1f);
        Distance = Mathf.Clamp(Distance * factor, radius * 0.2f, radius * 20f);
        UpdateCamera();
    }

    public void Pan(Vector2 screenDelta)
    {
        var basis = _camera.GlobalTransform.Basis;
        var scale = Distance * 0.0015f;
        Target += (-basis.X * screenDelta.X + basis.Y * screenDelta.Y) * scale;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        if (_camera is null)
        {
            return;
        }
        var offset = new Godot.Vector3(0, 0, Distance)
            .Rotated(Godot.Vector3.Right, Pitch)
            .Rotated(Godot.Vector3.Up, Yaw);
        _camera.Position = Target + offset;
        _camera.LookAt(Target, Godot.Vector3.Up);
        _camera.Near = Mathf.Max(Distance * 0.01f, 0.01f);
        _camera.Far = Distance * 50f + 10f;
    }
}
