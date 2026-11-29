using Raylib_cs;

namespace ProceduralWorld.Features.Coloring;

public readonly record struct PaletteStop(float Position, byte R, byte G, byte B);

/// <summary>
/// Elevation-indexed planetary biome palettes sampled by the GPU SDF shader via a LUT texture.
/// </summary>
public static class Palette
{
    public const int Count = 6;
    public const int MoonIndex = 5;

    static readonly string[] Names =
    [
        "Terran",
        "Martian",
        "Glacial",
        "Volcanic",
        "Alien",
        "Moon",
    ];

    static readonly PaletteStop[][] Stops =
    [
        // 0: Terran (deep ocean -> shallow -> sand -> grass -> forest -> rock -> snow)
        [
            new(0.00f, 10, 28, 72),
            new(0.28f, 18, 68, 138),
            new(0.46f, 34, 128, 178),
            new(0.50f, 194, 178, 128),
            new(0.58f, 68, 134, 58),
            new(0.72f, 46, 94, 48),
            new(0.85f, 118, 108, 98),
            new(0.95f, 235, 240, 246),
            new(1.00f, 250, 252, 255),
        ],
        // 1: Martian (rust basins -> ochre plains -> terracotta ridges -> pale dust peaks)
        [
            new(0.00f, 48, 22, 16),
            new(0.35f, 112, 46, 28),
            new(0.55f, 168, 78, 42),
            new(0.78f, 206, 124, 72),
            new(0.92f, 226, 176, 138),
            new(1.00f, 244, 226, 212),
        ],
        // 2: Glacial (abyssal blue -> frozen sea -> cyan glacier -> snowfield)
        [
            new(0.00f, 12, 26, 54),
            new(0.40f, 32, 82, 136),
            new(0.55f, 112, 184, 216),
            new(0.75f, 198, 228, 244),
            new(1.00f, 246, 252, 255),
        ],
        // 3: Volcanic (magma -> glowing crust -> basalt -> ash peaks)
        [
            new(0.00f, 255, 112, 20),
            new(0.28f, 212, 46, 14),
            new(0.48f, 52, 26, 24),
            new(0.68f, 42, 38, 42),
            new(0.88f, 88, 82, 86),
            new(1.00f, 152, 146, 148),
        ],
        // 4: Alien (indigo sea -> teal shelf -> violet flora -> amber highlands)
        [
            new(0.00f, 22, 14, 62),
            new(0.42f, 26, 98, 122),
            new(0.54f, 64, 176, 148),
            new(0.72f, 126, 68, 162),
            new(0.88f, 212, 124, 96),
            new(1.00f, 246, 224, 176),
        ],
        // 5: Moon (dark basaltic maria -> lunar dust -> pale highlands -> bright crater rims)
        [
            new(0.00f, 52, 54, 58),
            new(0.32f, 76, 78, 82),
            new(0.52f, 128, 128, 126),
            new(0.75f, 168, 166, 162),
            new(0.92f, 206, 204, 198),
            new(1.00f, 228, 226, 222),
        ],
    ];

    public static string GetName(int index) => Names[Math.Clamp(index, 0, Count - 1)];

    public static Color Sample(int paletteIndex, float t)
    {
        PaletteStop[] stops = Stops[Math.Clamp(paletteIndex, 0, Count - 1)];
        float u = Math.Clamp(t, 0f, 1f);

        for (int i = 0; i < stops.Length - 1; i++)
        {
            PaletteStop a = stops[i];
            PaletteStop b = stops[i + 1];
            if (u <= b.Position)
            {
                float span = MathF.Max(1e-5f, b.Position - a.Position);
                float f = (u - a.Position) / span;
                return new Color(
                    (byte)Math.Clamp((int)MathF.Round(a.R + (b.R - a.R) * f), 0, 255),
                    (byte)Math.Clamp((int)MathF.Round(a.G + (b.G - a.G) * f), 0, 255),
                    (byte)Math.Clamp((int)MathF.Round(a.B + (b.B - a.B) * f), 0, 255),
                    (byte)255);
            }
        }

        PaletteStop last = stops[^1];
        return new Color(last.R, last.G, last.B, (byte)255);
    }
}
