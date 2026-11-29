using Godot;

namespace GrimPlanner.App.Builder;

/// <summary>
/// Move arrows and rotate rings for the selected part (Godot only ships gizmos in its editor).
/// World-aligned, drawn on top, and scaled with the camera distance so it keeps its screen size.
/// Hold Ctrl to snap: 1 mm steps when moving, 15° when rotating.
/// </summary>
public partial class TransformGizmo : Node3D
{
    private enum Mode { None, Move, Rotate }

    private static readonly Vector3[] Axes = { Vector3.Right, Vector3.Up, Vector3.Back };
    private static readonly Color[] Colours = { new(0.90f, 0.33f, 0.30f), new(0.45f, 0.80f, 0.35f), new(0.35f, 0.55f, 0.95f) };

    private const float ArrowLength = 1.0f;
    private const float RingRadius = 0.75f;
    private const float PickTolerance = 0.09f;

    private Mode _mode;
    private int _axis;
    private Vector3 _startPoint;
    private float _startAngle;
    private Vector3 _centre;

    public bool Dragging => _mode != Mode.None;

    public override void _Ready()
    {
        for (var i = 0; i < 3; i++)
        {
            var material = new StandardMaterial3D
            {
                AlbedoColor = Colours[i],
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                NoDepthTest = true,
                RenderPriority = 10,
            };
            var basis = AxisBasis(Axes[i]);
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = ArrowLength * 0.82f, RadialSegments = 8 },
                MaterialOverride = material,
                Transform = new Transform3D(basis, Axes[i] * ArrowLength * 0.41f),
            });
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.06f, Height = ArrowLength * 0.18f, RadialSegments = 12 },
                MaterialOverride = material,
                Transform = new Transform3D(basis, Axes[i] * ArrowLength * 0.91f),
            });
            AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = RingRadius - 0.012f, OuterRadius = RingRadius + 0.012f, Rings = 48, RingSegments = 6 },
                MaterialOverride = material,
                Transform = new Transform3D(basis, Vector3.Zero),
            });
        }
    }

    public override void _Process(double delta)
    {
        if (GetViewport().GetCamera3D() is { } camera && Visible)
        {
            var size = camera.GlobalPosition.DistanceTo(GlobalPosition) * 0.16f;
            Scale = new Vector3(size, size, size);
        }
    }

    /// <summary>Starts a drag if the mouse is on a handle; returns false otherwise.</summary>
    public bool TryBegin(Camera3D camera, Vector2 screen)
    {
        if (!Visible)
        {
            return false;
        }
        var origin = camera.ProjectRayOrigin(screen);
        var direction = camera.ProjectRayNormal(screen);
        _centre = GlobalPosition;
        var scale = Scale.X;
        var bestDistance = PickTolerance * scale;
        _mode = Mode.None;
        for (var i = 0; i < 3; i++)
        {
            var distance = RayToSegment(origin, direction, _centre, _centre + Axes[i] * ArrowLength * scale);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                _mode = Mode.Move;
                _axis = i;
            }
        }
        for (var i = 0; i < 3 && _mode == Mode.None; i++)
        {
            if (new Plane(Axes[i], _centre).IntersectsRay(origin, direction) is { } hit
                && Mathf.Abs(hit.DistanceTo(_centre) - RingRadius * scale) < PickTolerance * scale)
            {
                _mode = Mode.Rotate;
                _axis = i;
            }
        }
        if (_mode == Mode.Move)
        {
            _startPoint = ClosestOnAxis(origin, direction);
        }
        else if (_mode == Mode.Rotate)
        {
            _startAngle = AngleOnRing(origin, direction) ?? 0f;
        }
        return _mode != Mode.None;
    }

    /// <summary>The motion since the drag started, as a world transform to apply to the part.</summary>
    public Transform3D? Drag(Camera3D camera, Vector2 screen, bool snap)
    {
        var origin = camera.ProjectRayOrigin(screen);
        var direction = camera.ProjectRayNormal(screen);
        switch (_mode)
        {
            case Mode.Move:
                var along = (ClosestOnAxis(origin, direction) - _startPoint).Dot(Axes[_axis]);
                if (snap)
                {
                    along = Mathf.Round(along);
                }
                return new Transform3D(Basis.Identity, Axes[_axis] * along);
            case Mode.Rotate:
                if (AngleOnRing(origin, direction) is not { } angle)
                {
                    return null;
                }
                var turn = angle - _startAngle;
                if (snap)
                {
                    var step = Mathf.DegToRad(15f);
                    turn = Mathf.Round(turn / step) * step;
                }
                // rotate about the gizmo centre
                var rotation = new Basis(Axes[_axis], turn);
                return new Transform3D(Basis.Identity, _centre) * new Transform3D(rotation, Vector3.Zero) * new Transform3D(Basis.Identity, -_centre);
            default:
                return null;
        }
    }

    public void End() => _mode = Mode.None;

    private Vector3 ClosestOnAxis(Vector3 origin, Vector3 direction)
    {
        // closest point on the axis line to the mouse ray
        var axis = Axes[_axis];
        var w = _centre - origin;
        var a = axis.Dot(axis);
        var b = axis.Dot(direction);
        var c = direction.Dot(direction);
        var d = axis.Dot(w);
        var e = direction.Dot(w);
        var denominator = a * c - b * b;
        var s = Mathf.Abs(denominator) < 1e-6f ? 0f : (b * e - c * d) / denominator;
        return _centre + axis * s;
    }

    private float? AngleOnRing(Vector3 origin, Vector3 direction)
    {
        var axis = Axes[_axis];
        if (new Plane(axis, _centre).IntersectsRay(origin, direction) is not { } hit)
        {
            return null;
        }
        var reference = AxisBasis(axis).Column0; // a fixed direction in the ring's plane
        var other = axis.Cross(reference);
        var v = hit - _centre;
        return Mathf.Atan2(v.Dot(other), v.Dot(reference));
    }

    /// <summary>A basis whose Y axis is <paramref name="axis"/> (cylinders and tori are built along Y).</summary>
    private static Basis AxisBasis(Vector3 axis)
    {
        if (axis.IsEqualApprox(Vector3.Up))
        {
            return Basis.Identity;
        }
        var turnAxis = Vector3.Up.Cross(axis).Normalized();
        return new Basis(turnAxis, Vector3.Up.AngleTo(axis));
    }

    private static float RayToSegment(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b)
    {
        var best = float.MaxValue;
        const int samples = 24;
        for (var i = 0; i <= samples; i++)
        {
            var point = a.Lerp(b, i / (float)samples);
            var t = Mathf.Max(0f, (point - origin).Dot(direction));
            best = Mathf.Min(best, (origin + direction * t).DistanceTo(point));
        }
        return best;
    }
}
