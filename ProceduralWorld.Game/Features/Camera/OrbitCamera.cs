using System.Numerics;
using Raylib_cs;

namespace ProceduralWorld.Features.Camera;

public readonly record struct OrbitCameraState(
    Vector3 Target,
    float Yaw,
    float Pitch,
    float Distance,
    float FovDegrees)
{
    public const float MinDistance = 5.0f;
    public const float MaxDistance = 80000.0f;
    public const float MaxPitch = 1.52f;

    public static OrbitCameraState Default => new(
        Target: Vector3.Zero,
        Yaw: 0.65f,
        Pitch: 0.30f,
        Distance: 20000.0f,
        FovDegrees: 42.0f);

    public void GetBasis(out Vector3 position, out Vector3 forward, out Vector3 right, out Vector3 up)
    {
        float cosP = MathF.Cos(Pitch);
        float sinP = MathF.Sin(Pitch);
        float cosY = MathF.Cos(Yaw);
        float sinY = MathF.Sin(Yaw);

        var offset = new Vector3(cosP * sinY, sinP, cosP * cosY);
        position = Target + offset * Distance;
        forward = Vector3.Normalize(Target - position);
        right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        up = Vector3.Cross(right, forward);
    }

    public CameraPose ToPose()
    {
        GetBasis(out Vector3 pos, out Vector3 forward, out Vector3 right, out Vector3 up);
        return new CameraPose(pos, CameraPose.CreateOrientationFromBasis(right, up, forward), FovDegrees);
    }
}

/// <summary>
/// Interactive 3D orbit/pan/dolly camera with interaction grace tracking so the
/// raymarcher renders quickly while dragging and snaps to full detail when idle.
/// </summary>
public sealed class OrbitCamera
{
    const double InteractionGraceSeconds = 0.22;
    const double DoubleClickWindowSeconds = 0.35;
    const float DoubleClickDistance = 8f;

    bool _orbiting;
    bool _panning;
    Vector2 _lastMouse;
    double _lastClickTime = -10;
    Vector2 _lastClickPos;
    double _lastInteractTime = -10;

    public OrbitCameraState State { get; private set; } = OrbitCameraState.Default;

    public bool IsInteracting =>
        _orbiting
        || _panning
        || Raylib.GetTime() - _lastInteractTime < InteractionGraceSeconds;

    public void Touch() => _lastInteractTime = Raylib.GetTime();

    public void Reset()
    {
        State = OrbitCameraState.Default;
        CancelPointerInteraction();
        Touch();
    }

    public void SetState(OrbitCameraState state)
    {
        State = state with
        {
            Pitch = Math.Clamp(state.Pitch, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch),
            Distance = Math.Clamp(state.Distance, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance),
            FovDegrees = Math.Clamp(state.FovDegrees, 20f, 80f),
        };
    }

    public void CancelPointerInteraction()
    {
        _orbiting = false;
        _panning = false;
    }

    public bool HandlePointer(int canvasWidth, int canvasHeight)
    {
        Vector2 mouse = Raylib.GetMousePosition();
        bool onCanvas = mouse.X >= 0 && mouse.X < canvasWidth && mouse.Y >= 0 && mouse.Y < canvasHeight;
        bool shift = Raylib.IsKeyDown(KeyboardKey.LeftShift) || Raylib.IsKeyDown(KeyboardKey.RightShift);
        bool changed = false;

        if (onCanvas && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            double now = Raylib.GetTime();
            if (!shift && now - _lastClickTime <= DoubleClickWindowSeconds && Vector2.Distance(mouse, _lastClickPos) <= DoubleClickDistance)
            {
                State = State with { Distance = Math.Clamp(State.Distance * 0.65f, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance) };
                _lastClickTime = -10;
                _orbiting = false;
                _panning = false;
                Touch();
                return true;
            }

            _lastClickTime = now;
            _lastClickPos = mouse;
            _lastMouse = mouse;
            if (shift)
                _panning = true;
            else
                _orbiting = true;
        }

        if (onCanvas && (Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsMouseButtonPressed(MouseButton.Middle)))
        {
            _panning = true;
            _lastMouse = mouse;
        }

        if (Raylib.IsMouseButtonReleased(MouseButton.Left))
        {
            _orbiting = false;
            if (shift) _panning = false;
        }

        if (Raylib.IsMouseButtonReleased(MouseButton.Right) || Raylib.IsMouseButtonReleased(MouseButton.Middle))
            _panning = false;

        if (_orbiting && Raylib.IsMouseButtonDown(MouseButton.Left))
        {
            Vector2 delta = mouse - _lastMouse;
            if (delta.LengthSquared() > 0f)
            {
                float sens = 0.0055f;
                float nextYaw = State.Yaw - delta.X * sens;
                float nextPitch = Math.Clamp(State.Pitch + delta.Y * sens, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch);
                State = State with { Yaw = nextYaw, Pitch = nextPitch };
                _lastMouse = mouse;
                Touch();
                changed = true;
            }
        }
        else if (_panning && (Raylib.IsMouseButtonDown(MouseButton.Right) || Raylib.IsMouseButtonDown(MouseButton.Middle) || Raylib.IsMouseButtonDown(MouseButton.Left)))
        {
            Vector2 delta = mouse - _lastMouse;
            if (delta.LengthSquared() > 0f)
            {
                State.GetBasis(out _, out _, out Vector3 right, out Vector3 up);
                float panScale = State.Distance * 0.0016f;
                Vector3 nextTarget = State.Target - right * (delta.X * panScale) + up * (delta.Y * panScale);
                State = State with { Target = nextTarget };
                _lastMouse = mouse;
                Touch();
                changed = true;
            }
        }

        if (onCanvas)
        {
            float wheel = Raylib.GetMouseWheelMove();
            if (MathF.Abs(wheel) > 0.001f)
            {
                float factor = MathF.Pow(0.88f, wheel);
                float nextDist = Math.Clamp(State.Distance * factor, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance);
                State = State with { Distance = nextDist };
                Touch();
                changed = true;
            }
        }

        return changed;
    }

    public bool HandleKeys(float dt)
    {
        bool changed = false;
        float yawSpeed = 1.6f * dt;
        float pitchSpeed = 1.4f * dt;

        if (Raylib.IsKeyDown(KeyboardKey.A) || Raylib.IsKeyDown(KeyboardKey.Left))
        {
            State = State with { Yaw = State.Yaw - yawSpeed };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.D) || Raylib.IsKeyDown(KeyboardKey.Right))
        {
            State = State with { Yaw = State.Yaw + yawSpeed };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.W) || Raylib.IsKeyDown(KeyboardKey.Up))
        {
            State = State with { Pitch = Math.Clamp(State.Pitch + pitchSpeed, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch) };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.S) || Raylib.IsKeyDown(KeyboardKey.Down))
        {
            State = State with { Pitch = Math.Clamp(State.Pitch - pitchSpeed, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch) };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.E))
        {
            State = State with { Distance = Math.Clamp(State.Distance * MathF.Pow(0.45f, dt), OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance) };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.Q))
        {
            State = State with { Distance = Math.Clamp(State.Distance * MathF.Pow(2.2f, dt), OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance) };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.R))
        {
            Reset();
            return true;
        }

        if (changed)
            Touch();

        return changed;
    }
}
