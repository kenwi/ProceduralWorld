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
    public SsaaMode Ssaa { get; private set; } = SsaaMode.Off;
    public bool InteractivePreview { get; private set; } = true;
    public bool ShowFullHud { get; private set; } = false;
    public bool IsAvailable => _renderer.IsAvailable;

    public void Load(bool isBrowser) => _renderer.Load(isBrowser);

    public float EstimateDistance(Vector3 point) => PlanetMath.EstimateDistance(point, State);

    public float EstimateSurfaceAltitude(Vector3 point) => PlanetMath.EstimateSurfaceAltitude(point, State);

    public bool HandleKeys(float dt)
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
        if (Raylib.IsKeyPressed(KeyboardKey.Three))
        {
            InteractivePreview = !InteractivePreview;
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.LeftBracket))
        {
            State = State with { Amplitude = Math.Clamp(State.Amplitude - 1.0f, 1.0f, 40.0f) };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.RightBracket))
        {
            State = State with { Amplitude = Math.Clamp(State.Amplitude + 1.0f, 1.0f, 40.0f) };
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.H))
        {
            ShowFullHud = !ShowFullHud;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.G))
        {
            State = State with { GlowStrength = State.GlowStrength > 0.01f ? 0.0f : 0.48f };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.Comma))
        {
            State = State with { LightAzimuth = State.LightAzimuth - 1.2f * dt };
            changed = true;
        }
        if (Raylib.IsKeyDown(KeyboardKey.Period))
        {
            State = State with { LightAzimuth = State.LightAzimuth + 1.2f * dt };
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

        bool finalQuality = !InteractivePreview || !isInteracting;
        bool allowTiling = !isInteracting;
        _renderer.Draw(width, height, pose, State, finalQuality, Ssaa, allowTiling);
    }

    public void DrawHud(CameraFeature camera)
    {
        Vector3 camPos = camera.ActivePose.Position;
        float aglKm = PlanetMath.EstimateSurfaceAltitude(camPos, State);
        float mslKm = camPos.Length() - (State.Radius + State.SeaLevel);
        string atmoState = mslKm <= State.AtmosphereThickness ? " [In Atmosphere]" : " [Space]";
        string altLine = $"Altitude  AGL {FormatAltitude(aglKm)}   MSL {FormatAltitude(mslKm)}{atmoState}";

        if (!ShowFullHud)
        {
            Raylib.DrawText(altLine, 16, 14, 18, new Color(148, 218, 255, 255));
            return;
        }

        string modeTag = camera.IsFlyMode ? "6DOF Fly" : "Orbit";
        string header = $"Procedural Planet  [{State.PaletteName} | {State.NoiseType} | Seed {State.Seed}]  [{modeTag}]";
        Raylib.DrawText(header, 16, 14, 20, new Color(238, 242, 250, 255));

        string status = StatusLine();
        Raylib.DrawText(status, 16, 40, 16, new Color(172, 188, 212, 255));

        Raylib.DrawText(altLine, 16, 62, 16, new Color(148, 218, 255, 255));

        string controls = "Tab: Orbit/Fly   Enter: 500m Drop   N: Seed   P: Palette   T: Noise   [/]: Relief   ,/.: Sun   G: Atmo   1: SSAA   2: Quality   3: FullRes   H: HUD";
        Raylib.DrawText(controls, 16, Raylib.GetScreenHeight() - 26, 14, new Color(156, 170, 194, 220));
    }

    static string FormatAltitude(float km)
    {
        if (MathF.Abs(km) < 1.0f)
            return $"{(km * 1000f).ToString("0", CultureInfo.InvariantCulture)} m";
        if (MathF.Abs(km) < 20.0f)
            return $"{km.ToString("0.00", CultureInfo.InvariantCulture)} km";
        return $"{km.ToString("0.0", CultureInfo.InvariantCulture)} km";
    }

    string StatusLine()
    {
        int fps = Raylib.GetFPS();
        string qualityTag = State.Quality.ToString();
        string ssaaTag = SsaaPattern.ShortLabel(Ssaa);
        string previewTag = InteractivePreview ? string.Empty : " FullRes";
        string atmoTag = State.GlowStrength > 0.01f ? " Rayleigh" : " Atmo Off";
        string dofTag = State.DofEnabled ? " DoF" : string.Empty;
        string frameTag = _renderer.HasFrameTime
            ? $"  Frame {_renderer.LastFrameMs.ToString("0.0", CultureInfo.InvariantCulture)} ms"
            : string.Empty;

        if (_renderer.IsRenderingTiles)
            return $"GPU SDF {qualityTag} {ssaaTag}{previewTag}{atmoTag} ({_renderer.CompletedSsaaSamples}/{_renderer.TotalSsaaSamples})...  {fps} fps";

        return $"GPU SDF {qualityTag} {ssaaTag}{previewTag}{atmoTag}{dofTag}{frameTag}  {fps} fps";
    }

    public void Dispose() => _renderer.Dispose();
}
