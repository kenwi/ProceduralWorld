using System.Numerics;

namespace ProceduralWorld.Features.Rendering;

public enum SsaaMode
{
    Off = 0,
    X2 = 1,
    X4 = 2,
}

public static class SsaaPattern
{
    static readonly Vector2[] OffSamples = [Vector2.Zero];
    static readonly Vector2[] X2Samples =
    [
        new(-0.25f, -0.25f),
        new(0.25f, 0.25f),
    ];
    static readonly Vector2[] X4Samples =
    [
        new(-0.375f, -0.125f),
        new(0.125f, -0.375f),
        new(0.375f, 0.125f),
        new(-0.125f, 0.375f),
    ];

    public static ReadOnlySpan<Vector2> GetOffsets(SsaaMode mode) => mode switch
    {
        SsaaMode.X2 => X2Samples,
        SsaaMode.X4 => X4Samples,
        _ => OffSamples,
    };

    public static string ShortLabel(SsaaMode mode) => mode switch
    {
        SsaaMode.X2 => "2xSSAA",
        SsaaMode.X4 => "4xSSAA",
        _ => "SSAA Off",
    };
}
