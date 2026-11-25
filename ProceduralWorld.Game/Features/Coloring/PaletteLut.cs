using Raylib_cs;

namespace ProceduralWorld.Features.Coloring;

/// <summary>
/// Uploads all planetary biome palettes into a 256 x Palette.Count RGBA8 texture LUT.
/// </summary>
public sealed class PaletteLut : IDisposable
{
    public const int LutWidth = 256;

    Texture2D _texture;
    bool _loaded;
    bool _disposed;

    public Texture2D Texture => _texture;
    public bool IsLoaded => _loaded;

    public unsafe void Load()
    {
        if (_disposed || _loaded) return;

        int width = LutWidth;
        int height = Palette.Count;
        byte[] pixels = new byte[width * height * 4];

        for (int row = 0; row < height; row++)
        {
            for (int x = 0; x < width; x++)
            {
                float t = x / (float)(width - 1);
                Color c = Palette.Sample(row, t);
                int idx = (row * width + x) * 4;
                pixels[idx] = c.R;
                pixels[idx + 1] = c.G;
                pixels[idx + 2] = c.B;
                pixels[idx + 3] = 255;
            }
        }

        fixed (byte* ptr = pixels)
        {
            var img = new Image
            {
                Data = ptr,
                Width = width,
                Height = height,
                Mipmaps = 1,
                Format = PixelFormat.UncompressedR8G8B8A8,
            };
            _texture = Raylib.LoadTextureFromImage(img);
        }

        Raylib.SetTextureFilter(_texture, TextureFilter.Bilinear);
        Raylib.SetTextureWrap(_texture, TextureWrap.Clamp);
        _loaded = _texture.Id != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_loaded && _texture.Id != 0)
            Raylib.UnloadTexture(_texture);
        _loaded = false;
    }
}
