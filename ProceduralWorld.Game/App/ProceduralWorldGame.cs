using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Planet;
using ProceduralWorld.Features.Quadtree;
using ProceduralWorld.Features.Ui;
using Rayforge;
using Raylib_cs;

namespace ProceduralWorld.App;

/// <summary>
/// Portable Rayforge game entry point wiring the Camera, Planet SDF / Quadcube,
/// and UI vertical slices. Runs identically on Desktop and Blazor WebAssembly hosts.
/// </summary>
public sealed class ProceduralWorldGame : GameBase
{
    readonly CameraFeature _camera = new();
    readonly PlanetFeature _planet = new();
    readonly QuadtreeFeature _quadtree = new();
    readonly ControlsOverlay _controlsOverlay = new();
    readonly ParameterSidebar _parameterSidebar = new();

    protected override void OnInitialize()
    {
        _planet.Load(Context.IsBrowser);
        _quadtree.Load(Context.IsBrowser);
        Context.Log.Info(
            $"ProceduralWorld ready (browser={Context.IsBrowser}, sdf={_planet.IsAvailable}, quadtree={_quadtree.IsAvailable})");
    }

    public override void Update(float deltaTime)
    {
        if (Raylib.IsKeyPressed(KeyboardKey.Escape))
        {
            Context.Runtime.RequestQuit();
            return;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.F))
        {
            Context.Runtime.ToggleFullscreen();
        }

        float dt = Math.Clamp(deltaTime, 1f / 240f, 0.05f);
        int width = Raylib.GetScreenWidth();
        int height = Raylib.GetScreenHeight();

        _controlsOverlay.HandleKeys();
        bool sidebarChanged = _parameterSidebar.Update(width, height, _planet, _quadtree, _camera);
        if (sidebarChanged)
            _camera.Touch();

        _camera.Update(
            dt,
            width,
            height,
            _planet.EstimateDistance,
            _planet.EstimateSurfaceAltitude,
            blockPointer: _parameterSidebar.CapturesPointer);
        if (_planet.HandleKeys(dt))
            _camera.Touch();
        if (_quadtree.HandleKeys())
            _camera.Touch();

        float deltaAngle = _planet.UpdateTime(dt);
        _camera.ApplyPlanetRotation(deltaAngle);
        _camera.UpdateTracking(_planet.GetSunDirection(), _planet.GetMoonPosition());
    }

    public override void Draw()
    {
        int width = Raylib.GetScreenWidth();
        int height = Raylib.GetScreenHeight();

        Raylib.BeginDrawing();
        Raylib.ClearBackground(new Color(8, 10, 18, 255));

        if (_quadtree.Mode == PlanetRenderMode.Quadtree)
            _quadtree.DrawCanvas(width, height, _camera.ActivePose, _planet.State);
        else
            _planet.DrawCanvas(width, height, _camera.ActivePose, _camera.IsInteracting);

        bool quadMode = _quadtree.Mode == PlanetRenderMode.Quadtree;
        _planet.DrawHud(_camera, quadMode);
        if (quadMode)
            _quadtree.DrawHudOverlay(_planet.ShowFullHud ? 70 : 38);

        _parameterSidebar.Draw(width, height, _planet, _quadtree, _camera);
        _controlsOverlay.Draw(width, height);

        Raylib.EndDrawing();
    }

    public override void Dispose()
    {
        _quadtree.Dispose();
        _planet.Dispose();
    }
}
