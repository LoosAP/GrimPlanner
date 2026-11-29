using GrimPlanner.App.Services;
using Godot;

namespace GrimPlanner.App.Viewer;

/// <summary>
/// Interactive 3D preview: left drag orbits, right/middle drag pans, wheel zooms, double click
/// frames the model again. Only the newest load request is shown.
/// </summary>
public partial class ModelViewer : SubViewportContainer
{
    private SubViewport _viewport = null!;
    private StudioScene _scene = null!;
    private Label _status = null!;
    private CancellationTokenSource? _loading;
    private int _request;
    private string? _pending;

    public Func<int?> TriangleLimit { get; set; } = () => null;

    public override void _Ready()
    {
        Stretch = true;
        CustomMinimumSize = new Vector2(240, 240);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Stop;

        _viewport = new SubViewport
        {
            OwnWorld3D = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        AddChild(_viewport);
        _scene = new StudioScene();
        _viewport.AddChild(_scene);

        _status = new Label
        {
            Position = new Vector2(10, 8),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _status.AddThemeColorOverride("font_color", AppTheme.Muted);
        AddChild(_status);

        if (_pending is not null)
        {
            CallDeferred(MethodName.ShowFile, _pending);
            _pending = null;
        }
    }

    public async void ShowFile(string? path)
    {
        if (!IsNodeReady())
        {
            // a sibling panel may ask before this node is ready; show it once we are
            _pending = path;
            return;
        }
        _loading?.Cancel();
        var request = ++_request;
        if (path is null)
        {
            _scene.Show(null);
            _status.Text = string.Empty;
            return;
        }
        if (!MeshLoader.CanPreview(path))
        {
            _scene.Show(null);
            _status.Text = Localization.T("viewer.unsupported");
            return;
        }

        _loading = new CancellationTokenSource();
        _status.Text = Localization.T("viewer.loading");
        try
        {
            var prepared = await MeshLoader.LoadAsync(path, TriangleLimit(), _loading.Token);
            if (request != _request || !IsInstanceValid(this))
            {
                return;
            }
            _scene.Show(prepared);
            _status.Text = prepared.Triangles < prepared.SourceTriangles
                ? Localization.T("viewer.reduced", prepared.Triangles.ToString("N0"), prepared.SourceTriangles.ToString("N0"))
                : Localization.T("viewer.full", prepared.Triangles.ToString("N0"));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (request == _request && IsInstanceValid(this))
        {
            _scene.Show(null);
            _status.Text = Localization.T("viewer.failed", error.Message);
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                _scene.Zoom(0.9f);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                _scene.Zoom(1.1f);
                AcceptEvent();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true }:
                _scene.Frame();
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Left) != 0:
                _scene.Orbit(-motion.Relative.X * 0.01f, -motion.Relative.Y * 0.01f);
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0:
                _scene.Pan(motion.Relative);
                AcceptEvent();
                break;
        }
    }
}
