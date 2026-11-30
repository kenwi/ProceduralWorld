using System.Globalization;
using System.Numerics;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Planet;
using ProceduralWorld.Features.Quadtree;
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
        LodDepth,
        LodFactor,
        PatchRes,
        SkirtDepth,
    }

    SliderId _activeSlider = SliderId.None;

    public bool IsExpanded { get; private set; }
    public bool CapturesPointer { get; private set; }

    public bool Update(
        int screenWidth,
        int screenHeight,
        PlanetFeature planet,
        QuadtreeFeature quadtree,
        CameraFeature camera)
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
        int sliderStep = panel.Height < 760 ? 40 : 46;

        PlanetParams p = planet.State;
        bool quadMode = quadtree.Mode == PlanetRenderMode.Quadtree;

        // Mode toggle (SDF / Quadtree)
        if (ClickRect(new Rectangle(x, y, w, 28), mouse, mousePressed))
        {
            quadtree.CycleMode();
            changed = true;
        }
        y += 35;

        // Shared terrain & atmosphere sliders
        if (UpdateSlider(SliderId.Frequency, x, ref y, w, sliderStep, p.Frequency, 0.40f, 4.00f, mouse, mousePressed, mouseDown, out float nextFreq))
        {
            planet.UpdateState(s => s with { Frequency = nextFreq });
            changed = true;
        }

        if (UpdateSlider(SliderId.Relief, x, ref y, w, sliderStep, p.Amplitude, 1.0f, 30.0f, mouse, mousePressed, mouseDown, out float nextAmp))
        {
            planet.UpdateState(s => s with { Amplitude = nextAmp });
            changed = true;
        }

        if (UpdateSlider(SliderId.SeaLevel, x, ref y, w, sliderStep, p.SeaLevel, -4.0f, 4.0f, mouse, mousePressed, mouseDown, out float nextSea))
        {
            planet.UpdateState(s => s with { SeaLevel = nextSea });
            changed = true;
        }

        if (UpdateSlider(SliderId.Atmosphere, x, ref y, w, sliderStep, p.AtmosphereThickness, 20.0f, 250.0f, mouse, mousePressed, mouseDown, out float nextAtmo))
        {
            planet.UpdateState(s => s with { AtmosphereThickness = nextAtmo });
            changed = true;
        }

        if (!quadMode)
        {
            if (UpdateSlider(SliderId.CloudCoverage, x, ref y, w, sliderStep, p.CloudCoverage, 0.0f, 1.0f, mouse, mousePressed, mouseDown, out float nextClouds))
            {
                planet.UpdateState(s => s with { CloudCoverage = nextClouds });
                changed = true;
            }
        }

        float sunDeg = ((p.LightAzimuth * (180f / MathF.PI)) % 360f + 360f) % 360f;
        if (UpdateSlider(SliderId.SunAzimuth, x, ref y, w, sliderStep, sunDeg, 0.0f, 360.0f, mouse, mousePressed, mouseDown, out float nextSunDeg))
        {
            planet.UpdateState(s => s with { LightAzimuth = nextSunDeg * (MathF.PI / 180f) });
            changed = true;
        }

        float timeLog = MathF.Log2(Math.Clamp(planet.TimeScale, 0.125f, 64f));
        if (UpdateSlider(SliderId.TimeSpeed, x, ref y, w, sliderStep, timeLog, -3.0f, 6.0f, mouse, mousePressed, mouseDown, out float nextTimeLog))
        {
            planet.SetTimeScale(MathF.Pow(2f, nextTimeLog));
            changed = true;
        }

        float fovLog = -MathF.Log2(Math.Clamp(camera.ActivePose.FovDegrees, CameraPose.MinFov, 80f));
        if (UpdateSlider(SliderId.CameraZoom, x, ref y, w, sliderStep, fovLog, -MathF.Log2(80f), -MathF.Log2(CameraPose.MinFov), mouse, mousePressed, mouseDown, out float nextFovLog))
        {
            camera.SetFov(MathF.Pow(2f, -nextFovLog));
            changed = true;
        }

        if (quadMode)
        {
            QuadtreeParams q = quadtree.State;

            if (UpdateSlider(SliderId.LodDepth, x, ref y, w, sliderStep, q.MaxDepth, 0f, QuadtreeParams.MaxAllowedDepth, mouse, mousePressed, mouseDown, out float nextDepth))
            {
                quadtree.UpdateState(s => s with { MaxDepth = (int)MathF.Round(nextDepth) });
                changed = true;
            }

            if (UpdateSlider(SliderId.LodFactor, x, ref y, w, sliderStep, q.LodFactor, 8f, 128f, mouse, mousePressed, mouseDown, out float nextLod))
            {
                quadtree.UpdateState(s => s with { LodFactor = nextLod });
                changed = true;
            }

            if (UpdateSlider(SliderId.PatchRes, x, ref y, w, sliderStep, q.PatchResolution, 4f, 32f, mouse, mousePressed, mouseDown, out float nextRes))
            {
                quadtree.UpdateState(s => s with { PatchResolution = (int)MathF.Round(nextRes) });
                changed = true;
            }

            if (UpdateSlider(SliderId.SkirtDepth, x, ref y, w, sliderStep, q.SkirtDepthKm, 0f, 20f, mouse, mousePressed, mouseDown, out float nextSkirt))
            {
                quadtree.UpdateState(s => s with { SkirtDepthKm = nextSkirt });
                changed = true;
            }
        }

        y += 6;

        int btnH = 28;
        int btnStep = 34;
        int halfW = (w - 8) / 2;

        if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
        {
            planet.SetTimeEnabled(!planet.TimeEnabled);
        }
        if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
        {
            camera.SetLockedToPlanet(!camera.LockedToPlanet);
        }
        y += btnStep;

        if (quadMode)
        {
            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                quadtree.UpdateState(s => s with { Wireframe = !s.Wireframe });
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { GlowStrength = s.GlowStrength > 0.01f ? 0.0f : 0.48f });
                changed = true;
            }
            y += btnStep;

            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s.WithPalettePreset((s.PaletteIndex + 1) % Palette.Count));
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { NoiseType = (PlanetNoiseType)(((int)s.NoiseType + 1) % 3) });
                changed = true;
            }
            y += btnStep;
        }
        else
        {
            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { CloudsEnabled = !s.CloudsEnabled });
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { GlowStrength = s.GlowStrength > 0.01f ? 0.0f : 0.48f });
                changed = true;
            }
            y += btnStep;

            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s.WithPalettePreset((s.PaletteIndex + 1) % Palette.Count));
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { NoiseType = (PlanetNoiseType)(((int)s.NoiseType + 1) % 3) });
                changed = true;
            }
            y += btnStep;

            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                planet.SetResolutionMode((RenderResolutionMode)(((int)planet.ResolutionMode + 1) % 3));
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                planet.UpdateState(s => s with { Quality = (PlanetQuality)(((int)s.Quality + 1) % 3) });
                changed = true;
            }
            y += btnStep;

            if (ClickRect(new Rectangle(x, y, halfW, btnH), mouse, mousePressed))
            {
                camera.ToggleTrackTarget(CameraTrackTarget.Sun, planet.EstimateDistance);
                changed = true;
            }
            if (ClickRect(new Rectangle(x + halfW + 8, y, halfW, btnH), mouse, mousePressed))
            {
                camera.ToggleTrackTarget(CameraTrackTarget.Moon, planet.EstimateDistance);
                changed = true;
            }
            y += btnStep;

            if (ClickRect(new Rectangle(x, y, w, btnH), mouse, mousePressed))
            {
                planet.StageSolarEclipse(camera.ActivePose.Position, camera.LockedToPlanet);
                changed = true;
            }
            y += btnStep;
        }

        int seedBtnW = 36;
        if (ClickRect(new Rectangle(x, y, seedBtnW, btnH), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { Seed = s.Seed - 1 });
            changed = true;
        }
        if (ClickRect(new Rectangle(x + seedBtnW + 6, y, seedBtnW, btnH), mouse, mousePressed))
        {
            planet.UpdateState(s => s with { Seed = s.Seed + 1 });
            changed = true;
        }
        if (ClickRect(new Rectangle(x + seedBtnW * 2 + 16, y, w - seedBtnW * 2 - 16, btnH), mouse, mousePressed))
        {
            planet.ResetDefaults();
            if (quadMode)
                quadtree.ResetDefaults();
            changed = true;
        }

        return changed;
    }

    public void Draw(
        int screenWidth,
        int screenHeight,
        PlanetFeature planet,
        QuadtreeFeature quadtree,
        CameraFeature camera)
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
        int sliderStep = panel.Height < 760 ? 40 : 46;

        bool quadMode = quadtree.Mode == PlanetRenderMode.Quadtree;
        Raylib.DrawText(quadMode ? "Quadcube Tweaks" : "Planet Tweaks", x, y, 20, new Color(238, 244, 255, 255));
        DrawButton(toggleBtn, "Hide [F2]", active: true, hovered: overToggle);
        Raylib.DrawLine(x, (int)panel.Y + 42, x + w, (int)panel.Y + 42, new Color(72, 110, 162, 180));

        y = (int)panel.Y + 52;
        PlanetParams p = planet.State;

        Rectangle modeBtn = new(x, y, w, 28);
        string modeLabel = quadMode ? "Mode: Quadtree [4]" : "Mode: SDF [4]";
        DrawButton(modeBtn, modeLabel, quadMode, PointInRect(mouse, modeBtn));
        y += 35;

        DrawSlider(SliderId.Frequency, "Frequency", p.Frequency.ToString("0.00", CultureInfo.InvariantCulture), x, ref y, w, sliderStep, p.Frequency, 0.40f, 4.00f, mouse);
        DrawSlider(SliderId.Relief, "Relief", $"{p.Amplitude.ToString("0.0", CultureInfo.InvariantCulture)} km", x, ref y, w, sliderStep, p.Amplitude, 1.0f, 30.0f, mouse);
        DrawSlider(SliderId.SeaLevel, "Sea Level", $"{p.SeaLevel.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)} km", x, ref y, w, sliderStep, p.SeaLevel, -4.0f, 4.0f, mouse);
        DrawSlider(SliderId.Atmosphere, "Atmosphere", $"{p.AtmosphereThickness.ToString("0", CultureInfo.InvariantCulture)} km", x, ref y, w, sliderStep, p.AtmosphereThickness, 20.0f, 250.0f, mouse);

        if (!quadMode)
        {
            DrawSlider(SliderId.CloudCoverage, "Clouds", $"{(p.CloudCoverage * 100f).ToString("0", CultureInfo.InvariantCulture)}%", x, ref y, w, sliderStep, p.CloudCoverage, 0.0f, 1.0f, mouse);
        }

        float sunDeg = ((p.LightAzimuth * (180f / MathF.PI)) % 360f + 360f) % 360f;
        DrawSlider(SliderId.SunAzimuth, "Sun Azimuth", $"{sunDeg.ToString("0", CultureInfo.InvariantCulture)} deg", x, ref y, w, sliderStep, sunDeg, 0.0f, 360.0f, mouse);

        float timeLog = MathF.Log2(Math.Clamp(planet.TimeScale, 0.125f, 64f));
        string timeText = planet.TimeScale >= 1f
            ? $"{planet.TimeScale.ToString("0.#", CultureInfo.InvariantCulture)}x"
            : $"{planet.TimeScale.ToString("0.###", CultureInfo.InvariantCulture)}x";
        DrawSlider(SliderId.TimeSpeed, "Time Speed", timeText, x, ref y, w, sliderStep, timeLog, -3.0f, 6.0f, mouse);

        float curFov = Math.Clamp(camera.ActivePose.FovDegrees, CameraPose.MinFov, 80f);
        float zoomFactor = MathF.Tan(42f * 0.5f * (MathF.PI / 180f)) / MathF.Tan(curFov * 0.5f * (MathF.PI / 180f));
        string zoomText = $"{zoomFactor.ToString("0.0", CultureInfo.InvariantCulture)}x ({curFov.ToString("0.#", CultureInfo.InvariantCulture)} deg)";
        DrawSlider(SliderId.CameraZoom, "Telephoto Zoom", zoomText, x, ref y, w, sliderStep, -MathF.Log2(curFov), -MathF.Log2(80f), -MathF.Log2(CameraPose.MinFov), mouse);

        if (quadMode)
        {
            QuadtreeParams q = quadtree.State;
            DrawSlider(SliderId.LodDepth, "LOD Max Depth", q.MaxDepth.ToString(CultureInfo.InvariantCulture), x, ref y, w, sliderStep, q.MaxDepth, 0f, QuadtreeParams.MaxAllowedDepth, mouse);
            DrawSlider(SliderId.LodFactor, "LOD Quad px", q.LodFactor.ToString("0", CultureInfo.InvariantCulture), x, ref y, w, sliderStep, q.LodFactor, 8f, 128f, mouse);
            DrawSlider(SliderId.PatchRes, "Patch Resolution", q.PatchResolution.ToString(CultureInfo.InvariantCulture), x, ref y, w, sliderStep, q.PatchResolution, 4f, 32f, mouse);
            DrawSlider(SliderId.SkirtDepth, "Skirt Depth", $"{q.SkirtDepthKm.ToString("0.0", CultureInfo.InvariantCulture)} km", x, ref y, w, sliderStep, q.SkirtDepthKm, 0f, 20f, mouse);
        }

        y += 6;

        int btnH = 28;
        int btnStep = 34;
        int halfW = (w - 8) / 2;

        Rectangle r1a = new(x, y, halfW, btnH);
        Rectangle r1b = new(x + halfW + 8, y, halfW, btnH);
        DrawButton(r1a, planet.TimeEnabled ? "Time: ON" : "Time: OFF", planet.TimeEnabled, PointInRect(mouse, r1a));
        DrawButton(r1b, camera.LockedToPlanet ? "Lock: ON" : "Lock: OFF", camera.LockedToPlanet, PointInRect(mouse, r1b));
        y += btnStep;

        bool atmoOn = p.GlowStrength > 0.01f;

        if (quadMode)
        {
            Rectangle rWire = new(x, y, halfW, btnH);
            Rectangle rAtmo = new(x + halfW + 8, y, halfW, btnH);
            DrawButton(rWire, quadtree.State.Wireframe ? "Wire: ON" : "Wire: OFF", quadtree.State.Wireframe, PointInRect(mouse, rWire));
            DrawButton(rAtmo, atmoOn ? "Atmo: ON" : "Atmo: OFF", atmoOn, PointInRect(mouse, rAtmo));
            y += btnStep;

            Rectangle rPal = new(x, y, halfW, btnH);
            Rectangle rNoise = new(x + halfW + 8, y, halfW, btnH);
            DrawButton(rPal, p.PaletteName, false, PointInRect(mouse, rPal));
            DrawButton(rNoise, p.NoiseType.ToString(), false, PointInRect(mouse, rNoise));
            y += btnStep;
        }
        else
        {
            Rectangle r2a = new(x, y, halfW, btnH);
            Rectangle r2b = new(x + halfW + 8, y, halfW, btnH);
            DrawButton(r2a, p.CloudsEnabled ? "Clouds: ON" : "Clouds: OFF", p.CloudsEnabled, PointInRect(mouse, r2a));
            DrawButton(r2b, atmoOn ? "Atmo: ON" : "Atmo: OFF", atmoOn, PointInRect(mouse, r2b));
            y += btnStep;

            Rectangle r3a = new(x, y, halfW, btnH);
            Rectangle r3b = new(x + halfW + 8, y, halfW, btnH);
            DrawButton(r3a, p.PaletteName, false, PointInRect(mouse, r3a));
            DrawButton(r3b, p.NoiseType.ToString(), false, PointInRect(mouse, r3b));
            y += btnStep;

            Rectangle r4a = new(x, y, halfW, btnH);
            Rectangle r4b = new(x + halfW + 8, y, halfW, btnH);
            string resLabel = planet.ResolutionMode switch
            {
                RenderResolutionMode.AlwaysHalf => "Res: Half",
                RenderResolutionMode.AlwaysFull => "Res: Full",
                _ => "Res: Auto",
            };
            DrawButton(r4a, resLabel, planet.ResolutionMode != RenderResolutionMode.Auto, PointInRect(mouse, r4a));
            DrawButton(r4b, $"Qual: {p.Quality}", false, PointInRect(mouse, r4b));
            y += btnStep;

            Rectangle r5Sun = new(x, y, halfW, btnH);
            Rectangle r5Moon = new(x + halfW + 8, y, halfW, btnH);
            bool trackSun = camera.TrackTarget == CameraTrackTarget.Sun;
            bool trackMoon = camera.TrackTarget == CameraTrackTarget.Moon;
            DrawButton(r5Sun, trackSun ? "Track Sun: ON" : "Track Sun", trackSun, PointInRect(mouse, r5Sun));
            DrawButton(r5Moon, trackMoon ? "Track Moon: ON" : "Track Moon", trackMoon, PointInRect(mouse, r5Moon));
            y += btnStep;

            Rectangle rEclipse = new(x, y, w, btnH);
            DrawButton(rEclipse, "Stage Solar Eclipse", false, PointInRect(mouse, rEclipse));
            y += btnStep;
        }

        int seedBtnW = 36;
        Rectangle rSeedMinus = new(x, y, seedBtnW, btnH);
        Rectangle rSeedPlus = new(x + seedBtnW + 6, y, seedBtnW, btnH);
        Rectangle rReset = new(x + seedBtnW * 2 + 16, y, w - seedBtnW * 2 - 16, btnH);
        DrawButton(rSeedMinus, "-", false, PointInRect(mouse, rSeedMinus));
        DrawButton(rSeedPlus, "+", false, PointInRect(mouse, rSeedPlus));
        DrawButton(rReset, $"Reset (Seed {p.Seed})", false, PointInRect(mouse, rReset));
    }

    static Rectangle GetToggleButtonRect(int screenWidth)
    {
        return new Rectangle(screenWidth - Margin - 118, Margin + 6, 110, 28);
    }

    static Rectangle GetPanelRect(int screenWidth, int screenHeight)
    {
        int height = Math.Min(screenHeight - Margin * 2, 780);
        return new Rectangle(screenWidth - SidebarWidth - Margin, Margin, SidebarWidth, height);
    }

    bool UpdateSlider(
        SliderId id,
        int x,
        ref int y,
        int width,
        int step,
        float current,
        float min,
        float max,
        Vector2 mouse,
        bool mousePressed,
        bool mouseDown,
        out float nextValue)
    {
        Rectangle trackHit = new(x - 4, y + 16, width + 8, 20);
        y += step;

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
        int step,
        float value,
        float min,
        float max,
        Vector2 mouse)
    {
        Raylib.DrawText(label, x, y, 16, new Color(204, 218, 238, 255));
        int valW = Raylib.MeasureText(valueText, 16);
        Raylib.DrawText(valueText, x + width - valW, y, 16, new Color(246, 216, 128, 255));

        int trackY = y + 23;
        float t = Math.Clamp((value - min) / MathF.Max(1e-5f, max - min), 0f, 1f);
        int fillW = (int)MathF.Round(width * t);
        int knobX = x + fillW;

        Rectangle hit = new(x - 4, y + 16, width + 8, 20);
        bool active = _activeSlider == id || PointInRect(mouse, hit);

        Raylib.DrawRectangle(x, trackY, width, 6, new Color(34, 48, 72, 255));
        Raylib.DrawRectangle(x, trackY, fillW, 6, active ? new Color(118, 186, 255, 255) : new Color(82, 146, 218, 255));
        Raylib.DrawCircle(knobX, trackY + 3, active ? 7.0f : 5.5f, new Color(238, 245, 255, 255));

        y += step;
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
