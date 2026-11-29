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
        if (MathF.Abs(p.RotationAngle) > 1e-6f)
        {
            float c = MathF.Cos(p.RotationAngle);
            float s = MathF.Sin(p.RotationAngle);
            dir = new Vector3(dir.X * c - dir.Z * s, dir.Y, dir.X * s + dir.Z * c);
        }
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

    /// <summary>
    /// Computes local solar time in hours [0, 24) directly beneath <paramref name="point"/>
    /// based on its meridian angle relative to the subsolar point (12:00 = noon, 00:00 = midnight).
    /// </summary>
    public static float EstimateLocalSolarHours(Vector3 point, in PlanetParams p)
    {
        float horizSq = point.X * point.X + point.Z * point.Z;
        if (horizSq < 1e-6f)
            return 12.0f;

        float camAz = MathF.Atan2(point.Z, point.X);
        float hourAngle = p.LightAzimuth - camAz;
        float hours = 12.0f + hourAngle * (12.0f / MathF.PI);
        hours %= 24.0f;
        if (hours < 0f)
            hours += 24.0f;
        return hours;
    }
}
