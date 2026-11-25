using System.Globalization;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Rendering;
using Raylib_cs;

namespace ProceduralWorld.Features.Planet;

/// <summary>
/// Vertical slice owning procedural SDF planet state, FastNoiseLite parameters,
/// GPU raymarcher, keyboard controls, and HUD telemetry.
/// </summary>
public sealed class PlanetFeature : IDisposable
{
    readonly PlanetRenderer _renderer = new();

    public PlanetParams State { get; private set; } = PlanetParams.Default;
    public SsaaMode Ssaa { get; private set; } = SsaaMode.X2;
    public bool IsAvailable => _renderer.IsAvailable;

    public void Load(bool isBrowser) => _renderer.Load(isBrowser);

    public float EstimateDistance(Vector3 point) => PlanetMath.EstimateDistance(point, State);

    public bool HandleKeys()
    {
        bool changed = false;

        if (Raylib.IsKeyPressed(KeyboardKey.N))
        {
            State = State with { Seed = State.Seed + 1 };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.P))
        {
            State = State with { PaletteIndex = (State.PaletteIndex + 1) % Palette.Count };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.T))
        {
            int next = ((int)State.NoiseType + 1) % 3;
            State = State with { NoiseType = (PlanetNoiseType)next };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.L))
        {
            State = State with { SoftShadows = !State.SoftShadows };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.K))
        {
            State = State with { Headlamp = !State.Headlamp };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.O))
        {
            State = State with { DofEnabled = !State.DofEnabled };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.One))
        {
            Ssaa = (SsaaMode)(((int)Ssaa + 1) % 3);
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Two))
        {
            State = State with { Quality = (PlanetQuality)(((int)State.Quality + 1) % 3) };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.LeftBracket))
        {
            State = State with { Amplitude = Math.Clamp(State.Amplitude - 0.02f, 0.02f, 0.45f) };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.RightBracket))
        {
            State = State with { Amplitude = Math.Clamp(State.Amplitude + 0.02f, 0.02f, 0.45f) };
            changed = true;
        }

        return changed;
    }

    public void DrawCanvas(int width, int height, CameraPose pose, bool isInteracting)
    {
        if (!_renderer.IsAvailable)
        {
            Raylib.DrawText("Planet SDF mode requires GPU shaders.", 24, 24, 20, Color.RayWhite);
            return;
        }

        _renderer.Draw(width, height, pose, State, finalQuality: !isInteracting, Ssaa);
    }

    public void DrawHud(CameraFeature camera)
    {
        string modeTag = camera.IsFlyMode ? "6DOF Fly" : "Orbit";
        string header = $"Procedural Planet  [{State.PaletteName} | {State.NoiseType} | Seed {State.Seed}]  [{modeTag}]";
        Raylib.DrawText(header, 16, 14, 20, new Color(238, 242, 250, 255));

        string status = StatusLine();
        Raylib.DrawText(status, 16, 40, 16, new Color(172, 188, 212, 255));

        string controls = "Tab: Orbit/Fly   N: Seed   P: Palette   T: Noise   [/]: Relief   1: SSAA   2: Quality   L: Shadows   O: DoF   F: Fullscreen";
        Raylib.DrawText(controls, 16, Raylib.GetScreenHeight() - 26, 14, new Color(156, 170, 194, 220));
    }

    string StatusLine()
    {
        int fps = Raylib.GetFPS();
        string qualityTag = State.Quality.ToString();
        string ssaaTag = SsaaPattern.ShortLabel(Ssaa);
        string dofTag = State.DofEnabled ? " DoF" : string.Empty;
        string frameTag = _renderer.HasFrameTime
            ? $"  Frame {_renderer.LastFrameMs.ToString("0.0", CultureInfo.InvariantCulture)} ms"
            : string.Empty;

        if (_renderer.IsRenderingTiles)
            return $"GPU SDF {qualityTag} {ssaaTag} ({_renderer.CompletedSsaaSamples}/{_renderer.TotalSsaaSamples})...  {fps} fps";

        return $"GPU SDF {qualityTag} {ssaaTag}{dofTag}{frameTag}  {fps} fps";
    }

    public void Dispose() => _renderer.Dispose();
}
