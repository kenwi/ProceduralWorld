namespace ProceduralWorld.Features.Quadtree;

/// <summary>
/// Identifies a leaf patch on one cube face of the quadcube.
/// Level 0 covers the whole face; level L subdivides into 2^L x 2^L patches.
/// </summary>
public readonly record struct QuadPatchId(CubeFace Face, int Level, int X, int Y)
{
    public float Size => 2.0f / (1 << Level);

    public float U0 => -1.0f + X * Size;

    public float V0 => -1.0f + Y * Size;

    public long CacheKey =>
        ((long)Face << 48) | ((long)Level << 40) | ((long)X << 20) | (uint)Y;
}
