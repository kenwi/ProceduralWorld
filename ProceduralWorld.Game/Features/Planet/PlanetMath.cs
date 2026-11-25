using System.Numerics;
using ProceduralWorld.Features.Camera;

namespace ProceduralWorld.Features.Planet;

/// <summary>
/// CPU-side planet SDF using FastNoiseLite so auto-SDF fly speed, altitude telemetry,
/// and DoF autofocus match the GPU raymarcher.
/// </summary>
public static class PlanetMath
{
    static readonly FastNoiseLite Noise = new();

    static void ConfigureNoise(in PlanetParams p)
    {
        Noise.SetSeed(p.Seed);
        Noise.SetFrequency(p.Frequency);
        Noise.SetNoiseType(p.NoiseType switch
        {
            PlanetNoiseType.Perlin => FastNoiseLite.NoiseType.Perlin,
            PlanetNoiseType.Cellular => FastNoiseLite.NoiseType.Cellular,
            _ => FastNoiseLite.NoiseType.OpenSimplex2,
        });
        Noise.SetFractalType(FastNoiseLite.FractalType.FBm);
        Noise.SetFractalOctaves(Math.Clamp(p.Octaves, 1, 8));
        Noise.SetFractalLacunarity(p.Lacunarity);
        Noise.SetFractalGain(p.Gain);
    }

    /// <summary>
    /// Exact radial altitude (in km) above the terrain or ocean surface directly beneath <paramref name="point"/>.
    /// </summary>
    public static float EstimateSurfaceAltitude(Vector3 point, in PlanetParams p)
    {
        float len = point.Length();
        if (len < 1e-4f)
            return -p.Radius;

        Vector3 dir = point / len;
        ConfigureNoise(p);
        float n = Noise.GetNoise(dir.X, dir.Y, dir.Z);
        float terrainHeight = n * p.Amplitude;
        float surfaceRadius = MathF.Max(p.Radius + p.SeaLevel, p.Radius + terrainHeight);
        return len - surfaceRadius;
    }

    public static float EstimateDistance(Vector3 point, in PlanetParams p)
    {
        return EstimateSurfaceAltitude(point, p) * 0.72f;
    }

    public static float RaycastCenterDistance(CameraPose pose, in PlanetParams p)
    {
        pose.GetBasis(out Vector3 ro, out Vector3 rd, out _, out _);
        float t = 0f;
        float maxT = MathF.Max(p.Radius * 8f, ro.Length() + p.BoundingRadius * 2f);

        for (int i = 0; i < 64; i++)
        {
            float d = EstimateDistance(ro + rd * t, p);
            if (d < MathF.Max(0.005f, t * 0.001f))
                return MathF.Max(0.05f, t);
            t += d;
            if (t > maxT)
                break;
        }

        return MathF.Max(0.5f, ro.Length() - p.Radius);
    }
}
