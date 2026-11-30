namespace ProceduralWorld.Features.Quadtree;

/// <summary>
/// Tunable quadcube / quadtree LOD parameters for the rasterized planet path.
/// </summary>
public readonly record struct QuadtreeParams(
    int MaxDepth,
    float LodFactor,
    int PatchResolution,
    float SkirtDepthKm,
    bool Wireframe,
    int MaxLeaves)
{
    public const int MaxAllowedDepth = 16;

    public static QuadtreeParams Default => new(
        MaxDepth: 15,
        LodFactor: 56.0f,
        PatchResolution: 16,
        SkirtDepthKm: 2.5f,
        Wireframe: false,
        MaxLeaves: 2048);

    public QuadtreeParams Clamp()
    {
        return this with
        {
            MaxDepth = Math.Clamp(MaxDepth, 0, MaxAllowedDepth),
            LodFactor = Math.Clamp(LodFactor, 8.0f, 128.0f),
            PatchResolution = Math.Clamp(PatchResolution, 4, 32),
            SkirtDepthKm = Math.Clamp(SkirtDepthKm, 0.0f, 50.0f),
            MaxLeaves = Math.Clamp(MaxLeaves, 64, 4096),
        };
    }
}
