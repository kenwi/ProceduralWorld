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
    float AtmosphereThickness,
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
    float DofFocusDistance,
    float RotationAngle = 0.0f,
    bool CloudsEnabled = true,
    float CloudCoverage = 0.50f,
    float MoonOrbitAngle = 0.55f,
    float MoonOrbitTilt = 0.0f)
{
    // Real 1:1 Earth-Moon scale (1 unit = 1 km):
    // Moon radius: 1,737.4 km, orbital distance: 384,400 km
    // Apparent angular radius from Earth surface: ~0.263 deg (matches Sun's ~0.266 deg for exact total eclipses)
    public const float MoonRadiusKm = 1737.4f;
    public const float MoonOrbitDistanceKm = 384400.0f;
    // 1 world unit = 1 km. 1:1 real Earth scale:
    // Earth radius: 6,371 km
    // Mountain relief: 8.85 km (Mount Everest scale)
    // Atmosphere height: 110 km (Karman line ~100 km)
    public static PlanetParams Default => new(
        Seed: 1337,
        Radius: 6371.0f,
        AtmosphereThickness: 110.0f,
        NoiseType: PlanetNoiseType.OpenSimplex2,
        Frequency: 1.15f,
        Octaves: 6,
        Lacunarity: 2.15f,
        Gain: 0.52f,
        Amplitude: 8.85f,
        SeaLevel: 0.0f,
        PaletteIndex: 0,
        Quality: PlanetQuality.Balanced,
        LightAzimuth: 0.85f,
        LightElevation: 28.0f,
        SoftShadows: true,
        Headlamp: false,
        AoStrength: 0.72f,
        FogDensity: 0.18f,
        Roughness: 0.58f,
        Metallic: 0.06f,
        GlowStrength: 0.55f,
        DofEnabled: false,
        DofAutoFocus: true,
        DofAperture: 20.0f,
        DofFocusDistance: 12000.0f);

    public float BoundingRadius => Radius + MathF.Max(AtmosphereThickness, MathF.Abs(Amplitude) * 1.5f);

    public string PaletteName => Palette.GetName(PaletteIndex);

    /// <summary>
    /// Applies a planetary body preset (e.g. airless cratered Moon vs atmospheric worlds)
    /// while preserving camera-independent simulation state like Seed and RotationAngle.
    /// </summary>
    public PlanetParams WithPalettePreset(int paletteIndex)
    {
        int idx = Math.Clamp(paletteIndex, 0, Palette.Count - 1);
        if (idx == Palette.MoonIndex)
        {
            return this with
            {
                PaletteIndex = idx,
                SeaLevel = -100.0f,
                Amplitude = 10.5f,
                AtmosphereThickness = 20.0f,
                GlowStrength = 0.0f,
                CloudsEnabled = false,
                Roughness = 0.92f,
                Metallic = 0.02f,
            };
        }

        // Restoring from Moon back to an atmospheric planet preset
        bool wasMoon = PaletteIndex == Palette.MoonIndex;
        return this with
        {
            PaletteIndex = idx,
            SeaLevel = wasMoon ? Default.SeaLevel : SeaLevel,
            Amplitude = wasMoon ? Default.Amplitude : Amplitude,
            AtmosphereThickness = wasMoon ? Default.AtmosphereThickness : AtmosphereThickness,
            GlowStrength = wasMoon ? Default.GlowStrength : GlowStrength,
            CloudsEnabled = wasMoon ? Default.CloudsEnabled : CloudsEnabled,
            Roughness = wasMoon ? Default.Roughness : Roughness,
            Metallic = wasMoon ? Default.Metallic : Metallic,
        };
    }
}
