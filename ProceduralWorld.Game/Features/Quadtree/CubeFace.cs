using System.Numerics;

namespace ProceduralWorld.Features.Quadtree;

public enum CubeFace : byte
{
    PosX = 0,
    NegX = 1,
    PosY = 2,
    NegY = 3,
    PosZ = 4,
    NegZ = 5,
}

/// <summary>
/// Maps a face UV in [-1, 1]^2 onto the unit cube, then onto the unit sphere,
/// and provides the inverse projection from a sphere direction onto a face plane.
/// All 6 faces share right-handed outward CCW orientation (dP/du x dP/dv points outward).
/// </summary>
public static class CubeFaceMath
{
    public const int FaceCount = 6;

    public static Vector3 UvToCube(CubeFace face, float u, float v) => face switch
    {
        CubeFace.PosX => new Vector3(1f, v, -u),
        CubeFace.NegX => new Vector3(-1f, v, u),
        CubeFace.PosY => new Vector3(u, 1f, -v),
        CubeFace.NegY => new Vector3(u, -1f, v),
        CubeFace.PosZ => new Vector3(u, v, 1f),
        CubeFace.NegZ => new Vector3(-u, v, -1f),
        _ => new Vector3(u, v, 1f),
    };

    public static Vector3 UvToSphere(CubeFace face, float u, float v) =>
        Vector3.Normalize(UvToCube(face, u, v));

    public static Vector3 UvToSphere(CubeFace face, double u, double v)
    {
        double x, y, z;
        switch (face)
        {
            case CubeFace.PosX: x = 1.0; y = v; z = -u; break;
            case CubeFace.NegX: x = -1.0; y = v; z = u; break;
            case CubeFace.PosY: x = u; y = 1.0; z = -v; break;
            case CubeFace.NegY: x = u; y = -1.0; z = v; break;
            case CubeFace.PosZ: x = u; y = v; z = 1.0; break;
            case CubeFace.NegZ: x = -u; y = v; z = -1.0; break;
            default: x = u; y = v; z = 1.0; break;
        }
        double invLen = 1.0 / Math.Sqrt(x * x + y * y + z * z);
        return new Vector3((float)(x * invLen), (float)(y * invLen), (float)(z * invLen));
    }

    /// <summary>
    /// Projects a unit direction onto the given cube face plane if the direction
    /// lies in that face's half-space. Returned (u, v) may be outside [-1, 1] and
    /// can be clamped to a patch's UV bounds to find the closest point on the patch.
    /// </summary>
    public static bool TryProjectToFaceUv(CubeFace face, Vector3 dirUnit, out float u, out float v)
    {
        const float eps = 1e-4f;
        switch (face)
        {
            case CubeFace.PosX:
                if (dirUnit.X <= eps) { u = v = 0f; return false; }
                u = -dirUnit.Z / dirUnit.X;
                v = dirUnit.Y / dirUnit.X;
                return true;
            case CubeFace.NegX:
                if (dirUnit.X >= -eps) { u = v = 0f; return false; }
                u = dirUnit.Z / -dirUnit.X;
                v = dirUnit.Y / -dirUnit.X;
                return true;
            case CubeFace.PosY:
                if (dirUnit.Y <= eps) { u = v = 0f; return false; }
                u = dirUnit.X / dirUnit.Y;
                v = -dirUnit.Z / dirUnit.Y;
                return true;
            case CubeFace.NegY:
                if (dirUnit.Y >= -eps) { u = v = 0f; return false; }
                u = dirUnit.X / -dirUnit.Y;
                v = dirUnit.Z / -dirUnit.Y;
                return true;
            case CubeFace.PosZ:
                if (dirUnit.Z <= eps) { u = v = 0f; return false; }
                u = dirUnit.X / dirUnit.Z;
                v = dirUnit.Y / dirUnit.Z;
                return true;
            case CubeFace.NegZ:
                if (dirUnit.Z >= -eps) { u = v = 0f; return false; }
                u = -dirUnit.X / -dirUnit.Z;
                v = dirUnit.Y / -dirUnit.Z;
                return true;
            default:
                u = v = 0f;
                return false;
        }
    }
}
