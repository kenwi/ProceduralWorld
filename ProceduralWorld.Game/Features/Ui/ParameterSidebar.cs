using System.Globalization;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Planet;
using Raylib_cs;

namespace ProceduralWorld.Features.Ui;

/// <summary>
/// Vertical slice providing a collapsible interactive parameter sidebar (F2 or top-right button)
/// with real-time sliders and toggles that work identically on Desktop and WebAssembly.
/// </summary>
public sealed class ParameterSidebar
{
    const int SidebarWidth = 340;
    const int Margin = 12;
    const int Pad = 16;

    enum SliderId
    {
        None = 0,
        Frequency,
        Relief,
        SeaLevel,
        Atmosphere,
        CloudCoverage,
        SunAzimuth,
        TimeSpeed,
        CameraZoom,
    }

    SliderId _activeSlider = SliderId.None;

    public bool IsExpanded { get; private set; }
    public bool CapturesPointer { get; private set; }

    public bool Update(int screenWidth, int screenHeight, PlanetFeature planet, CameraFeature camera)
    {
        bool changed = false;

        if (Raylib.IsKeyPressed(KeyboardKey.F2))
            IsExpanded = !IsExpanded;

        Vector2 mouse = Raylib.GetMousePosition();
        bool mousePressed = Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool mouseDown = Raylib.IsMouseButtonDown(MouseButton.Left);

        if (!mouseDown)
            _activeSlider = SliderId.None;

        Rectangle toggleBtn = GetToggleButtonRect(screenWidth);
        bool overToggle = PointInRect(mouse, toggleBtn);

        if (overToggle && mousePressed)
        {
            IsExpanded = !IsExpanded;
            _activeSlider = SliderId.None;
            CapturesPointer = true;
            return false;
        }

        if (!IsExpanded)
        {
            CapturesPointer = overToggle;
            return false;
        }

        Rectangle panel = GetPanelRect(screenWidth, screenHeight);
        bool overPanel = PointInRect(mouse, panel);
        CapturesPointer = overPanel || overToggle || _activeSlider != SliderId.None;

        int x = (int)panel.X + Pad;
        int w = (int)panel.Width - Pad * 2;
        int y = (int)panel.Y + 52;

        PlanetParams p = planet.State;

        // Sliders
        if (UpdateSlider(SliderId.Frequency, x, ref y, w, p.Frequency, 0.40f, 4.00f, mouse, mousePressed, mouseDown, out float nextFreq))
        {
            planet.UpdateState(s => s with { Frequency = nextFreq });
            changed = true;
        }

        if (UpdateSlider(SliderId.Relief, x, ref y, w, p.Amplitude, 1.0f, 30.0f, mouse, mousePressed, mouseDown, out float nextAmp))
        {
            planet.UpdateState(s => s with { Amplitude = nextAmp });
            changed = true;
        }

        if (UpdateSlider(SliderId.SeaLevel, x, ref y, w, p.SeaLevel, -4.0f, 4.0f, mouse, mousePressed, mouseDown, out float nextSea))
        {
            planet.UpdateState(s => s with { SeaLevel = nextSea });
            changed = true;
        }

        if (UpdateSlider(SliderId.Atmosphere, x, ref y, w, p.AtmosphereThickness, 20.0f, 250.0f, mouse, mousePressed, mouseDown, out float nextAtmo))
        {
            planet.UpdateState(s => s with { AtmosphereThickness = nextAtmo });
            changed = true;
        }

        if (UpdateSlider(SliderId.CloudCoverage, x, ref y, w, p.CloudCoverage, 0.0f, 1.0f, mouse, mousePressed, mouseDown, out float nextClouds))
        {
            planet.UpdateState(s => s with { CloudCoverage = nextClouds });
            changed = true;
        }

        float sunDeg = ((p.LightAzimuth * (180f / MathF.PI)) % 360f + 360f) % 360f;
        if (UpdateSlider(SliderId.SunAzimuth, x, ref y, w, sunDeg, 0.0f, 360.0f, mouse, mousePressed, mouseDown, out float nextSunDeg))
        {
            planet.UpdateState(s => s with { LightAzimuth = nextSunDeg * (MathF.PI / 180f) });
            changed = true;
        }

        // Logarithmic time speed slider: 2^-3 (0.125x) to 2^6 (64x)
        float timeLog = MathF.Log2(Math.Clamp(planet.TimeScale, 0.125f, 64f));
        if (UpdateSlider(SliderId.TimeSpeed, x, ref y, w, timeLog, -3.0f, 6.0f, mouse, mousePressed, mouseDown, out float nextTimeLog))
        {
            planet.SetTimeScale(MathF.Pow(2f, nextTimeLog));
            changed = true;
        }

        // Logarithmic optical telephoto zoom slider: 80 deg wide (left) to 2 deg telephoto (right)
        float fovLog = -MathF.Log2(Math.Clamp(camera.ActivePose.FovDegrees, CameraPose.MinFov, 80f));
        if (UpdateSlider(SliderId.CameraZoom, x, ref y, w, fovLog, -MathF.Log2(80f), -MathF.Log2(CameraPose.MinFov), mouse, mousePressed, mouseDown, out float nextFovLog))
        {
            camera.SetFov(MathF.Pow(2f, -nextFovLog));
            changed = true;
        }

        y += 8;

        // Row 1: Time Play/Pause + Cam Lock
        int halfW = (w - 8) / 2;
        if (ClickRect(new Rectangle(x, y, halfW, 30), mouse, mousePressed))
        {
            planet.SetTimeEnabled(!planet.TimeEnabled);
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, 30), mouse, mousePressed))
        {
            camera.SetLockedToPlanet(!camera.LockedToPlanet);
        }
        y += 38;

        // Row 2: Clouds + Atmosphere toggles
        if (ClickRect(new Rectangle(x, y, halfW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { CloudsEnabled = !s.CloudsEnabled });
            changed = true;
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { GlowStrength = s.GlowStrength > 0.01f ? 0.0f : 0.48f });
            changed = true;
        }
        y += 38;

        // Row 3: Palette + Noise cycle
        if (ClickRect(new Rectangle(x, y, halfW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s.WithPalettePreset((s.PaletteIndex + 1) % Palette.Count));
            changed = true;
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { NoiseType = (PlanetNoiseType)(((int)s.NoiseType + 1) % 3) });
            changed = true;
        }
        y += 38;

        // Row 4: Res mode + Quality tier
        if (ClickRect(new Rectangle(x, y, halfW, 30), mouse, mousePressed))
        {
            planet.SetResolutionMode((RenderResolutionMode)(((int)planet.ResolutionMode + 1) % 3));
            changed = true;
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { Quality = (PlanetQuality)(((int)s.Quality + 1) % 3) });
            changed = true;
        }
        y += 38;

        // Row 5: Lock View to Sun / Moon
        if (ClickRect(new Rectangle(x, y, halfW, 30), mouse, mousePressed))
        {
            camera.ToggleTrackTarget(CameraTrackTarget.Sun, planet.EstimateDistance);
            changed = true;
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, 30), mouse, mousePressed))
        {
            camera.ToggleTrackTarget(CameraTrackTarget.Moon, planet.EstimateDistance);
            changed = true;
        }
        y += 38;

        // Row 6: Stage Solar Eclipse
        if (ClickRect(new Rectangle(x, y, w, 30), mouse, mousePressed))
        {
            planet.StageSolarEclipse(camera.ActivePose.Position, camera.LockedToPlanet);
            changed = true;
        }
        y += 38;

        // Row 7: Seed - / + and Reset Defaults
        int seedBtnW = 36;
        if (ClickRect(new Rectangle(x, y, seedBtnW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { Seed = s.Seed - 1 });
            changed = true;
        }
        if (ClickRect(new Rectangle(x + seedBtnW + 6, y, seedBtnW, 30), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { Seed = s.Seed + 1 });
            changed = true;
        }
        if (ClickRect(new Rectangle(x + seedBtnW * 2 + 16, y, w - seedBtnW * 2 - 16, 30), mouse, mousePressed))
        {
            planet.ResetDefaults();
            changed = true;
        }

        return changed;
    }

    public void Draw(int screenWidth, int screenHeight, PlanetFeature planet, CameraFeature camera)
    {
        Vector2 mouse = Raylib.GetMousePosition();
        Rectangle toggleBtn = GetToggleButtonRect(screenWidth);
        bool overToggle = PointInRect(mouse, toggleBtn);

        if (!IsExpanded)
        {
            DrawButton(toggleBtn, "Tweaks [F2]", active: false, hovered: overToggle);
            return;
        }

        Rectangle panel = GetPanelRect(screenWidth, screenHeight);
        Raylib.DrawRectangleRec(panel, new Color(11, 16, 28, 232));
        Raylib.DrawRectangleLinesEx(panel, 1.5f, new Color(92, 150, 222, 210));

        int x = (int)panel.X + Pad;
        int w = (int)panel.Width - Pad * 2;
        int y = (int)panel.Y + 14;

        Raylib.DrawText("Planet Tweaks", x, y, 20, new Color(238, 244, 255, 255));
        DrawButton(toggleBtn, "Hide [F2]", active: true, hovered: overToggle);
        Raylib.DrawLine(x, (int)panel.Y + 42, x + w, (int)panel.Y + 42, new Color(72, 110, 162, 180));

        y = (int)panel.Y + 52;
        PlanetParams p = planet.State;

        DrawSlider(SliderId.Frequency, "Frequency", p.Frequency.ToString("0.00", CultureInfo.InvariantCulture), x, ref y, w, p.Frequency, 0.40f, 4.00f, mouse);
        DrawSlider(SliderId.Relief, "Relief", $"{p.Amplitude.ToString("0.0", CultureInfo.InvariantCulture)} km", x, ref y, w, p.Amplitude, 1.0f, 30.0f, mouse);
        DrawSlider(SliderId.SeaLevel, "Sea Level", $"{p.SeaLevel.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)} km", x, ref y, w, p.SeaLevel, -4.0f, 4.0f, mouse);
        DrawSlider(SliderId.Atmosphere, "Atmosphere", $"{p.AtmosphereThickness.ToString("0", CultureInfo.InvariantCulture)} km", x, ref y, w, p.AtmosphereThickness, 20.0f, 250.0f, mouse);
        DrawSlider(SliderId.CloudCoverage, "Clouds", $"{(p.CloudCoverage * 100f).ToString("0", CultureInfo.InvariantCulture)}%", x, ref y, w, p.CloudCoverage, 0.0f, 1.0f, mouse);

        float sunDeg = ((p.LightAzimuth * (180f / MathF.PI)) % 360f + 360f) % 360f;
        DrawSlider(SliderId.SunAzimuth, "Sun Azimuth", $"{sunDeg.ToString("0", CultureInfo.InvariantCulture)} deg", x, ref y, w, sunDeg, 0.0f, 360.0f, mouse);

        float timeLog = MathF.Log2(Math.Clamp(planet.TimeScale, 0.125f, 64f));
        string timeText = planet.TimeScale >= 1f
            ? $"{planet.TimeScale.ToString("0.#", CultureInfo.InvariantCulture)}x"
            : $"{planet.TimeScale.ToString("0.###", CultureInfo.InvariantCulture)}x";
        DrawSlider(SliderId.TimeSpeed, "Time Speed", timeText, x, ref y, w, timeLog, -3.0f, 6.0f, mouse);

        float curFov = Math.Clamp(camera.ActivePose.FovDegrees, CameraPose.MinFov, 80f);
        float zoomFactor = MathF.Tan(42f * 0.5f * (MathF.PI / 180f)) / MathF.Tan(curFov * 0.5f * (MathF.PI / 180f));
        string zoomText = $"{zoomFactor.ToString("0.0", CultureInfo.InvariantCulture)}x ({curFov.ToString("0.#", CultureInfo.InvariantCulture)} deg)";
        DrawSlider(SliderId.CameraZoom, "Telephoto Zoom", zoomText, x, ref y, w, -MathF.Log2(curFov), -MathF.Log2(80f), -MathF.Log2(CameraPose.MinFov), mouse);

        y += 8;

        int halfW = (w - 8) / 2;

        // Row 1: Time Play/Pause + Cam Lock
        Rectangle r1a = new(x, y, halfW, 30);
        Rectangle r1b = new(x + halfW + 8, y, halfW, 30);
        DrawButton(r1a, planet.TimeEnabled ? "Time: ON" : "Time: OFF", planet.TimeEnabled, PointInRect(mouse, r1a));
        DrawButton(r1b, camera.LockedToPlanet ? "Lock: ON" : "Lock: OFF", camera.LockedToPlanet, PointInRect(mouse, r1b));
        y += 38;

        // Row 2: Clouds + Atmosphere
        Rectangle r2a = new(x, y, halfW, 30);
        Rectangle r2b = new(x + halfW + 8, y, halfW, 30);
        bool atmoOn = p.GlowStrength > 0.01f;
        DrawButton(r2a, p.CloudsEnabled ? "Clouds: ON" : "Clouds: OFF", p.CloudsEnabled, PointInRect(mouse, r2a));
        DrawButton(r2b, atmoOn ? "Atmo: ON" : "Atmo: OFF", atmoOn, PointInRect(mouse, r2b));
        y += 38;

        // Row 3: Palette + Noise
        Rectangle r3a = new(x, y, halfW, 30);
        Rectangle r3b = new(x + halfW + 8, y, halfW, 30);
        DrawButton(r3a, p.PaletteName, false, PointInRect(mouse, r3a));
        DrawButton(r3b, p.NoiseType.ToString(), false, PointInRect(mouse, r3b));
        y += 38;

        // Row 4: Res mode + Quality
        Rectangle r4a = new(x, y, halfW, 30);
        Rectangle r4b = new(x + halfW + 8, y, halfW, 30);
        string resLabel = planet.ResolutionMode switch
        {
            RenderResolutionMode.AlwaysHalf => "Res: Half",
            RenderResolutionMode.AlwaysFull => "Res: Full",
            _ => "Res: Auto",
        };
        DrawButton(r4a, resLabel, planet.ResolutionMode != RenderResolutionMode.Auto, PointInRect(mouse, r4a));
        DrawButton(r4b, $"Qual: {p.Quality}", false, PointInRect(mouse, r4b));
        y += 38;

        // Row 5: Lock View to Sun / Moon
        Rectangle r5Sun = new(x, y, halfW, 30);
        Rectangle r5Moon = new(x + halfW + 8, y, halfW, 30);
        bool trackSun = camera.TrackTarget == CameraTrackTarget.Sun;
        bool trackMoon = camera.TrackTarget == CameraTrackTarget.Moon;
        DrawButton(r5Sun, trackSun ? "Track Sun: ON" : "Track Sun", trackSun, PointInRect(mouse, r5Sun));
        DrawButton(r5Moon, trackMoon ? "Track Moon: ON" : "Track Moon", trackMoon, PointInRect(mouse, r5Moon));
        y += 38;

        // Row 6: Stage Solar Eclipse
        Rectangle r5Eclipse = new(x, y, w, 30);
        DrawButton(r5Eclipse, "Stage Solar Eclipse", false, PointInRect(mouse, r5Eclipse));
        y += 38;

        // Row 7: Seed -/+ and Reset
        int seedBtnW = 36;
        Rectangle r5a = new(x, y, seedBtnW, 30);
        Rectangle r5b = new(x + seedBtnW + 6, y, seedBtnW, 30);
        Rectangle r5c = new(x + seedBtnW * 2 + 16, y, w - seedBtnW * 2 - 16, 30);
        DrawButton(r5a, "-", false, PointInRect(mouse, r5a));
        DrawButton(r5b, "+", false, PointInRect(mouse, r5b));
        DrawButton(r5c, $"Reset (Seed {p.Seed})", false, PointInRect(mouse, r5c));
    }

    static Rectangle GetToggleButtonRect(int screenWidth)
    {
        return new Rectangle(screenWidth - Margin - 118, Margin + 6, 110, 28);
    }

    static Rectangle GetPanelRect(int screenWidth, int screenHeight)
    {
        int height = Math.Min(screenHeight - Margin * 2, 710);
        return new Rectangle(screenWidth - SidebarWidth - Margin, Margin, SidebarWidth, height);
    }

    bool UpdateSlider(
        SliderId id,
        int x,
        ref int y,
        int width,
        float current,
        float min,
        float max,
        Vector2 mouse,
        bool mousePressed,
        bool mouseDown,
        out float nextValue)
    {
        Rectangle trackHit = new(x - 4, y + 18, width + 8, 22);
        y += 46;

        if (mousePressed && PointInRect(mouse, trackHit))
            _activeSlider = id;

        if (_activeSlider == id && mouseDown)
        {
            float t = Math.Clamp((mouse.X - x) / MathF.Max(1f, width), 0f, 1f);
            nextValue = min + (max - min) * t;
            return MathF.Abs(nextValue - current) > 1e-5f;
        }

        nextValue = current;
        return false;
    }

    void DrawSlider(
        SliderId id,
        string label,
        string valueText,
        int x,
        ref int y,
        int width,
        float value,
        float min,
        float max,
        Vector2 mouse)
    {
        Raylib.DrawText(label, x, y, 16, new Color(204, 218, 238, 255));
        int valW = Raylib.MeasureText(valueText, 16);
        Raylib.DrawText(valueText, x + width - valW, y, 16, new Color(246, 216, 128, 255));

        int trackY = y + 26;
        float t = Math.Clamp((value - min) / MathF.Max(1e-5f, max - min), 0f, 1f);
        int fillW = (int)MathF.Round(width * t);
        int knobX = x + fillW;

        Rectangle hit = new(x - 4, y + 18, width + 8, 22);
        bool active = _activeSlider == id || PointInRect(mouse, hit);

        Raylib.DrawRectangle(x, trackY, width, 6, new Color(34, 48, 72, 255));
        Raylib.DrawRectangle(x, trackY, fillW, 6, active ? new Color(118, 186, 255, 255) : new Color(82, 146, 218, 255));
        Raylib.DrawCircle(knobX, trackY + 3, active ? 7.5f : 6.0f, new Color(238, 245, 255, 255));

        y += 46;
    }

    static void DrawButton(Rectangle rect, string text, bool active, bool hovered)
    {
        Color bg = active
            ? new Color(42, 92, 148, 235)
            : (hovered ? new Color(32, 48, 74, 235) : new Color(20, 30, 48, 225));
        Color border = active || hovered
            ? new Color(122, 186, 255, 230)
            : new Color(68, 98, 140, 190);

        Raylib.DrawRectangleRec(rect, bg);
        Raylib.DrawRectangleLinesEx(rect, 1f, border);

        int fontSize = 15;
        int tw = Raylib.MeasureText(text, fontSize);
        int tx = (int)(rect.X + (rect.Width - tw) * 0.5f);
        int ty = (int)(rect.Y + (rect.Height - fontSize) * 0.5f);
        Raylib.DrawText(text, tx, ty, fontSize, new Color(232, 240, 252, 255));
    }

    static bool ClickRect(Rectangle rect, Vector2 mouse, bool mousePressed) =>
        mousePressed && PointInRect(mouse, rect);

    static bool PointInRect(Vector2 p, Rectangle r) =>
        p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
}
