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
    const float AngularDamping = 10.0f;
    const float PointerAngularDamping = 14.0f;

    bool _orbiting;
    Vector2 _lastMouse;
    Vector2 _angularVelocity; // X = yaw rad/s, Y = pitch rad/s
    double _lastClickTime = -10;
    Vector2 _lastClickPos;
    double _lastInteractTime = -10;

    public OrbitCameraState State { get; private set; } = OrbitCameraState.Default;

    public bool IsInteracting =>
        _orbiting
        || _angularVelocity.LengthSquared() > 1e-6f
        || Raylib.GetTime() - _lastInteractTime < InteractionGraceSeconds;

    public void Touch() => _lastInteractTime = Raylib.GetTime();

    public void StopMotion() => _angularVelocity = Vector2.Zero;

    public void RotateWithPlanet(float deltaAngleRad)
    {
        if (MathF.Abs(deltaAngleRad) <= 1e-7f) return;
        State = State with { Target = Vector3.Zero, Yaw = State.Yaw + deltaAngleRad };
    }

    public void Reset()
    {
        State = OrbitCameraState.Default;
        CancelPointerInteraction();
        StopMotion();
        Touch();
    }

    public void SetState(OrbitCameraState state)
    {
        State = state with
        {
            Target = Vector3.Zero,
            Pitch = Math.Clamp(state.Pitch, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch),
            Distance = Math.Clamp(state.Distance, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance),
            FovDegrees = Math.Clamp(state.FovDegrees, CameraPose.MinFov, CameraPose.MaxFov),
        };
        StopMotion();
    }

    public void SetFov(float fovDegrees)
    {
        State = State with { FovDegrees = Math.Clamp(fovDegrees, CameraPose.MinFov, CameraPose.MaxFov) };
        Touch();
    }

    float GetFovSensitivityScale()
    {
        float cur = MathF.Tan(State.FovDegrees * 0.5f * (MathF.PI / 180f));
        float def = MathF.Tan(42f * 0.5f * (MathF.PI / 180f));
        return Math.Clamp(cur / def, 0.04f, 2.0f);
    }

    public void CancelPointerInteraction()
    {
        _orbiting = false;
    }

    public bool HandlePointer(int canvasWidth, int canvasHeight, float dt)
    {
        Vector2 mouse = Raylib.GetMousePosition();
        bool onCanvas = mouse.X >= 0 && mouse.X < canvasWidth && mouse.Y >= 0 && mouse.Y < canvasHeight;
        bool changed = false;

        if (onCanvas && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            double now = Raylib.GetTime();
            if (now - _lastClickTime <= DoubleClickWindowSeconds && Vector2.Distance(mouse, _lastClickPos) <= DoubleClickDistance)
            {
                State = State with
                {
                    Target = Vector3.Zero,
                    Distance = Math.Clamp(State.Distance * 0.65f, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance),
                };
                _lastClickTime = -10;
                _orbiting = false;
                Touch();
                return true;
            }

            _lastClickTime = now;
            _lastClickPos = mouse;
            _lastMouse = mouse;
            _orbiting = true;
        }

        if (Raylib.IsMouseButtonReleased(MouseButton.Left))
            _orbiting = false;

        if (_orbiting && Raylib.IsMouseButtonDown(MouseButton.Left))
        {
            Vector2 delta = mouse - _lastMouse;
            if (delta.LengthSquared() > 0f)
            {
                float sens = 0.0055f * GetFovSensitivityScale();
                float safeDt = MathF.Max(dt, 1f / 240f);
                var targetVel = new Vector2(-delta.X * sens / safeDt, delta.Y * sens / safeDt);
                float blend = 1f - MathF.Exp(-PointerAngularDamping * safeDt);
                _angularVelocity = Vector2.Lerp(_angularVelocity, targetVel, blend);
                _lastMouse = mouse;
                Touch();
                changed = true;
            }
            else
            {
                float blend = 1f - MathF.Exp(-PointerAngularDamping * MathF.Max(dt, 1f / 240f));
                _angularVelocity = Vector2.Lerp(_angularVelocity, Vector2.Zero, blend);
            }
        }

        if (onCanvas)
        {
            float wheel = Raylib.GetMouseWheelMove();
            if (MathF.Abs(wheel) > 0.001f)
            {
                bool ctrl = Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl);
                if (ctrl)
                {
                    float nextFov = Math.Clamp(State.FovDegrees * MathF.Pow(0.84f, wheel), CameraPose.MinFov, CameraPose.MaxFov);
                    State = State with { FovDegrees = nextFov };
                }
                else
                {
                    float factor = MathF.Pow(0.88f, wheel);
                    float nextDist = Math.Clamp(State.Distance * factor, OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance);
                    State = State with { Target = Vector3.Zero, Distance = nextDist };
                }
                Touch();
                changed = true;
            }
        }

        return changed;
    }

    public bool HandleKeys(float dt)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.R))
        {
            Reset();
            return true;
        }

        bool changed = false;
        Vector2 angInput = Vector2.Zero;
        if (Raylib.IsKeyDown(KeyboardKey.A) || Raylib.IsKeyDown(KeyboardKey.Left))
            angInput.X -= 1.6f;
        if (Raylib.IsKeyDown(KeyboardKey.D) || Raylib.IsKeyDown(KeyboardKey.Right))
            angInput.X += 1.6f;
        if (Raylib.IsKeyDown(KeyboardKey.W) || Raylib.IsKeyDown(KeyboardKey.Up))
            angInput.Y += 1.4f;
        if (Raylib.IsKeyDown(KeyboardKey.S) || Raylib.IsKeyDown(KeyboardKey.Down))
            angInput.Y -= 1.4f;

        if (!_orbiting || angInput.LengthSquared() > 0f)
        {
            float angBlend = 1f - MathF.Exp(-AngularDamping * dt);
            _angularVelocity = Vector2.Lerp(_angularVelocity, angInput, angBlend);
        }

        if (_angularVelocity.LengthSquared() > 1e-6f)
        {
            float nextYaw = State.Yaw + _angularVelocity.X * dt;
            float nextPitch = Math.Clamp(State.Pitch + _angularVelocity.Y * dt, -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch);
            if ((nextPitch >= OrbitCameraState.MaxPitch && _angularVelocity.Y > 0f)
                || (nextPitch <= -OrbitCameraState.MaxPitch && _angularVelocity.Y < 0f))
            {
                _angularVelocity.Y = 0f;
            }

            State = State with { Target = Vector3.Zero, Yaw = nextYaw, Pitch = nextPitch };
            changed = true;
        }
        else
        {
            _angularVelocity = Vector2.Zero;
        }

        if (Raylib.IsKeyDown(KeyboardKey.E))
        {
            State = State with { Target = Vector3.Zero, Distance = Math.Clamp(State.Distance * MathF.Pow(0.45f, dt), OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance) };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.Q))
        {
            State = State with { Target = Vector3.Zero, Distance = Math.Clamp(State.Distance * MathF.Pow(2.2f, dt), OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance) };
            changed = true;
        }

        if (changed)
            Touch();

        return changed;
    }
}
