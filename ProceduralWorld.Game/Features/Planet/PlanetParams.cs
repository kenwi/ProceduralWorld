using ProceduralWorld.Features.Coloring;

namespace ProceduralWorld.Features.Planet;

public enum PlanetQuality
{
    Fast = 0,
    Balanced = 1,
    High = 2,
}

public enum PlanetNoiseType
{
    OpenSimplex2 = 0,
    Perlin = 1,
    Cellular = 2,
}

public readonly record struct PlanetParams(
    int Seed,
    float Radius,
    PlanetNoiseType NoiseType,
    float Frequency,
    int Octaves,
    float Lacunarity,
    float Gain,
    float Amplitude,
    float SeaLevel,
    int PaletteIndex,
    PlanetQuality Quality,
    float LightAzimuth,
    float LightElevation,
    bool SoftShadows,
    bool Headlamp,
    float AoStrength,
    float FogDensity,
    float Roughness,
    float Metallic,
    float GlowStrength,
    bool DofEnabled,
    bool DofAutoFocus,
    float DofAperture,
    float DofFocusDistance)
{
    public static PlanetParams Default => new(
        Seed: 1337,
        Radius: 2.0f,
        NoiseType: PlanetNoiseType.OpenSimplex2,
        Frequency: 1.85f,
        Octaves: 5,
        Lacunarity: 2.1f,
        Gain: 0.5f,
        Amplitude: 0.16f,
        SeaLevel: 0.0f,
        PaletteIndex: 0,
        Quality: PlanetQuality.Balanced,
        LightAzimuth: 0.85f,
        LightElevation: 32.0f,
        SoftShadows: true,
        Headlamp: false,
        AoStrength: 0.72f,
        FogDensity: 0.18f,
        Roughness: 0.58f,
        Metallic: 0.06f,
        GlowStrength: 0.42f,
        DofEnabled: false,
        DofAutoFocus: true,
        DofAperture: 0.015f,
        DofFocusDistance: 2.4f);

    public float BoundingRadius => Radius + MathF.Abs(Amplitude) * 1.35f + 0.35f;

    public string PaletteName => Palette.GetName(PaletteIndex);
}
