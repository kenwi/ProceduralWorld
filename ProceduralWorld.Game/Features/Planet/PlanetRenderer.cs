using System.Diagnostics;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Rendering;
using Raylib_cs;

namespace ProceduralWorld.Features.Planet;

/// <summary>
/// GPU SDF raymarch renderer ported from mandelbrot's MandelbulbRenderer:
/// supports half-res interactive previews, tiled final frames, idle frame caching,
/// and 2x/4x RGSS SSAA + DoF accumulation.
/// </summary>
public sealed class PlanetRenderer : IDisposable
{
    const int TileSize = 256;
    const double TileFrameBudgetMs = 12.0;

    readonly record struct CacheKey(
        int Width,
        int Height,
        CameraPose Camera,
        PlanetParams Params,
        bool FinalQuality,
        SsaaMode Ssaa);

    readonly PaletteLut _paletteLut = new();
    readonly Stopwatch _frameWatch = new();

    Shader _shader;
    bool _shaderLoaded;
    int _resLoc, _subpixelLoc, _lensJitterLoc, _dofApertureLoc, _dofFocusLoc;
    int _camPosLoc, _camFwdLoc, _camRightLoc, _camUpLoc, _tanFovLoc;
    int _seedLoc, _radiusLoc, _rotationLoc, _noiseTypeLoc, _freqLoc, _octavesLoc, _lacunarityLoc, _gainLoc;
    int _ampLoc, _seaLevelLoc, _boundLoc, _qualityLoc, _finalLoc;
    int _lightAzLoc, _lightElLoc, _shadowLoc, _headlampLoc, _aoLoc, _fogLoc;
    int _roughLoc, _metalLoc, _glowLoc, _cloudsLoc, _cloudCovLoc, _moonPosLoc, _moonRadLoc, _paletteLutLoc, _paletteIdxLoc;

    Shader _resolveShader;
    bool _resolveLoaded;
    int _resolveInvSampleCountLoc;

    RenderTexture2D _target;
    bool _hasTarget;
    int _targetW;
    int _targetH;

    RenderTexture2D _ssaaAccum;
    bool _hasSsaaAccum;
    int _ssaaW;
    int _ssaaH;

    CacheKey? _cachedKey;
    int _nextTile;
    int _totalTiles = 1;
    int _nextSample;
    int _totalSamples = 1;
    int _completedSamples;
    bool _dofActivePass;
    float _resolvedFocusDist = 2.4f;
    bool _complete = true;
    double _accumRenderMs;
    bool _disposed;

    public bool IsAvailable { get; private set; }
    public bool HasImage { get; private set; }
    public bool IsRenderingTiles => !_complete;
    public int CompletedSsaaSamples => _completedSamples;
    public int TotalSsaaSamples => _totalSamples;
    public bool IsDofPass => _dofActivePass;
    public float ResolvedFocusDistance => _resolvedFocusDist;
    public bool HasFrameTime { get; private set; }
    public double LastFrameMs { get; private set; }

    public void Load(bool isBrowser)
    {
        if (_disposed || IsAvailable) return;

        _shader = isBrowser
            ? ShaderLoader.LoadWebEs100("Shaders.sdf_es100.vert", "Shaders.planet_es100.frag")
            : ShaderLoader.LoadDesktop330("Shaders.sdf.vert", "Shaders.planet.frag");

        if (_shader.Id == 0)
        {
            Console.Error.WriteLine("Planet SDF shader failed to compile.");
            return;
        }

        _shaderLoaded = true;
        _resLoc = Raylib.GetShaderLocation(_shader, "resolution");
        _subpixelLoc = Raylib.GetShaderLocation(_shader, "subpixelOffset");
        _lensJitterLoc = Raylib.GetShaderLocation(_shader, "lensJitter");
        _dofApertureLoc = Raylib.GetShaderLocation(_shader, "dofAperture");
        _dofFocusLoc = Raylib.GetShaderLocation(_shader, "dofFocusDist");
        _camPosLoc = Raylib.GetShaderLocation(_shader, "camPos");
        _camFwdLoc = Raylib.GetShaderLocation(_shader, "camForward");
        _camRightLoc = Raylib.GetShaderLocation(_shader, "camRight");
        _camUpLoc = Raylib.GetShaderLocation(_shader, "camUp");
        _tanFovLoc = Raylib.GetShaderLocation(_shader, "tanHalfFov");
        _seedLoc = Raylib.GetShaderLocation(_shader, "planetSeed");
        _radiusLoc = Raylib.GetShaderLocation(_shader, "planetRadius");
        _rotationLoc = Raylib.GetShaderLocation(_shader, "planetRotation");
        _noiseTypeLoc = Raylib.GetShaderLocation(_shader, "noiseType");
        _freqLoc = Raylib.GetShaderLocation(_shader, "noiseFrequency");
        _octavesLoc = Raylib.GetShaderLocation(_shader, "noiseOctaves");
        _lacunarityLoc = Raylib.GetShaderLocation(_shader, "noiseLacunarity");
        _gainLoc = Raylib.GetShaderLocation(_shader, "noiseGain");
        _ampLoc = Raylib.GetShaderLocation(_shader, "terrainAmplitude");
        _seaLevelLoc = Raylib.GetShaderLocation(_shader, "seaLevel");
        _boundLoc = Raylib.GetShaderLocation(_shader, "boundingRadius");
        _qualityLoc = Raylib.GetShaderLocation(_shader, "qualityTier");
        _finalLoc = Raylib.GetShaderLocation(_shader, "finalQuality");
        _lightAzLoc = Raylib.GetShaderLocation(_shader, "lightAzimuth");
        _lightElLoc = Raylib.GetShaderLocation(_shader, "lightElevation");
        _shadowLoc = Raylib.GetShaderLocation(_shader, "softShadows");
        _headlampLoc = Raylib.GetShaderLocation(_shader, "headlamp");
        _aoLoc = Raylib.GetShaderLocation(_shader, "aoStrength");
        _fogLoc = Raylib.GetShaderLocation(_shader, "fogDensity");
        _roughLoc = Raylib.GetShaderLocation(_shader, "roughness");
        _metalLoc = Raylib.GetShaderLocation(_shader, "metallic");
        _glowLoc = Raylib.GetShaderLocation(_shader, "glowStrength");
        _cloudsLoc = Raylib.GetShaderLocation(_shader, "cloudsEnabled");
        _cloudCovLoc = Raylib.GetShaderLocation(_shader, "cloudCoverage");
        _moonPosLoc = Raylib.GetShaderLocation(_shader, "moonPos");
        _moonRadLoc = Raylib.GetShaderLocation(_shader, "moonRadius");
        _paletteLutLoc = Raylib.GetShaderLocation(_shader, "paletteLut");
        _paletteIdxLoc = Raylib.GetShaderLocation(_shader, "paletteIndex");

        _resolveShader = isBrowser
            ? ShaderLoader.LoadWebEs100("Shaders.sdf_es100.vert", "Shaders.ssaa_resolve_es100.frag")
            : ShaderLoader.LoadDesktop330("Shaders.sdf.vert", "Shaders.ssaa_resolve.frag");

        if (_resolveShader.Id != 0)
        {
            _resolveLoaded = true;
            _resolveInvSampleCountLoc = Raylib.GetShaderLocation(_resolveShader, "invSampleCount");
        }

        _paletteLut.Load();
        IsAvailable = true;
    }

    public void Draw(
        int width,
        int height,
        CameraPose camera,
        in PlanetParams parameters,
        bool finalQuality,
        SsaaMode ssaa,
        bool allowTiling = true)
    {
        if (!IsAvailable || width <= 0 || height <= 0)
            return;

        int renderW = finalQuality ? width : Math.Max(1, width / 2);
        int renderH = finalQuality ? height : Math.Max(1, height / 2);
        EnsureTarget(renderW, renderH);

        var key = new CacheKey(width, height, camera, parameters, finalQuality, ssaa);
        if (_cachedKey != key)
        {
            _cachedKey = key;
            _nextTile = 0;
            _nextSample = 0;
            _completedSamples = 0;
            _accumRenderMs = 0.0;
            _complete = false;

            int tilesX = (renderW + TileSize - 1) / TileSize;
            int tilesY = (renderH + TileSize - 1) / TileSize;
            _totalTiles = (finalQuality && allowTiling) ? Math.Max(1, tilesX * tilesY) : 1;

            bool useDof = finalQuality && parameters.DofEnabled && _resolveLoaded;
            _dofActivePass = useDof;
            _resolvedFocusDist = parameters.DofAutoFocus
                ? PlanetMath.RaycastCenterDistance(camera, parameters)
                : parameters.DofFocusDistance;

            int ssaaSamples = finalQuality ? SsaaPattern.GetOffsets(ssaa).Length : 1;
            _totalSamples = useDof ? Math.Max(4, ssaaSamples * 2) : ssaaSamples;

            if (_totalSamples > 1 && _resolveLoaded)
            {
                EnsureSsaaAccum(renderW, renderH);
                Raylib.BeginTextureMode(_ssaaAccum);
                Raylib.ClearBackground(new Color(0, 0, 0, 255));
                Raylib.EndTextureMode();
            }
        }

        if (!_complete)
            RenderStep(renderW, renderH, camera, parameters, finalQuality, ssaa);

        if (HasImage)
        {
            var src = new Rectangle(0, 0, _target.Texture.Width, -_target.Texture.Height);
            var dst = new Rectangle(0, 0, width, height);
            Raylib.DrawTexturePro(_target.Texture, src, dst, Vector2.Zero, 0f, Color.White);
        }
    }

    void RenderStep(
        int renderW,
        int renderH,
        CameraPose camera,
        in PlanetParams p,
        bool finalQuality,
        SsaaMode ssaa)
    {
        _frameWatch.Restart();
        UploadUniforms(renderW, renderH, camera, p, finalQuality);

        bool accumulate = _totalSamples > 1 && _resolveLoaded && _hasSsaaAccum;
        ReadOnlySpan<Vector2> ssaaOffsets = SsaaPattern.GetOffsets(ssaa);
        int tilesX = (renderW + TileSize - 1) / TileSize;

        while (!_complete)
        {
            Vector2 subpixel = ssaaOffsets[_nextSample % ssaaOffsets.Length];
            Vector2 lensJitter = _dofActivePass ? ComputeDiskSample(_nextSample, _totalSamples) : Vector2.Zero;
            float dofAperture = _dofActivePass ? p.DofAperture : 0f;

            Raylib.SetShaderValue(_shader, _subpixelLoc, subpixel, ShaderUniformDataType.Vec2);
            Raylib.SetShaderValue(_shader, _lensJitterLoc, lensJitter, ShaderUniformDataType.Vec2);
            Raylib.SetShaderValue(_shader, _dofApertureLoc, dofAperture, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_shader, _dofFocusLoc, _resolvedFocusDist, ShaderUniformDataType.Float);

            RenderTexture2D dst = accumulate ? _ssaaAccum : _target;
            Raylib.BeginTextureMode(dst);
            if (accumulate)
                Raylib.BeginBlendMode(BlendMode.Additive);

            Raylib.BeginShaderMode(_shader);
            if (_paletteLut.IsLoaded && _paletteLutLoc >= 0)
                Raylib.SetShaderValueTexture(_shader, _paletteLutLoc, _paletteLut.Texture);

            if (!finalQuality || _totalTiles <= 1)
            {
                Raylib.DrawRectangle(0, 0, renderW, renderH, Color.White);
                _nextTile = _totalTiles;
            }
            else
            {
                int tx = _nextTile % tilesX;
                int ty = _nextTile / tilesX;
                int x = tx * TileSize;
                int y = ty * TileSize;
                int w = Math.Min(TileSize, renderW - x);
                int h = Math.Min(TileSize, renderH - y);
                Raylib.DrawRectangle(x, y, w, h, Color.White);
                _nextTile++;
            }

            Raylib.EndShaderMode();
            if (accumulate)
                Raylib.EndBlendMode();
            Raylib.EndTextureMode();

            if (!accumulate)
                HasImage = true;

            if (_nextTile >= _totalTiles)
            {
                _nextTile = 0;
                _nextSample++;
                _completedSamples = _nextSample;

                if (accumulate)
                {
                    ResolveAccumulation(renderW, renderH, _completedSamples);
                    HasImage = true;
                }

                if (_nextSample >= _totalSamples)
                {
                    _complete = true;
                    _accumRenderMs += _frameWatch.Elapsed.TotalMilliseconds;
                    LastFrameMs = _accumRenderMs;
                    HasFrameTime = true;
                    break;
                }
            }

            if (finalQuality && _frameWatch.Elapsed.TotalMilliseconds >= TileFrameBudgetMs)
            {
                _accumRenderMs += _frameWatch.Elapsed.TotalMilliseconds;
                break;
            }
        }
    }

    void ResolveAccumulation(int width, int height, int sampleCount)
    {
        float inv = 1f / Math.Max(1, sampleCount);
        Raylib.BeginTextureMode(_target);
        Raylib.BeginShaderMode(_resolveShader);
        Raylib.SetShaderValue(_resolveShader, _resolveInvSampleCountLoc, inv, ShaderUniformDataType.Float);
        var src = new Rectangle(0, 0, _ssaaAccum.Texture.Width, -_ssaaAccum.Texture.Height);
        var dst = new Rectangle(0, 0, width, height);
        Raylib.DrawTexturePro(_ssaaAccum.Texture, src, dst, Vector2.Zero, 0f, Color.White);
        Raylib.EndShaderMode();
        Raylib.EndTextureMode();
    }

    void UploadUniforms(int renderW, int renderH, CameraPose camera, in PlanetParams p, bool finalQuality)
    {
        camera.GetBasis(out Vector3 pos, out Vector3 fwd, out Vector3 right, out Vector3 up);
        float tanHalfFov = MathF.Tan(camera.FovDegrees * 0.5f * (MathF.PI / 180f));

        Raylib.SetShaderValue(_shader, _resLoc, new Vector2(renderW, renderH), ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(_shader, _camPosLoc, pos, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _camFwdLoc, fwd, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _camRightLoc, right, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _camUpLoc, up, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _tanFovLoc, tanHalfFov, ShaderUniformDataType.Float);

        Raylib.SetShaderValue(_shader, _seedLoc, p.Seed, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _radiusLoc, p.Radius, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _rotationLoc, p.RotationAngle, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _noiseTypeLoc, (int)p.NoiseType, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _freqLoc, p.Frequency, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _octavesLoc, p.Octaves, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _lacunarityLoc, p.Lacunarity, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _gainLoc, p.Gain, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _ampLoc, p.Amplitude, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _seaLevelLoc, p.SeaLevel, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _boundLoc, p.BoundingRadius, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _qualityLoc, (int)p.Quality, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _finalLoc, finalQuality ? 1 : 0, ShaderUniformDataType.Int);

        Raylib.SetShaderValue(_shader, _lightAzLoc, p.LightAzimuth, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _lightElLoc, p.LightElevation, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _shadowLoc, p.SoftShadows ? 1 : 0, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _headlampLoc, p.Headlamp ? 1 : 0, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _aoLoc, p.AoStrength, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _fogLoc, p.FogDensity, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _roughLoc, p.Roughness, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _metalLoc, p.Metallic, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _glowLoc, p.GlowStrength, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _cloudsLoc, p.CloudsEnabled ? 1 : 0, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _cloudCovLoc, p.CloudCoverage, ShaderUniformDataType.Float);

        // Compute 1:1 orbiting Moon position in an ecliptic plane passing through sunDir
        // so it can produce exact total solar eclipses and lunar eclipses as time advances.
        float moonRadius = p.PaletteIndex == Palette.MoonIndex ? 0.0f : PlanetParams.MoonRadiusKm;
        Vector3 moonPos = ComputeMoonPosition(p);
        Raylib.SetShaderValue(_shader, _moonPosLoc, moonPos, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _moonRadLoc, moonRadius, ShaderUniformDataType.Float);

        Raylib.SetShaderValue(_shader, _paletteIdxLoc, p.PaletteIndex, ShaderUniformDataType.Int);
    }

    static Vector3 ComputeMoonPosition(in PlanetParams p)
    {
        float elRad = p.LightElevation * (MathF.PI / 180f);
        var sunDir = Vector3.Normalize(new Vector3(
            MathF.Cos(elRad) * MathF.Cos(p.LightAzimuth),
            MathF.Sin(elRad),
            MathF.Cos(elRad) * MathF.Sin(p.LightAzimuth)));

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

    static Vector2 ComputeDiskSample(int index, int total)
    {
        float r = MathF.Sqrt((index + 0.5f) / Math.Max(1, total));
        float theta = index * 2.39996323f; // golden angle
        return new Vector2(MathF.Cos(theta) * r, MathF.Sin(theta) * r);
    }

    void EnsureTarget(int width, int height)
    {
        if (_hasTarget && _targetW == width && _targetH == height)
            return;

        if (_hasTarget)
            Raylib.UnloadRenderTexture(_target);

        _target = Raylib.LoadRenderTexture(width, height);
        Raylib.SetTextureFilter(_target.Texture, TextureFilter.Bilinear);
        if (_target.Id != 0)
        {
            Raylib.BeginTextureMode(_target);
            Raylib.ClearBackground(new Color(8, 10, 18, 255));
            Raylib.EndTextureMode();
        }
        _targetW = width;
        _targetH = height;
        _hasTarget = _target.Id != 0;
        HasImage = false;
    }

    void EnsureSsaaAccum(int width, int height)
    {
        if (_hasSsaaAccum && _ssaaW == width && _ssaaH == height)
            return;

        if (_hasSsaaAccum)
            Raylib.UnloadRenderTexture(_ssaaAccum);

        _ssaaAccum = Raylib.LoadRenderTexture(width, height);
        Raylib.SetTextureFilter(_ssaaAccum.Texture, TextureFilter.Bilinear);
        _ssaaW = width;
        _ssaaH = height;
        _hasSsaaAccum = _ssaaAccum.Id != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hasTarget) Raylib.UnloadRenderTexture(_target);
        if (_hasSsaaAccum) Raylib.UnloadRenderTexture(_ssaaAccum);
        if (_shaderLoaded) Raylib.UnloadShader(_shader);
        if (_resolveLoaded) Raylib.UnloadShader(_resolveShader);
        _paletteLut.Dispose();
    }
}
