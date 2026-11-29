using Godot;

namespace GrimPlanner.App.Viewer;

/// <summary>
/// Camera controls shared by the 3D preview and the builder: left drag orbits, right or middle
/// drag pans, the wheel zooms, a double click frames again. Returns true when it used the event.
/// </summary>
public static class OrbitInput
{
    public static bool Handle(StudioScene scene, InputEvent @event, bool orbitWithLeft = true)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true }:
                scene.Zoom(0.9f);
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true }:
                scene.Zoom(1.1f);
                return true;
            case InputEventMouseMotion motion when orbitWithLeft && (motion.ButtonMask & MouseButtonMask.Left) != 0:
                scene.Orbit(-motion.Relative.X * 0.01f, -motion.Relative.Y * 0.01f);
                return true;
            case InputEventMouseMotion motion when (motion.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0:
                scene.Pan(motion.Relative);
                return true;
            default:
                return false;
        }
    }
}
