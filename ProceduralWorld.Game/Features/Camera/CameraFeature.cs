using System.Numerics;
using Raylib_cs;

namespace ProceduralWorld.Features.Camera;

/// <summary>
/// Vertical slice owning 3D Orbit and smoothed 6DOF Fly cameras.
/// </summary>
public sealed class CameraFeature
{
    readonly OrbitCamera _orbit = new();
    readonly FlyCamera _fly = new();

    public CameraMode Mode { get; private set; } = CameraMode.Orbit;
    public bool IsFlyMode => Mode == CameraMode.Fly;
    public OrbitCameraState OrbitState => _orbit.State;
    public CameraPose FlyPose => _fly.Pose;
    public CameraPose ActivePose => IsFlyMode ? _fly.Pose : _orbit.State.ToPose();
    public bool IsInteracting => IsFlyMode ? _fly.IsInteracting : _orbit.IsInteracting;
    public float FlySpeed => _fly.Speed;

    public void SetMode(CameraMode mode, Func<Vector3, float> distanceEstimator)
    {
        if (Mode == mode) return;

        if (mode == CameraMode.Fly)
        {
            _fly.SetPose(_orbit.State.ToPose());
            _fly.ComputeEffectiveSpeed(distanceEstimator);
        }
        else
        {
            _orbit.SetState(_fly.ToOrbitState(distanceEstimator));
        }

        Mode = mode;
        _orbit.CancelPointerInteraction();
        _fly.CancelPointerInteraction();
        _fly.StopMotion();
    }

    public void Touch()
    {
        if (IsFlyMode) _fly.Touch();
        else _orbit.Touch();
    }

    public bool Update(float dt, int canvasWidth, int canvasHeight, Func<Vector3, float> distanceEstimator)
    {
        bool changed = false;

        if (Raylib.IsKeyPressed(KeyboardKey.Tab))
        {
            SetMode(IsFlyMode ? CameraMode.Orbit : CameraMode.Fly, distanceEstimator);
            return true;
        }

        changed |= IsFlyMode
            ? _fly.HandlePointer(canvasWidth, canvasHeight)
            : _orbit.HandlePointer(canvasWidth, canvasHeight);

        changed |= IsFlyMode
            ? _fly.HandleKeys(dt, distanceEstimator)
            : _orbit.HandleKeys(dt);

        return changed;
    }
}
