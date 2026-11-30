using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;

namespace ProceduralWorld.Features.Planet;

/// <summary>
/// CPU-side planet SDF matching the GPU shader noise (Ashima 3D simplex / Perlin / cellular +
/// ridged detail + lunar Voronoi craters) so 500m surface-drop, AGL telemetry, auto-SDF fly speed,
/// and DoF autofocus align accurately with the rendered terrain.
/// </summary>
public static class PlanetMath
{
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

        return len - EvaluateSurfaceRadius(dir, p);
    }

    /// <summary>
    /// Terrain height in km relative to <see cref="PlanetParams.Radius"/> for a unit direction
    /// in planet-local (unrotated) space. Matches the GPU SDF heightfield.
    /// </summary>
    public static float EvaluateTerrainHeightKm(Vector3 dirUnit, in PlanetParams p)
    {
        Vector3 dir = Vector3.Normalize(dirUnit);
        Vector3 seedOffset = ComputeSeedOffset(p.Seed);
        float baseN = FbmNoise3D(dir, p, seedOffset);
        float detailN;

        if (p.PaletteIndex == Palette.MoonIndex)
        {
            baseN = Lerp(baseN, -0.34f, SmoothStep(-0.12f, -0.46f, baseN) * 0.62f);
            detailN = EvalLunarCraters(dir, seedOffset) + EvalDetailNoise(dir, p, seedOffset, baseN * p.Amplitude) * 0.35f;
        }
        else
        {
            float baseH = baseN * p.Amplitude;
            detailN = (baseH > p.SeaLevel - p.Amplitude * 0.14f)
                ? EvalDetailNoise(dir, p, seedOffset, baseH)
                : 0f;
        }

        return (baseN + detailN) * p.Amplitude;
    }

    /// <summary>
    /// Absolute surface radius (km) including ocean clamp for a planet-local unit direction.
    /// </summary>
    public static float EvaluateSurfaceRadius(Vector3 dirUnit, in PlanetParams p)
    {
        float terrainH = EvaluateTerrainHeightKm(dirUnit, p);
        return MathF.Max(p.Radius + p.SeaLevel, p.Radius + terrainH);
    }

    public static float EstimateDistance(Vector3 point, in PlanetParams p)
    {
        return EstimateSurfaceAltitude(point, p) * 0.72f;
    }

    public static float RaycastCenterDistance(CameraPose pose, in PlanetParams p)
    {
        pose.GetBasis(out Vector3 ro, out Vector3 rd, out _, out _);
        float outerR = p.Radius + p.Amplitude * 1.2f + 2.0f;
        float b = Vector3.Dot(ro, rd);
        float c = Vector3.Dot(ro, ro) - outerR * outerR;
        float h = b * b - c;
        if (h < 0f)
            return Math.Clamp(ro.Length() - p.Radius, 1f, 50000f);

        float t = MathF.Max(0.05f, -b - MathF.Sqrt(h));
        float tMax = -b + MathF.Sqrt(h);
        for (int i = 0; i < 64 && t < tMax; i++)
        {
            float d = EstimateDistance(ro + rd * t, p);
            if (d < 0.05f)
                return Math.Clamp(t, 0.5f, 50000f);
            t += MathF.Max(d, 0.05f);
        }

        return Math.Clamp(ro.Length() - p.Radius, 1f, 50000f);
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

    public static Vector3 ComputeSunDirection(in PlanetParams p)
    {
        float elRad = p.LightElevation * (MathF.PI / 180f);
        return Vector3.Normalize(new Vector3(
            MathF.Cos(elRad) * MathF.Cos(p.LightAzimuth),
            MathF.Sin(elRad),
            MathF.Cos(elRad) * MathF.Sin(p.LightAzimuth)));
    }

    public static Vector3 ComputeMoonPosition(in PlanetParams p)
    {
        Vector3 sunDir = ComputeSunDirection(p);

        // Orbital basis: u = tilted sunDir (phase 0 = solar eclipse), v = ecliptic tangent, w = ecliptic north
        Vector3 v = Vector3.Cross(Vector3.UnitY, sunDir);
        if (v.LengthSquared() < 1e-6f)
            v = Vector3.UnitX;
        v = Vector3.Normalize(v);
        Vector3 w = Vector3.Cross(sunDir, v);

        Vector3 u = sunDir * MathF.Cos(p.MoonOrbitTilt) + w * MathF.Sin(p.MoonOrbitTilt);
        Vector3 moonDir = Vector3.Normalize(u * MathF.Cos(p.MoonOrbitAngle) + v * MathF.Sin(p.MoonOrbitAngle));
        return moonDir * PlanetParams.MoonOrbitDistanceKm;
    }

    // --- GPU-matched procedural noise (exact port of planet.frag) ---

    static Vector3 ComputeSeedOffset(int seed)
    {
        float s = seed;
        return new Vector3(
            GlslMod(s * 17.137f, 251.0f),
            GlslMod(s * 31.293f, 251.0f),
            GlslMod(s * 47.419f, 251.0f));
    }

    static float FbmNoise3D(Vector3 dir, in PlanetParams p, Vector3 seedOffset)
    {
        int baseOctaves = Math.Clamp(p.Octaves, 1, 8);
        Vector3 pos = dir * p.Frequency + seedOffset;
        float sum = 0f;
        float amp = 0.5f;
        float ampNorm = 0f;
        for (int i = 0; i < baseOctaves; i++)
        {
            sum += SampleNoiseSingle3D(pos, p.NoiseType) * amp;
            ampNorm += amp;
            pos = pos * p.Lacunarity + new Vector3(13.7f, -7.3f, 5.1f);
            amp *= p.Gain;
        }
        return sum / MathF.Max(0.001f, ampNorm);
    }

    static float EvalDetailNoise(Vector3 dir, in PlanetParams p, Vector3 seedOffset, float baseH)
    {
        float landMask = p.PaletteIndex == Palette.MoonIndex
            ? 1.0f
            : SmoothStep(p.SeaLevel - p.Amplitude * 0.12f, p.SeaLevel + p.Amplitude * 0.14f, baseH);
        if (landMask <= 0.001f)
            return 0f;

        float beltN = SampleNoiseSingle3D(dir * 6.0f + seedOffset * 0.73f + new Vector3(11.4f, -6.8f, 19.2f), p.NoiseType);
        float mountainBelt = SmoothStep(0.18f, 0.62f, beltN);
        float rangeWeight = Lerp(0.03f, 0.85f, mountainBelt);
        float hillWeight = Lerp(0.20f, 0.78f, mountainBelt);

        float freq = 220.0f;
        float amp = 0.17f;
        float sum = 0f;
        Vector3 detailOffset = seedOffset + new Vector3(29.3f, -19.7f, 41.1f);

        for (int i = 0; i < 6; i++)
        {
            Vector3 sp = dir * freq + detailOffset + new Vector3(i * 11.3f, i * 7.9f, i * 5.7f);
            float n = SampleNoiseSingle3D(sp, p.NoiseType);
            float ridged = 1.0f - MathF.Abs(n);
            float peak = ridged * ridged;
            float shaped = (i < 2)
                ? (peak * 1.05f - 0.25f) * rangeWeight
                : Lerp(n * 0.55f, peak * 0.90f - 0.30f, 0.35f) * hillWeight;
            sum += shaped * amp;
            freq *= 2.85f;
            amp *= 0.44f;
        }

        return sum * landMask;
    }

    static float EvalLunarCraters(Vector3 dir, Vector3 seedOffset)
    {
        Vector3 off = seedOffset * 0.5f;
        float sum = CraterLayer(dir * 4.2f + off, 0.44f, 0.22f) * 0.36f;
        sum += CraterLayer(dir * 11.5f + off * 1.7f + new Vector3(13.1f, -7.4f, 5.2f), 0.55f, 0.12f) * 0.18f;
        sum += CraterLayer(dir * 28.0f - off * 1.3f + new Vector3(-9.2f, 17.6f, 3.8f), 0.58f, 0.0f) * 0.08f;
        sum += CraterLayer(dir * 72.0f + off * 2.1f + new Vector3(4.5f, -19.2f, 11.7f), 0.55f, 0.0f) * 0.035f;
        return sum;
    }

    static float CraterLayer(Vector3 p, float density, float centralPeak)
    {
        Vector3 i = Floor(p);
        Vector3 f = p - i;
        float disp = 0f;

        for (int z = -1; z <= 1; z++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    var n = new Vector3(x, y, z);
                    Vector3 rnd = Hash33(i + n);
                    if (rnd.X > density)
                        continue;
                    Vector3 center = n + rnd;
                    float d = (center - f).Length();
                    float radius = Lerp(0.28f, 0.56f, rnd.Y);
                    float r = d / radius;
                    if (r < 1.0f)
                    {
                        float bowl = MathF.Max(-0.72f, r * r * 1.45f - 1.0f);
                        float rimArg = (r - 0.80f) / 0.13f;
                        float rim = 0.28f * MathF.Exp(-rimArg * rimArg);
                        float peak = centralPeak * MathF.Exp(-r * r * 36.0f);
                        float edge = 1.0f - SmoothStep(0.86f, 1.0f, r);
                        disp += (bowl + rim + peak) * edge;
                    }
                }
            }
        }
        return disp;
    }

    static float SampleNoiseSingle3D(Vector3 p, PlanetNoiseType noiseType) => noiseType switch
    {
        PlanetNoiseType.Perlin => PerlinNoise3D(p),
        PlanetNoiseType.Cellular => CellularNoise3D(p),
        _ => Simplex3D(p),
    };

    static Vector4 Permute(Vector4 x) => GlslMod((x * 34.0f + Vector4.One) * x, 289.0f);

    static Vector4 TaylorInvSqrt(Vector4 r) => new Vector4(1.79284291400159f) - 0.85373472095314f * r;

    static float Simplex3D(Vector3 v)
    {
        const float cx = 1.0f / 6.0f;
        const float cy = 1.0f / 3.0f;

        Vector3 i = Floor(v + new Vector3(Vector3.Dot(v, new Vector3(cy))));
        Vector3 x0 = v - i + new Vector3(Vector3.Dot(i, new Vector3(cx)));

        var g = new Vector3(
            x0.X >= x0.Y ? 1f : 0f,
            x0.Y >= x0.Z ? 1f : 0f,
            x0.Z >= x0.X ? 1f : 0f);
        Vector3 l = Vector3.One - g;
        var lZxy = new Vector3(l.Z, l.X, l.Y);
        Vector3 i1 = Vector3.Min(g, lZxy);
        Vector3 i2 = Vector3.Max(g, lZxy);

        Vector3 x1 = x0 - i1 + new Vector3(cx);
        Vector3 x2 = x0 - i2 + new Vector3(cy);
        Vector3 x3 = x0 - new Vector3(0.5f);

        i = GlslMod(i, 289.0f);
        Vector4 p = Permute(
            Permute(
                Permute(new Vector4(i.Z) + new Vector4(0f, i1.Z, i2.Z, 1f))
                + new Vector4(i.Y) + new Vector4(0f, i1.Y, i2.Y, 1f))
            + new Vector4(i.X) + new Vector4(0f, i1.X, i2.X, 1f));

        const float nsX = 2.0f / 7.0f;
        const float nsY = (1.0f / 7.0f) * 0.5f - 1.0f;
        const float nsZ = 1.0f / 7.0f;

        Vector4 j = p - 49.0f * Floor(p * (nsZ * nsZ));
        Vector4 x_ = Floor(j * nsZ);
        Vector4 y_ = Floor(j - 7.0f * x_);

        Vector4 x = x_ * nsX + new Vector4(nsY);
        Vector4 y = y_ * nsX + new Vector4(nsY);
        Vector4 h = Vector4.One - Vector4.Abs(x) - Vector4.Abs(y);

        var b0 = new Vector4(x.X, x.Y, y.X, y.Y);
        var b1 = new Vector4(x.Z, x.W, y.Z, y.W);

        Vector4 s0 = Floor(b0) * 2.0f + Vector4.One;
        Vector4 s1 = Floor(b1) * 2.0f + Vector4.One;
        var sh = new Vector4(
            h.X <= 0f ? -1f : 0f,
            h.Y <= 0f ? -1f : 0f,
            h.Z <= 0f ? -1f : 0f,
            h.W <= 0f ? -1f : 0f);

        var a0 = new Vector4(b0.X, b0.Z, b0.Y, b0.W) + new Vector4(s0.X, s0.Z, s0.Y, s0.W) * new Vector4(sh.X, sh.X, sh.Y, sh.Y);
        var a1 = new Vector4(b1.X, b1.Z, b1.Y, b1.W) + new Vector4(s1.X, s1.Z, s1.Y, s1.W) * new Vector4(sh.Z, sh.Z, sh.W, sh.W);

        var p0 = new Vector3(a0.X, a0.Y, h.X);
        var p1 = new Vector3(a0.Z, a0.W, h.Y);
        var p2 = new Vector3(a1.X, a1.Y, h.Z);
        var p3 = new Vector3(a1.Z, a1.W, h.W);

        Vector4 norm = TaylorInvSqrt(new Vector4(
            Vector3.Dot(p0, p0),
            Vector3.Dot(p1, p1),
            Vector3.Dot(p2, p2),
            Vector3.Dot(p3, p3)));
        p0 *= norm.X;
        p1 *= norm.Y;
        p2 *= norm.Z;
        p3 *= norm.W;

        Vector4 m = Vector4.Max(
            new Vector4(0.6f) - new Vector4(
                Vector3.Dot(x0, x0),
                Vector3.Dot(x1, x1),
                Vector3.Dot(x2, x2),
                Vector3.Dot(x3, x3)),
            Vector4.Zero);
        m *= m;
        return 42.0f * Vector4.Dot(m * m, new Vector4(
            Vector3.Dot(p0, x0),
            Vector3.Dot(p1, x1),
            Vector3.Dot(p2, x2),
            Vector3.Dot(p3, x3)));
    }

    static float Hash31(Vector3 p)
    {
        p = Fract(p * 0.1031f);
        p += new Vector3(Vector3.Dot(p, new Vector3(p.Y + 33.33f, p.Z + 33.33f, p.X + 33.33f)));
        return Fract((p.X + p.Y) * p.Z);
    }

    static Vector3 Hash33(Vector3 p)
    {
        p = Fract(p * new Vector3(0.1031f, 0.1030f, 0.0973f));
        p += new Vector3(Vector3.Dot(p, new Vector3(p.Y + 33.33f, p.X + 33.33f, p.Z + 33.33f)));
        return Fract(new Vector3(p.X + p.Y, p.X + p.X, p.Y + p.X) * new Vector3(p.Z, p.Y, p.X));
    }

    static float PerlinNoise3D(Vector3 p)
    {
        Vector3 i = Floor(p);
        Vector3 f = p - i;
        Vector3 u = f * f * f * (f * (f * 6.0f - new Vector3(15.0f)) + new Vector3(10.0f));

        float n000 = Hash31(i + new Vector3(0f, 0f, 0f));
        float n100 = Hash31(i + new Vector3(1f, 0f, 0f));
        float n010 = Hash31(i + new Vector3(0f, 1f, 0f));
        float n110 = Hash31(i + new Vector3(1f, 1f, 0f));
        float n001 = Hash31(i + new Vector3(0f, 0f, 1f));
        float n101 = Hash31(i + new Vector3(1f, 0f, 1f));
        float n011 = Hash31(i + new Vector3(0f, 1f, 1f));
        float n111 = Hash31(i + new Vector3(1f, 1f, 1f));

        float nx00 = Lerp(n000, n100, u.X);
        float nx10 = Lerp(n010, n110, u.X);
        float nx01 = Lerp(n001, n101, u.X);
        float nx11 = Lerp(n011, n111, u.X);
        float nxy0 = Lerp(nx00, nx10, u.Y);
        float nxy1 = Lerp(nx01, nx11, u.Y);
        return Lerp(nxy0, nxy1, u.Z) * 2.0f - 1.0f;
    }

    static float CellularNoise3D(Vector3 p)
    {
        Vector3 i = Floor(p);
        Vector3 f = p - i;
        float minDist = 8.0f;
        for (int z = -1; z <= 1; z++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    var neighbor = new Vector3(x, y, z);
                    Vector3 pt = Hash33(i + neighbor);
                    Vector3 diff = neighbor + pt - f;
                    minDist = MathF.Min(minDist, Vector3.Dot(diff, diff));
                }
            }
        }
        return 1.0f - Math.Clamp(MathF.Sqrt(minDist) * 1.4f, 0.0f, 2.0f);
    }

    static float GlslMod(float x, float y) => x - y * MathF.Floor(x / y);

    static Vector3 GlslMod(Vector3 v, float y) => new(GlslMod(v.X, y), GlslMod(v.Y, y), GlslMod(v.Z, y));

    static Vector4 GlslMod(Vector4 v, float y) => new(GlslMod(v.X, y), GlslMod(v.Y, y), GlslMod(v.Z, y), GlslMod(v.W, y));

    static float Fract(float x) => x - MathF.Floor(x);

    static Vector3 Fract(Vector3 v) => new(Fract(v.X), Fract(v.Y), Fract(v.Z));

    static Vector3 Floor(Vector3 v) => new(MathF.Floor(v.X), MathF.Floor(v.Y), MathF.Floor(v.Z));

    static Vector4 Floor(Vector4 v) => new(MathF.Floor(v.X), MathF.Floor(v.Y), MathF.Floor(v.Z), MathF.Floor(v.W));

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
