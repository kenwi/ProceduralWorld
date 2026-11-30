using System.Numerics;

namespace ProceduralWorld.Features.Camera;

public enum CameraMode
{
    Orbit = 0,
    Fly = 1,
}

/// <summary>
/// Gimbal-lock-free 6DOF camera pose using a right-handed OpenGL camera convention:
/// local +X = right, local +Y = up, local -Z = forward.
/// </summary>
public readonly record struct CameraPose(
    Vector3 Position,
    Quaternion Orientation,
    float FovDegrees)
{
    public const float MinFov = 2.0f;
    public const float MaxFov = 95f;

    public void GetBasis(out Vector3 position, out Vector3 forward, out Vector3 right, out Vector3 up)
    {
        Quaternion q = Quaternion.Normalize(Orientation);
        position = Position;
        right = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, q));
        up = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, q));
        forward = Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, q));
    }

    public static Quaternion CreateOrientationFromBasis(Vector3 right, Vector3 up, Vector3 forward)
    {
        Vector3 r = Vector3.Normalize(right);
        Vector3 f = Vector3.Normalize(forward);
        Vector3 u = Vector3.Normalize(Vector3.Cross(r, f));
        r = Vector3.Normalize(Vector3.Cross(f, u));

        // System.Numerics transforms row vectors (v * M), so rows 1..3 are local +X, +Y, +Z (-forward).
        var m = new Matrix4x4(
            r.X, r.Y, r.Z, 0f,
            u.X, u.Y, u.Z, 0f,
            -f.X, -f.Y, -f.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    public static CameraPose FromLookAt(Vector3 position, Vector3 target, Vector3 worldUp, float fovDegrees = 42f)
    {
        Vector3 forward = target - position;
        if (forward.LengthSquared() < 1e-10f)
            forward = -Vector3.UnitZ;
        else
            forward = Vector3.Normalize(forward);

        Vector3 upRef = worldUp.LengthSquared() < 1e-10f ? Vector3.UnitY : Vector3.Normalize(worldUp);
        if (MathF.Abs(Vector3.Dot(forward, upRef)) > 0.999f)
            upRef = Vector3.UnitZ;

        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, upRef));
        Vector3 up = Vector3.Cross(right, forward);
        return new CameraPose(position, CreateOrientationFromBasis(right, up, forward), Math.Clamp(fovDegrees, MinFov, MaxFov));
    }

    public static CameraPose FromYawPitchRoll(Vector3 position, float yawRad, float pitchRad, float rollRad, float fovDegrees = 42f)
    {
        Quaternion q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawRad)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitchRad)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rollRad);
        return new CameraPose(position, Quaternion.Normalize(q), Math.Clamp(fovDegrees, MinFov, MaxFov));
    }

    public CameraPose RotateLocal(float yawRad, float pitchRad, float rollRad)
    {
        Quaternion q = Quaternion.Normalize(Orientation);
        if (yawRad != 0f)
            q *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawRad);
        if (pitchRad != 0f)
            q *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitchRad);
        if (rollRad != 0f)
            q *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rollRad);
        return this with { Orientation = Quaternion.Normalize(q) };
    }

    public CameraPose TranslateLocal(float rightDelta, float upDelta, float forwardDelta)
    {
        GetBasis(out _, out Vector3 forward, out Vector3 right, out Vector3 up);
        Vector3 nextPos = Position + right * rightDelta + up * upDelta + forward * forwardDelta;
        return this with { Position = nextPos };
    }

    public CameraPose LevelHorizon()
    {
        GetBasis(out _, out Vector3 forward, out _, out Vector3 currentUp);
        Vector3 upRef = MathF.Abs(forward.Y) > 0.995f ? currentUp : Vector3.UnitY;
        return FromLookAt(Position, Position + forward, upRef, FovDegrees);
    }

    public void GetEulerDegrees(out float yawDeg, out float pitchDeg, out float rollDeg)
    {
        GetBasis(out _, out Vector3 forward, out Vector3 right, out Vector3 up);
        float pitch = MathF.Asin(Math.Clamp(forward.Y, -1f, 1f));
        float yaw = MathF.Atan2(-forward.X, -forward.Z);

        Vector3 levelRight = Vector3.Cross(forward, Vector3.UnitY);
        float roll;
        if (levelRight.LengthSquared() > 1e-6f)
        {
            levelRight = Vector3.Normalize(levelRight);
            Vector3 levelUp = Vector3.Cross(levelRight, forward);
            roll = MathF.Atan2(Vector3.Dot(right, levelUp), Vector3.Dot(right, levelRight));
        }
        else
        {
            roll = 0f;
        }

        const float radToDeg = 180f / MathF.PI;
        yawDeg = yaw * radToDeg;
        pitchDeg = pitch * radToDeg;
        rollDeg = roll * radToDeg;
    }
}
