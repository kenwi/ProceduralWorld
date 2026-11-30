using System.Numerics;
using Raylib_cs;

namespace ProceduralWorld.Features.Camera;

/// <summary>
/// Vertical slice owning 3D Orbit and smoothed 6DOF Fly cameras.
/// </summary>
public sealed class CameraFeature
{
    const float SurfaceDropAltitudeKm = 0.5f; // 500 m above surface

    readonly record struct SavedCameraSnapshot(
        CameraMode Mode,
        OrbitCameraState OrbitState,
        CameraPose FlyPose);

    readonly OrbitCamera _orbit = new();
    readonly FlyCamera _fly = new();
    SavedCameraSnapshot? _savedBeforeSurfaceDrop;

    public CameraMode Mode { get; private set; } = CameraMode.Orbit;
    public bool IsFlyMode => Mode == CameraMode.Fly;
    public bool LockedToPlanet { get; private set; }
    public bool HasSavedSurfaceReturn => _savedBeforeSurfaceDrop.HasValue;

    public void SetLockedToPlanet(bool locked) => LockedToPlanet = locked;

    public void SetFov(float fovDegrees)
    {
        float clamped = Math.Clamp(fovDegrees, CameraPose.MinFov, CameraPose.MaxFov);
        _orbit.SetFov(clamped);
        _fly.SetFov(clamped);
    }

    public void CycleTelephotoZoom()
    {
        float cur = ActivePose.FovDegrees;
        float next = cur > 20f ? 12f
            : cur > 6f ? 4f
            : cur > 2.5f ? 2f
            : 42f;
        SetFov(next);
    }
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
            _orbit.SetState(_fly.ToOrbitState());
        }

        Mode = mode;
        _orbit.CancelPointerInteraction();
        _orbit.StopMotion();
        _fly.CancelPointerInteraction();
        _fly.StopMotion();
    }

    public void ToggleSurfaceDrop(
        Func<Vector3, float> surfaceAltitudeEstimator,
        Func<Vector3, float> distanceEstimator)
    {
        if (_savedBeforeSurfaceDrop is { } saved)
        {
            _orbit.SetState(saved.OrbitState);
            _fly.SetPose(saved.FlyPose);
            Mode = saved.Mode;
            _savedBeforeSurfaceDrop = null;

            _orbit.CancelPointerInteraction();
            _fly.CancelPointerInteraction();
            _fly.StopMotion();
            Touch();
            return;
        }

        // Cache current camera mode and pose so pressing Enter again returns here.
        _savedBeforeSurfaceDrop = new SavedCameraSnapshot(Mode, _orbit.State, _fly.Pose);

        CameraPose current = ActivePose;
        current.GetBasis(out Vector3 pos, out Vector3 currentForward, out _, out Vector3 currentUp);

        float len = pos.Length();
        Vector3 localUp = len > 1e-4f ? pos / len : Vector3.UnitY;

        // Place camera 500 m (0.5 km) above the terrain/ocean surface directly underneath.
        float agl = surfaceAltitudeEstimator(pos);
        float surfaceRadius = MathF.Max(1.0f, len - agl);
        Vector3 targetPos = localUp * (surfaceRadius + SurfaceDropAltitudeKm);

        // Align forward tangent to the horizon so camera down (-localUp) points at planet center.
        Vector3 tangentForward = currentForward - localUp * Vector3.Dot(currentForward, localUp);
        if (tangentForward.LengthSquared() < 1e-4f)
            tangentForward = currentUp - localUp * Vector3.Dot(currentUp, localUp);
        if (tangentForward.LengthSquared() < 1e-4f)
        {
            Vector3 fallback = MathF.Abs(localUp.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            tangentForward = fallback - localUp * Vector3.Dot(fallback, localUp);
        }
        tangentForward = Vector3.Normalize(tangentForward);
        Vector3 right = Vector3.Normalize(Vector3.Cross(tangentForward, localUp));

        CameraPose surfacePose = new(
            targetPos,
            CameraPose.CreateOrientationFromBasis(right, localUp, tangentForward),
            current.FovDegrees);

        Mode = CameraMode.Fly;
        _fly.SetPose(surfacePose);
        _fly.ComputeEffectiveSpeed(distanceEstimator);
        _orbit.CancelPointerInteraction();
        _fly.CancelPointerInteraction();
        Touch();
    }

    public void ApplyPlanetRotation(float deltaAngleRad)
    {
        if (!LockedToPlanet || MathF.Abs(deltaAngleRad) <= 1e-7f)
            return;

        if (IsFlyMode)
            _fly.RotateWithPlanet(deltaAngleRad);
        else
            _orbit.RotateWithPlanet(deltaAngleRad);

        if (_savedBeforeSurfaceDrop is { } saved)
        {
            Quaternion qRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, deltaAngleRad);
            OrbitCameraState rotOrbit = saved.OrbitState with
            {
                Target = Vector3.Zero,
                Yaw = saved.OrbitState.Yaw + deltaAngleRad,
            };
            CameraPose rotFly = saved.FlyPose with
            {
                Position = Vector3.Transform(saved.FlyPose.Position, qRot),
                Orientation = Quaternion.Normalize(qRot * saved.FlyPose.Orientation),
            };
            _savedBeforeSurfaceDrop = saved with { OrbitState = rotOrbit, FlyPose = rotFly };
        }
    }

    public void Touch()
    {
        if (IsFlyMode) _fly.Touch();
        else _orbit.Touch();
    }

    public bool Update(
        float dt,
        int canvasWidth,
        int canvasHeight,
        Func<Vector3, float> distanceEstimator,
        Func<Vector3, float> surfaceAltitudeEstimator,
        bool blockPointer = false)
    {
        bool changed = false;

        if (Raylib.IsKeyPressed(KeyboardKey.V))
        {
            LockedToPlanet = !LockedToPlanet;
            return true;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.Z))
        {
            CycleTelephotoZoom();
            return true;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.KpEnter))
        {
            ToggleSurfaceDrop(surfaceAltitudeEstimator, distanceEstimator);
            return true;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.Tab))
        {
            SetMode(IsFlyMode ? CameraMode.Orbit : CameraMode.Fly, distanceEstimator);
            return true;
        }

        if (blockPointer)
        {
            _orbit.CancelPointerInteraction();
            _fly.CancelPointerInteraction();
        }
        else
        {
            changed |= IsFlyMode
                ? _fly.HandlePointer(canvasWidth, canvasHeight)
                : _orbit.HandlePointer(canvasWidth, canvasHeight, dt);
        }

        changed |= IsFlyMode
            ? _fly.HandleKeys(dt, distanceEstimator)
            : _orbit.HandleKeys(dt);

        return changed;
    }
}
