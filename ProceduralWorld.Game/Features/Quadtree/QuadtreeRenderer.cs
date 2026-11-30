using System.Diagnostics;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Planet;
using ProceduralWorld.Features.Rendering;
using Raylib_cs;

namespace ProceduralWorld.Features.Quadtree;

/// <summary>
/// Rasterizes a quadcube planet with CPU quadtree LOD:
/// Pass 1 renders the space background, Sun, and physically-based Rayleigh + Mie
/// atmospheric sky / limb halo; Pass 2 rasterizes cached quadcube leaf meshes with
/// matching sun transmittance and aerial perspective (or debug wireframe).
/// </summary>
public sealed class QuadtreeRenderer : IDisposable
{
    readonly PaletteLut _paletteLut = new();
    readonly QuadtreeLod _lod = new();
    readonly Dictionary<long, Mesh> _meshCache = new();
    readonly HashSet<long> _usedThisFrame = new();
    readonly List<QuadPatchId> _leaves = new(512);
    readonly Stopwatch _frameWatch = new();

    Shader _shader;
    bool _shaderLoaded;
    Material _material;
    bool _materialLoaded;

    Shader _atmoShader;
    bool _atmoShaderLoaded;

    // Mesh shader uniform locations
    int _sunDirLoc, _camPosLoc, _seedLoc, _rotationLoc, _planetRadLoc, _seaLevelLoc, _boundRadLoc, _glowLoc;
    int _roughLoc, _metalLoc, _headlampLoc, _paletteIdxLoc, _wireLoc, _paletteLutLoc;

    // Sky / atmosphere backdrop shader uniform locations
    int _atmoResLoc, _atmoCamPosLoc, _atmoCamFwdLoc, _atmoCamRightLoc, _atmoCamUpLoc, _atmoTanFovLoc;
    int _atmoSunDirLoc, _atmoPlanetRadLoc, _atmoSeaLevelLoc, _atmoBoundRadLoc, _atmoGlowLoc, _atmoPaletteIdxLoc;

    PlanetParams _cachedPlanetParams;
    QuadtreeParams _cachedQtParams;
    bool _hasCacheKey;
    bool _disposed;

    public bool IsAvailable { get; private set; }
    public int LeafCount { get; private set; }
    public int MeshCacheCount => _meshCache.Count;
    public bool HasFrameTime { get; private set; }
    public double LastFrameMs { get; private set; }
    public double LastBuildMs { get; private set; }

    public void Load(bool isBrowser)
    {
        if (_disposed || IsAvailable)
            return;

        _shader = isBrowser
            ? ShaderLoader.LoadWebEs100("Shaders.quadtree_es100.vert", "Shaders.quadtree_es100.frag")
            : ShaderLoader.LoadDesktop330("Shaders.quadtree.vert", "Shaders.quadtree.frag");

        if (_shader.Id == 0)
        {
            Console.Error.WriteLine("Quadtree planet shader failed to compile.");
            return;
        }

        _shaderLoaded = true;
        _sunDirLoc = Raylib.GetShaderLocation(_shader, "sunDir");
        _camPosLoc = Raylib.GetShaderLocation(_shader, "camPos");
        _seedLoc = Raylib.GetShaderLocation(_shader, "seed");
        _rotationLoc = Raylib.GetShaderLocation(_shader, "planetRotation");
        _planetRadLoc = Raylib.GetShaderLocation(_shader, "planetRadius");
        _seaLevelLoc = Raylib.GetShaderLocation(_shader, "seaLevel");
        _boundRadLoc = Raylib.GetShaderLocation(_shader, "boundingRadius");
        _glowLoc = Raylib.GetShaderLocation(_shader, "glowStrength");
        _roughLoc = Raylib.GetShaderLocation(_shader, "roughness");
        _metalLoc = Raylib.GetShaderLocation(_shader, "metallic");
        _headlampLoc = Raylib.GetShaderLocation(_shader, "headlamp");
        _paletteIdxLoc = Raylib.GetShaderLocation(_shader, "paletteIndex");
        _wireLoc = Raylib.GetShaderLocation(_shader, "wireframeMode");
        _paletteLutLoc = Raylib.GetShaderLocation(_shader, "paletteLut");

        _atmoShader = isBrowser
            ? ShaderLoader.LoadWebEs100("Shaders.sdf_es100.vert", "Shaders.quadtree_atmo_es100.frag")
            : ShaderLoader.LoadDesktop330("Shaders.sdf.vert", "Shaders.quadtree_atmo.frag");

        if (_atmoShader.Id != 0)
        {
            _atmoShaderLoaded = true;
            _atmoResLoc = Raylib.GetShaderLocation(_atmoShader, "resolution");
            _atmoCamPosLoc = Raylib.GetShaderLocation(_atmoShader, "camPos");
            _atmoCamFwdLoc = Raylib.GetShaderLocation(_atmoShader, "camForward");
            _atmoCamRightLoc = Raylib.GetShaderLocation(_atmoShader, "camRight");
            _atmoCamUpLoc = Raylib.GetShaderLocation(_atmoShader, "camUp");
            _atmoTanFovLoc = Raylib.GetShaderLocation(_atmoShader, "tanHalfFov");
            _atmoSunDirLoc = Raylib.GetShaderLocation(_atmoShader, "sunDir");
            _atmoPlanetRadLoc = Raylib.GetShaderLocation(_atmoShader, "planetRadius");
            _atmoSeaLevelLoc = Raylib.GetShaderLocation(_atmoShader, "seaLevel");
            _atmoBoundRadLoc = Raylib.GetShaderLocation(_atmoShader, "boundingRadius");
            _atmoGlowLoc = Raylib.GetShaderLocation(_atmoShader, "glowStrength");
            _atmoPaletteIdxLoc = Raylib.GetShaderLocation(_atmoShader, "paletteIndex");
        }

        _paletteLut.Load();
        _material = Raylib.LoadMaterialDefault();
        _material.Shader = _shader;
        _materialLoaded = true;

        if (_paletteLut.IsLoaded)
            Raylib.SetShaderValueTexture(_shader, _paletteLutLoc, _paletteLut.Texture);

        IsAvailable = true;
    }

    public void InvalidateCache()
    {
        foreach (Mesh mesh in _meshCache.Values)
            Raylib.UnloadMesh(mesh);
        _meshCache.Clear();
        _hasCacheKey = false;
    }

    public void Draw(int width, int height, CameraPose camera, in PlanetParams planet, in QuadtreeParams qt)
    {
        if (!IsAvailable || _disposed)
            return;

        QuadtreeParams q = qt.Clamp();
        if (_hasCacheKey && (!PlanetParamsMatch(_cachedPlanetParams, planet) || !QtParamsMatch(_cachedQtParams, q)))
            InvalidateCache();

        _cachedPlanetParams = planet;
        _cachedQtParams = q;
        _hasCacheKey = true;

        _frameWatch.Restart();
        double buildStart = _frameWatch.Elapsed.TotalMilliseconds;

        _lod.CollectLeaves(camera, planet, q, width, height, _leaves);
        LeafCount = _leaves.Count;

        _usedThisFrame.Clear();
        foreach (QuadPatchId leaf in _leaves)
        {
            long key = leaf.CacheKey;
            _usedThisFrame.Add(key);
            if (!_meshCache.ContainsKey(key))
                _meshCache[key] = QuadtreeMeshBuilder.Build(leaf, planet, q);
        }

        // Evict unused meshes (keep slack to reduce thrash while orbiting)
        if (_meshCache.Count > q.MaxLeaves + 128)
        {
            List<long>? toRemove = null;
            foreach (long key in _meshCache.Keys)
            {
                if (_usedThisFrame.Contains(key))
                    continue;
                toRemove ??= new List<long>();
                toRemove.Add(key);
            }

            if (toRemove is not null)
            {
                foreach (long key in toRemove)
                {
                    if (_meshCache.Remove(key, out Mesh mesh))
                        Raylib.UnloadMesh(mesh);
                }
            }
        }

        LastBuildMs = _frameWatch.Elapsed.TotalMilliseconds - buildStart;

        camera.GetBasis(out Vector3 camPos, out Vector3 forward, out Vector3 right, out Vector3 up);
        Vector3 sunDir = PlanetMath.ComputeSunDirection(planet);

        // Pass 1: Space background + Sun + physically-based Rayleigh/Mie atmospheric sky & limb
        if (!q.Wireframe && _atmoShaderLoaded)
        {
            int renderW = Raylib.GetRenderWidth();
            int renderH = Raylib.GetRenderHeight();
            float tanHalfFov = MathF.Tan(camera.FovDegrees * 0.5f * (MathF.PI / 180f));

            Raylib.SetShaderValue(_atmoShader, _atmoResLoc, new Vector2(renderW, renderH), ShaderUniformDataType.Vec2);
            Raylib.SetShaderValue(_atmoShader, _atmoCamPosLoc, camPos, ShaderUniformDataType.Vec3);
            Raylib.SetShaderValue(_atmoShader, _atmoCamFwdLoc, forward, ShaderUniformDataType.Vec3);
            Raylib.SetShaderValue(_atmoShader, _atmoCamRightLoc, right, ShaderUniformDataType.Vec3);
            Raylib.SetShaderValue(_atmoShader, _atmoCamUpLoc, up, ShaderUniformDataType.Vec3);
            Raylib.SetShaderValue(_atmoShader, _atmoTanFovLoc, tanHalfFov, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_atmoShader, _atmoSunDirLoc, sunDir, ShaderUniformDataType.Vec3);
            Raylib.SetShaderValue(_atmoShader, _atmoPlanetRadLoc, planet.Radius, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_atmoShader, _atmoSeaLevelLoc, planet.SeaLevel, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_atmoShader, _atmoBoundRadLoc, planet.BoundingRadius, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_atmoShader, _atmoGlowLoc, planet.GlowStrength, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(_atmoShader, _atmoPaletteIdxLoc, planet.PaletteIndex, ShaderUniformDataType.Int);

            Rlgl.DisableDepthTest();
            Rlgl.DisableDepthMask();
            Raylib.BeginShaderMode(_atmoShader);
            Raylib.DrawRectangle(0, 0, width, height, Color.White);
            Raylib.EndShaderMode();
            Rlgl.EnableDepthMask();
            Rlgl.EnableDepthTest();
        }

        // Pass 2: Rasterized quadcube planet mesh
        var camera3d = new Camera3D
        {
            Position = camPos,
            Target = camPos + forward,
            Up = up,
            FovY = camera.FovDegrees,
            Projection = CameraProjection.Perspective,
        };

        float camDist = MathF.Max(1f, camPos.Length());
        float alt = MathF.Max(0.05f, PlanetMath.EstimateSurfaceAltitude(camPos, planet));
        float near = Math.Clamp(MathF.Min(alt * 0.2f, camDist * 0.01f), 0.02f, 200.0f);
        float far = MathF.Max(camDist + planet.BoundingRadius * 4.0f, near * 1000.0f);
        Rlgl.SetClipPlanes(near, far);

        int wire = q.Wireframe ? 1 : 0;
        int headlamp = planet.Headlamp ? 1 : 0;

        Raylib.SetShaderValue(_shader, _sunDirLoc, sunDir, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _camPosLoc, camPos, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(_shader, _seedLoc, planet.Seed, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _rotationLoc, planet.RotationAngle, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _planetRadLoc, planet.Radius, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _seaLevelLoc, planet.SeaLevel, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _boundRadLoc, planet.BoundingRadius, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _glowLoc, planet.GlowStrength, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _roughLoc, planet.Roughness, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _metalLoc, planet.Metallic, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(_shader, _headlampLoc, headlamp, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _paletteIdxLoc, planet.PaletteIndex, ShaderUniformDataType.Int);
        Raylib.SetShaderValue(_shader, _wireLoc, wire, ShaderUniformDataType.Int);
        if (_paletteLut.IsLoaded)
            Raylib.SetShaderValueTexture(_shader, _paletteLutLoc, _paletteLut.Texture);

        Matrix4x4 model = Matrix4x4.CreateRotationY(planet.RotationAngle);

        Raylib.BeginMode3D(camera3d);
        Rlgl.EnableBackfaceCulling();
        if (q.Wireframe)
            Rlgl.EnableWireMode();

        foreach (QuadPatchId leaf in _leaves)
        {
            if (_meshCache.TryGetValue(leaf.CacheKey, out Mesh mesh))
                Raylib.DrawMesh(mesh, _material, model);
        }

        if (q.Wireframe)
            Rlgl.DisableWireMode();
        Raylib.EndMode3D();

        _frameWatch.Stop();
        LastFrameMs = _frameWatch.Elapsed.TotalMilliseconds;
        HasFrameTime = true;
    }

    static bool PlanetParamsMatch(in PlanetParams a, in PlanetParams b) =>
        a.Seed == b.Seed
        && a.Radius == b.Radius
        && a.NoiseType == b.NoiseType
        && a.Frequency == b.Frequency
        && a.Octaves == b.Octaves
        && a.Lacunarity == b.Lacunarity
        && a.Gain == b.Gain
        && a.Amplitude == b.Amplitude
        && a.SeaLevel == b.SeaLevel
        && a.PaletteIndex == b.PaletteIndex;

    static bool QtParamsMatch(in QuadtreeParams a, in QuadtreeParams b) =>
        a.PatchResolution == b.PatchResolution
        && MathF.Abs(a.SkirtDepthKm - b.SkirtDepthKm) < 1e-4f;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        InvalidateCache();
        if (_materialLoaded)
        {
            _material.Shader = default;
            Raylib.UnloadMaterial(_material);
            _materialLoaded = false;
        }
        if (_shaderLoaded && _shader.Id != 0)
        {
            Raylib.UnloadShader(_shader);
            _shaderLoaded = false;
        }
        if (_atmoShaderLoaded && _atmoShader.Id != 0)
        {
            Raylib.UnloadShader(_atmoShader);
            _atmoShaderLoaded = false;
        }
        _paletteLut.Dispose();
        IsAvailable = false;
    }
}
