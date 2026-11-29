using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Planet;
using ProceduralWorld.Features.Ui;
using Rayforge;
using Raylib_cs;

namespace ProceduralWorld.App;

/// <summary>
/// Portable Rayforge game entry point wiring the Camera, Planet SDF, and UI vertical slices.
/// Runs identically on Desktop and Blazor WebAssembly hosts.
/// </summary>
public sealed class ProceduralWorldGame : GameBase
{
    readonly CameraFeature _camera = new();
    readonly PlanetFeature _planet = new();
    readonly ControlsOverlay _controlsOverlay = new();

    protected override void OnInitialize()
    {
        _planet.Load(Context.IsBrowser);
        Context.Log.Info($"ProceduralWorld ready (browser={Context.IsBrowser}, shader={_planet.IsAvailable})");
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
        _camera.Update(dt, width, height, _planet.EstimateDistance, _planet.EstimateSurfaceAltitude);
        if (_planet.HandleKeys(dt))
            _camera.Touch();

        float deltaAngle = _planet.UpdateTime(dt);
        _camera.ApplyPlanetRotation(deltaAngle);
    }

    public override void Draw()
    {
        int width = Raylib.GetScreenWidth();
        int height = Raylib.GetScreenHeight();

        Raylib.BeginDrawing();
        Raylib.ClearBackground(new Color(8, 10, 18, 255));

        _planet.DrawCanvas(width, height, _camera.ActivePose, _camera.IsInteracting);
        _planet.DrawHud(_camera);
        _controlsOverlay.Draw(width, height);

        Raylib.EndDrawing();
    }

    public override void Dispose()
    {
        _planet.Dispose();
    }
}
