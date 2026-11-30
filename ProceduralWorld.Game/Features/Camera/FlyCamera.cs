using System.Numerics;
using Raylib_cs;

namespace ProceduralWorld.Features.Camera;

/// <summary>
/// Interactive 6DOF spacecraft-style fly camera for exploring the 3D planet
/// from any angle, roll, or close-up surface skim without gimbal lock.
/// </summary>
public sealed class FlyCamera
{
    public const float MinSpeed = 0.05f;
    public const float MaxSpeed = 6.0f;
    const double InteractionGraceSeconds = 0.22;
    const float MaxPositionRadius = 600000.0f;
    const float LinearDamping = 10.0f;
    const float AngularDamping = 14.0f;

    bool _looking;
    Vector2 _lastMouse;
    double _lastInteractTime = -10;
    Vector3 _linearVelocity;
    Vector3 _angularVelocity;

    public CameraPose Pose { get; private set; } = OrbitCameraState.Default.ToPose();
    public float Speed { get; private set; } = 0.85f;
    public bool AutoSdfSpeed { get; set; } = true;
    public float EffectiveSpeed { get; private set; } = 0.85f;

    public bool IsLooking => _looking;

    public bool IsInteracting =>
        _looking
        || _linearVelocity.LengthSquared() > 1e-6f
        || _angularVelocity.LengthSquared() > 1e-6f
        || Raylib.GetTime() - _lastInteractTime < InteractionGraceSeconds;

    public void Touch() => _lastInteractTime = Raylib.GetTime();

    public void SetPose(CameraPose pose)
    {
        Pose = ClampPose(pose);
        StopMotion();
    }

    public void SetSpeed(float speed) => Speed = Math.Clamp(speed, MinSpeed, MaxSpeed);

    public void SetFov(float fovDegrees)
    {
        Pose = Pose with { FovDegrees = Math.Clamp(fovDegrees, CameraPose.MinFov, CameraPose.MaxFov) };
        Touch();
    }

    float GetFovSensitivityScale()
    {
        float cur = MathF.Tan(Pose.FovDegrees * 0.5f * (MathF.PI / 180f));
        float def = MathF.Tan(42f * 0.5f * (MathF.PI / 180f));
        return Math.Clamp(cur / def, 0.04f, 2.0f);
    }

    public void Reset()
    {
        Pose = OrbitCameraState.Default.ToPose();
        CancelPointerInteraction();
        StopMotion();
        Touch();
    }

    public void LevelHorizon()
    {
        Pose = Pose.LevelHorizon();
        _angularVelocity = Vector3.Zero;
        Touch();
    }

    public void AimAtDirection(Vector3 forward)
    {
        if (forward.LengthSquared() < 1e-8f)
            return;

        Vector3 fwd = Vector3.Normalize(forward);
        Vector3 upRef = Pose.Position.LengthSquared() > 1e-4f
            ? Vector3.Normalize(Pose.Position)
            : Vector3.UnitY;
        if (MathF.Abs(Vector3.Dot(fwd, upRef)) > 0.995f)
            upRef = MathF.Abs(Vector3.Dot(fwd, Vector3.UnitY)) > 0.995f ? Vector3.UnitX : Vector3.UnitY;

        Pose = CameraPose.FromLookAt(Pose.Position, Pose.Position + fwd, upRef, Pose.FovDegrees);
        _angularVelocity = Vector3.Zero;
    }

    public void CancelPointerInteraction() => _looking = false;

    public void StopMotion()
    {
        _linearVelocity = Vector3.Zero;
        _angularVelocity = Vector3.Zero;
    }

    public void RotateWithPlanet(float deltaAngleRad)
    {
        if (MathF.Abs(deltaAngleRad) <= 1e-7f) return;
        Quaternion qRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, deltaAngleRad);
        Vector3 nextPos = Vector3.Transform(Pose.Position, qRot);
        Quaternion nextOri = Quaternion.Normalize(qRot * Pose.Orientation);
        Pose = Pose with { Position = nextPos, Orientation = nextOri };
    }

    public float ComputeEffectiveSpeed(Func<Vector3, float> distanceEstimator)
    {
        float speed = Speed * 1000.0f;
        if (AutoSdfSpeed)
        {
            float de = MathF.Max(0.01f, distanceEstimator(Pose.Position));
            speed = Math.Clamp(de * 0.85f * Speed, 0.01f, 25000.0f);
        }

        EffectiveSpeed = speed;
        return speed;
    }

    public OrbitCameraState ToOrbitState()
    {
        Vector3 pos = Pose.Position;
        float dist = Math.Clamp(pos.Length(), OrbitCameraState.MinDistance, OrbitCameraState.MaxDistance);
        Vector3 offset = pos.LengthSquared() > 1e-6f ? Vector3.Normalize(pos) : Vector3.UnitZ;
        float pitch = Math.Clamp(MathF.Asin(Math.Clamp(offset.Y, -1f, 1f)), -OrbitCameraState.MaxPitch, OrbitCameraState.MaxPitch);
        float yaw = MathF.Atan2(offset.X, offset.Z);
        return new OrbitCameraState(Vector3.Zero, yaw, pitch, dist, Pose.FovDegrees);
    }

    public bool HandlePointer(int canvasWidth, int canvasHeight)
    {
        Vector2 mouse = Raylib.GetMousePosition();
        bool onCanvas = mouse.X >= 0 && mouse.X < canvasWidth && mouse.Y >= 0 && mouse.Y < canvasHeight;
        bool changed = false;

        if (onCanvas && (Raylib.IsMouseButtonPressed(MouseButton.Left) || Raylib.IsMouseButtonPressed(MouseButton.Right)))
        {
            _looking = true;
            _lastMouse = mouse;
        }

        if (Raylib.IsMouseButtonReleased(MouseButton.Left) && !Raylib.IsMouseButtonDown(MouseButton.Right))
            _looking = false;
        if (Raylib.IsMouseButtonReleased(MouseButton.Right) && !Raylib.IsMouseButtonDown(MouseButton.Left))
            _looking = false;

        if (_looking && (Raylib.IsMouseButtonDown(MouseButton.Left) || Raylib.IsMouseButtonDown(MouseButton.Right)))
        {
            Vector2 delta = mouse - _lastMouse;
            if (delta.LengthSquared() > 0f)
            {
                float sens = 0.0042f * GetFovSensitivityScale();
                Pose = Pose.RotateLocal(-delta.X * sens, -delta.Y * sens, 0f);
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
                bool ctrl = Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl);
                if (ctrl)
                {
                    float nextFov = Math.Clamp(Pose.FovDegrees * MathF.Pow(0.84f, wheel), CameraPose.MinFov, CameraPose.MaxFov);
                    Pose = Pose with { FovDegrees = nextFov };
                }
                else
                {
                    Speed = Math.Clamp(Speed * MathF.Pow(1.18f, wheel), MinSpeed, MaxSpeed);
                }
                Touch();
                changed = true;
            }
        }

        return changed;
    }

    public bool HandleKeys(float dt, Func<Vector3, float> distanceEstimator)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.X))
        {
            LevelHorizon();
            return true;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.R))
        {
            Reset();
            return true;
        }

        float moveSpeed = ComputeEffectiveSpeed(distanceEstimator);
        if (Raylib.IsKeyDown(KeyboardKey.LeftShift) || Raylib.IsKeyDown(KeyboardKey.RightShift))
            moveSpeed *= 2.5f;
        if (Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl))
            moveSpeed *= 0.25f;

        Vector3 localInput = Vector3.Zero;
        if (Raylib.IsKeyDown(KeyboardKey.W)) localInput.Z += 1f;
        if (Raylib.IsKeyDown(KeyboardKey.S)) localInput.Z -= 1f;
        if (Raylib.IsKeyDown(KeyboardKey.D)) localInput.X += 1f;
        if (Raylib.IsKeyDown(KeyboardKey.A)) localInput.X -= 1f;
        if (Raylib.IsKeyDown(KeyboardKey.Space)) localInput.Y += 1f;
        if (Raylib.IsKeyDown(KeyboardKey.C)) localInput.Y -= 1f;
        if (localInput.LengthSquared() > 1f)
            localInput = Vector3.Normalize(localInput);

        float fovScale = GetFovSensitivityScale();
        Vector3 angInput = Vector3.Zero;
        if (Raylib.IsKeyDown(KeyboardKey.Left)) angInput.Y += 1.4f * fovScale;
        if (Raylib.IsKeyDown(KeyboardKey.Right)) angInput.Y -= 1.4f * fovScale;
        if (Raylib.IsKeyDown(KeyboardKey.Up)) angInput.X += 1.2f * fovScale;
        if (Raylib.IsKeyDown(KeyboardKey.Down)) angInput.X -= 1.2f * fovScale;
        if (Raylib.IsKeyDown(KeyboardKey.Q)) angInput.Z += 1.6f;
        if (Raylib.IsKeyDown(KeyboardKey.E)) angInput.Z -= 1.6f;

        float linBlend = 1f - MathF.Exp(-LinearDamping * dt);
        float angBlend = 1f - MathF.Exp(-AngularDamping * dt);
        _linearVelocity = Vector3.Lerp(_linearVelocity, localInput * moveSpeed, linBlend);
        _angularVelocity = Vector3.Lerp(_angularVelocity, angInput, angBlend);

        bool moved = false;
        if (_angularVelocity.LengthSquared() > 1e-6f)
        {
            Pose = Pose.RotateLocal(_angularVelocity.Y * dt, _angularVelocity.X * dt, _angularVelocity.Z * dt);
            moved = true;
        }
        else
        {
            _angularVelocity = Vector3.Zero;
        }

        if (_linearVelocity.LengthSquared() > 1e-6f)
        {
            Pose = ClampPose(Pose.TranslateLocal(_linearVelocity.X * dt, _linearVelocity.Y * dt, _linearVelocity.Z * dt));
            moved = true;
        }
        else
        {
            _linearVelocity = Vector3.Zero;
        }

        if (moved)
            Touch();

        return moved;
    }

    static CameraPose ClampPose(CameraPose pose)
    {
        float len = pose.Position.Length();
        if (len > MaxPositionRadius)
            pose = pose with { Position = pose.Position * (MaxPositionRadius / len) };
        return pose with { FovDegrees = Math.Clamp(pose.FovDegrees, CameraPose.MinFov, CameraPose.MaxFov) };
    }
}
