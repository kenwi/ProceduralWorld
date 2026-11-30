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

    public Vector3 GetSunDirection() => PlanetMath.ComputeSunDirection(State);

    public Vector3 GetMoonPosition() => PlanetMath.ComputeMoonPosition(State);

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

    public void StageSolarEclipse(Vector3 cameraPosition, bool lockedToPlanet)
    {
        // Place the Moon ~0.63 deg (0.011 rad) before exact totality for the viewer's location
        const float preEclipseOffsetRad = 0.011f;
        const float siderealRatio = 27.3217f;
        PlanetParams next = State.PaletteIndex == Palette.MoonIndex
            ? State.WithPalettePreset(0)
            : State;

        // Near the surface, align the eclipse to the exact camera eye; in orbit, align to the surface directly below the camera
        float camDist = cameraPosition.Length();
        Vector3 camDir = camDist > 1e-3f ? cameraPosition / camDist : Vector3.UnitZ;
        float surfaceR = next.Radius + MathF.Max(0f, next.SeaLevel);
        Vector3 targetPoint = (camDist - surfaceR) < 1000f
            ? cameraPosition
            : camDir * surfaceR;

        // If camera is locked to Earth's rotation, predict its exact rotated position when the Moon reaches totality
        Vector3 targetAtTotality = lockedToPlanet
            ? Vector3.Transform(targetPoint, Quaternion.CreateFromAxisAngle(Vector3.UnitY, preEclipseOffsetRad * siderealRatio))
            : targetPoint;
        Vector3 totalityDir = targetAtTotality.LengthSquared() > 1e-4f
            ? Vector3.Normalize(targetAtTotality)
            : camDir;

        // Ensure the Sun is above the horizon both now and at totality (preserve sunlit/golden-hour azimuth if already lit)
        float lightAz = next.LightAzimuth;
        float lightEl = next.LightElevation;
        Vector3 sunDir = ComputeSunDirection(lightAz, lightEl);
        if (Vector3.Dot(totalityDir, sunDir) < 0.12f || Vector3.Dot(camDir, sunDir) < 0.05f)
        {
            if (totalityDir.X * totalityDir.X + totalityDir.Z * totalityDir.Z > 1e-4f)
                lightAz = MathF.Atan2(totalityDir.Z, totalityDir.X);
            sunDir = ComputeSunDirection(lightAz, lightEl);
            if (Vector3.Dot(totalityDir, sunDir) < 0.12f)
            {
                lightEl = -lightEl;
                sunDir = ComputeSunDirection(lightAz, lightEl);
            }
        }

        // Ray-sphere intersection from targetAtTotality along sunDir onto the Moon's orbital sphere (exact parallax)
        float orbitD = PlanetParams.MoonOrbitDistanceKm;
        float b = Vector3.Dot(targetAtTotality, sunDir);
        float c = Vector3.Dot(targetAtTotality, targetAtTotality) - orbitD * orbitD;
        float disc = MathF.Max(0f, b * b - c);
        float t = -b + MathF.Sqrt(disc);
        Vector3 eclipseDir = Vector3.Normalize(targetAtTotality + sunDir * t);

        // Solve exact (MoonOrbitTilt, MoonOrbitAngle) in the (sunDir, v, w) orbital basis
        Vector3 v = Vector3.Cross(Vector3.UnitY, sunDir);
        if (v.LengthSquared() < 1e-6f)
            v = Vector3.UnitX;
        v = Vector3.Normalize(v);
        Vector3 w = Vector3.Cross(sunDir, v);

        float x = Vector3.Dot(eclipseDir, sunDir);
        float y = Vector3.Dot(eclipseDir, v);
        float z = Vector3.Dot(eclipseDir, w);

        float tilt = MathF.Atan2(z, x);
        float phi = MathF.Atan2(y, MathF.Sqrt(x * x + z * z));
        float stagedAngle = (phi - preEclipseOffsetRad) % MathF.Tau;
        if (stagedAngle < 0f)
            stagedAngle += MathF.Tau;

        State = next with
        {
            LightAzimuth = lightAz,
            LightElevation = lightEl,
            MoonOrbitTilt = tilt,
            MoonOrbitAngle = stagedAngle,
        };
    }

    static Vector3 ComputeSunDirection(float azimuthRad, float elevationDeg)
    {
        float elRad = elevationDeg * (MathF.PI / 180f);
        return Vector3.Normalize(new Vector3(
            MathF.Cos(elRad) * MathF.Cos(azimuthRad),
            MathF.Sin(elRad),
            MathF.Cos(elRad) * MathF.Sin(azimuthRad)));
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

    public void DrawHud(CameraFeature camera, bool quadtreeMode = false)
    {
        Vector3 camPos = camera.ActivePose.Position;
        float aglKm = PlanetMath.EstimateSurfaceAltitude(camPos, State);
        float mslKm = camPos.Length() - (State.Radius + State.SeaLevel);
        string atmoState = mslKm <= State.AtmosphereThickness ? " [In Atmosphere]" : " [Space]";
        string timeTag = TimeEnabled ? $" [Time {FormatTimeScale(TimeScale)}]" : string.Empty;
        string lockTag = camera.LockedToPlanet ? " [Locked]" : string.Empty;
        string trackTag = camera.TrackTarget switch
        {
            CameraTrackTarget.Sun => " [Track: Sun]",
            CameraTrackTarget.Moon => " [Track: Moon]",
            _ => string.Empty,
        };
        string resTag = ResolutionMode switch
        {
            RenderResolutionMode.AlwaysHalf => " [HalfRes]",
            RenderResolutionMode.AlwaysFull => " [FullRes]",
            _ => string.Empty,
        };
        string renderTag = quadtreeMode ? " [Quadtree]" : " [SDF]";
        string altLine = $"Altitude  AGL {FormatAltitude(aglKm)}   MSL {FormatAltitude(mslKm)}{atmoState}{timeTag}{lockTag}{trackTag}{resTag}{renderTag}";

        if (!ShowFullHud)
        {
            Raylib.DrawText(altLine, 16, 14, 20, new Color(148, 218, 255, 255));
            return;
        }

        string modeTag = camera.IsFlyMode ? "6DOF Fly" : "Orbit";
        string header = $"Procedural Planet  [{State.PaletteName} | {State.NoiseType} | Seed {State.Seed}]  [{modeTag}]";
        Raylib.DrawText(header, 16, 14, 24, new Color(238, 242, 250, 255));

        if (!quadtreeMode)
        {
            string status = StatusLine();
            Raylib.DrawText(status, 16, 44, 20, new Color(172, 188, 212, 255));
        }

        string localClock = FormatClock24(PlanetMath.EstimateLocalSolarHours(camPos, State));
        int altY = quadtreeMode ? 44 : 70;
        Raylib.DrawText($"{altLine}   Local {localClock}", 16, altY, 20, new Color(148, 218, 255, 255));

        string controls = "F1: Controls   Tab: Orbit/Fly   Enter: 500m   V: Lock   T: Time   4: Mode   H: HUD";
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
