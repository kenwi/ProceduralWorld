using System.Globalization;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Rendering;
using Raylib_cs;

namespace ProceduralWorld.Features.Planet;

public enum RenderResolutionMode
{
    Auto = 0,
    AlwaysHalf = 1,
    AlwaysFull = 2,
}

/// <summary>
/// Vertical slice owning procedural SDF planet state, FastNoiseLite parameters,
/// GPU raymarcher, keyboard controls, and HUD telemetry.
/// </summary>
public sealed class PlanetFeature : IDisposable
{
    const float BaseRotationRadPerSec = 0.06f; // ~105 s per full Earth rotation at 1x
    const float MinTimeScale = 0.125f;
    const float MaxTimeScale = 64.0f;

    readonly PlanetRenderer _renderer = new();

    public PlanetParams State { get; private set; } = PlanetParams.Default;
    public SsaaMode Ssaa { get; private set; } = SsaaMode.Off;
    public RenderResolutionMode ResolutionMode { get; private set; } = RenderResolutionMode.Auto;
    public bool ShowFullHud { get; private set; } = false;
    public bool TimeEnabled { get; private set; } = false;
    public float TimeScale { get; private set; } = 1.0f;
    public bool IsAvailable => _renderer.IsAvailable;

    public void Load(bool isBrowser) => _renderer.Load(isBrowser);

    public float EstimateDistance(Vector3 point) => PlanetMath.EstimateDistance(point, State);

    public float EstimateSurfaceAltitude(Vector3 point) => PlanetMath.EstimateSurfaceAltitude(point, State);

    public void UpdateState(Func<PlanetParams, PlanetParams> updater) => State = updater(State);

    public void SetTimeEnabled(bool enabled) => TimeEnabled = enabled;

    public void SetTimeScale(float scale) => TimeScale = Math.Clamp(scale, MinTimeScale, MaxTimeScale);

    public void SetResolutionMode(RenderResolutionMode mode) => ResolutionMode = mode;

    public void ResetDefaults()
    {
        State = PlanetParams.Default;
        TimeEnabled = false;
        TimeScale = 1.0f;
        ResolutionMode = RenderResolutionMode.Auto;
        Ssaa = SsaaMode.Off;
    }

    public float UpdateTime(float dt)
    {
        if (!TimeEnabled)
            return 0f;

        float deltaAngle = BaseRotationRadPerSec * TimeScale * dt;
        float nextAngle = State.RotationAngle + deltaAngle;
        if (nextAngle > MathF.Tau)
            nextAngle -= MathF.Tau;

        // Real sidereal lunar orbit: 1 revolution per 27.3217 Earth rotations
        float nextMoonAngle = State.MoonOrbitAngle + deltaAngle / 27.3217f;
        if (nextMoonAngle > MathF.Tau)
            nextMoonAngle -= MathF.Tau;

        State = State with { RotationAngle = nextAngle, MoonOrbitAngle = nextMoonAngle };
        return deltaAngle;
    }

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
            State = State.WithPalettePreset((State.PaletteIndex + 1) % Palette.Count);
            changed = true;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.T))
        {
            TimeEnabled = !TimeEnabled;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Equal) || Raylib.IsKeyPressed(KeyboardKey.KpAdd))
        {
            TimeScale = Math.Clamp(TimeScale * 2.0f, MinTimeScale, MaxTimeScale);
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Minus) || Raylib.IsKeyPressed(KeyboardKey.KpSubtract))
        {
            TimeScale = Math.Clamp(TimeScale * 0.5f, MinTimeScale, MaxTimeScale);
        }
        if (Raylib.IsKeyPressed(KeyboardKey.Y))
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
            ResolutionMode = (RenderResolutionMode)(((int)ResolutionMode + 1) % 3);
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
        if (Raylib.IsKeyPressed(KeyboardKey.M))
        {
            State = State with { CloudsEnabled = !State.CloudsEnabled };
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

        bool finalQuality = ResolutionMode switch
        {
            RenderResolutionMode.AlwaysHalf => false,
            RenderResolutionMode.AlwaysFull => true,
            _ => !isInteracting,
        };
        bool allowTiling = finalQuality && !isInteracting && !TimeEnabled;
        _renderer.Draw(width, height, pose, State, finalQuality, Ssaa, allowTiling);
    }

    public void DrawHud(CameraFeature camera)
    {
        Vector3 camPos = camera.ActivePose.Position;
        float aglKm = PlanetMath.EstimateSurfaceAltitude(camPos, State);
        float mslKm = camPos.Length() - (State.Radius + State.SeaLevel);
        string atmoState = mslKm <= State.AtmosphereThickness ? " [In Atmosphere]" : " [Space]";
        string timeTag = TimeEnabled ? $" [Time {FormatTimeScale(TimeScale)}]" : string.Empty;
        string lockTag = camera.LockedToPlanet ? " [Locked]" : string.Empty;
        string resTag = ResolutionMode switch
        {
            RenderResolutionMode.AlwaysHalf => " [HalfRes]",
            RenderResolutionMode.AlwaysFull => " [FullRes]",
            _ => string.Empty,
        };
        string altLine = $"Altitude  AGL {FormatAltitude(aglKm)}   MSL {FormatAltitude(mslKm)}{atmoState}{timeTag}{lockTag}{resTag}";

        if (!ShowFullHud)
        {
            Raylib.DrawText(altLine, 16, 14, 20, new Color(148, 218, 255, 255));
            return;
        }

        string modeTag = camera.IsFlyMode ? "6DOF Fly" : "Orbit";
        string header = $"Procedural Planet  [{State.PaletteName} | {State.NoiseType} | Seed {State.Seed}]  [{modeTag}]";
        Raylib.DrawText(header, 16, 14, 24, new Color(238, 242, 250, 255));

        string status = StatusLine();
        Raylib.DrawText(status, 16, 44, 20, new Color(172, 188, 212, 255));

        string localClock = FormatClock24(PlanetMath.EstimateLocalSolarHours(camPos, State));
        Raylib.DrawText($"{altLine}   Local {localClock}", 16, 70, 20, new Color(148, 218, 255, 255));

        string controls = "F1: Controls   Tab: Orbit/Fly   Enter: 500m   V: Lock   T: Time   +/-: Speed   H: HUD";
        Raylib.DrawText(controls, 16, Raylib.GetScreenHeight() - 32, 20, new Color(156, 170, 194, 225));
    }

    static string FormatClock24(float solarHours)
    {
        int totalMinutes = (int)MathF.Floor(solarHours * 60f) % (24 * 60);
        if (totalMinutes < 0)
            totalMinutes += 24 * 60;
        int hh = totalMinutes / 60;
        int mm = totalMinutes % 60;
        return $"{hh:00}:{mm:00}";
    }

    static string FormatTimeScale(float scale)
    {
        return scale >= 1f
            ? $"{scale.ToString("0.#", CultureInfo.InvariantCulture)}x"
            : $"{scale.ToString("0.###", CultureInfo.InvariantCulture)}x";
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
        string previewTag = ResolutionMode switch
        {
            RenderResolutionMode.AlwaysHalf => " HalfRes",
            RenderResolutionMode.AlwaysFull => " FullRes",
            _ => string.Empty,
        };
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
