using Raylib_cs;

namespace ProceduralWorld.Features.Ui;

/// <summary>
/// Vertical slice rendering a toggleable F1 controls &amp; keyboard shortcuts GUI panel.
/// </summary>
public sealed class ControlsOverlay
{
    readonly record struct ShortcutEntry(string Key, string Description);

    static readonly ShortcutEntry[] CameraShortcuts =
    [
        new("Tab", "Switch Orbit / 6DOF Fly mode"),
        new("Enter", "Drop to 500m above surface (toggle return)"),
        new("V", "Lock / unlock camera to planet rotation"),
        new("U", "Lock view to Sun / Moon / Free"),
        new("Left Drag", "Orbit planet / 6DOF look"),
        new("Scroll", "Zoom distance / Fly speed"),
        new("Z / Ctrl+Scroll", "Telephoto zoom (42-2 deg FOV)"),
        new("Double Click", "Zoom in (Orbit)"),
        new("W / A / S / D", "Orbit rotate / 6DOF move"),
        new("Space / C", "Move up / down (6DOF)"),
        new("Q / E", "Zoom out/in (Orbit) / Roll (6DOF)"),
        new("Arrows", "Rotate / Look"),
        new("Shift / Ctrl", "Speed boost / Precision (6DOF)"),
        new("X / R", "Level horizon (6DOF) / Reset camera"),
    ];

    static readonly ShortcutEntry[] PlanetShortcuts =
    [
        new("T", "Enable / disable time (planet rotation)"),
        new("+ / -", "Double / halve time speed (0.125x-64x)"),
        new("N", "Next planet seed"),
        new("P", "Cycle biome palette"),
        new("Y", "Cycle noise type (Simplex/Perlin/Cell)"),
        new("[ / ]", "Decrease / increase terrain relief"),
        new(", / .", "Rotate sun azimuth"),
        new("G / M", "Toggle atmosphere / cloud layer"),
        new("L / K / O", "Soft shadows / Headlamp / DoF"),
        new("1 / 2 / 3", "SSAA / Quality / Res mode (Auto/Half/Full)"),
        new("4 / 5", "SDF↔Quadtree mode / Wireframe (quad)"),
        new("H", "Toggle full telemetry HUD"),
        new("F / F1 / F2", "Fullscreen / Controls / Tweaks sidebar"),
    ];

    public bool IsVisible { get; private set; }

    public bool HandleKeys()
    {
        if (Raylib.IsKeyPressed(KeyboardKey.F1))
        {
            IsVisible = !IsVisible;
            return true;
        }

        return false;
    }

    public void Draw(int screenWidth, int screenHeight)
    {
        if (!IsVisible)
            return;

        // Pick the largest crisp font size (preferring 20px = 2x Raylib bitmap font) that fits the viewport.
        int bodyFont = 20;
        int titleFont = 28;
        int sectionFont = 18;
        int footerFont = 18;
        int pad = 28;
        int keyGap = 18;
        int colGap = 44;

        MeasureLayout(
            bodyFont,
            sectionFont,
            pad,
            keyGap,
            colGap,
            out int leftKeyW,
            out int leftColW,
            out int rightKeyW,
            out int rightColW,
            out int boxW);

        if (boxW > screenWidth - 32)
        {
            bodyFont = 16;
            titleFont = 24;
            sectionFont = 15;
            footerFont = 15;
            pad = 22;
            keyGap = 14;
            colGap = 32;
            MeasureLayout(
                bodyFont,
                sectionFont,
                pad,
                keyGap,
                colGap,
                out leftKeyW,
                out leftColW,
                out rightKeyW,
                out rightColW,
                out boxW);
        }

        if (boxW > screenWidth - 24)
        {
            bodyFont = 13;
            titleFont = 20;
            sectionFont = 13;
            footerFont = 13;
            pad = 16;
            keyGap = 10;
            colGap = 24;
            MeasureLayout(
                bodyFont,
                sectionFont,
                pad,
                keyGap,
                colGap,
                out leftKeyW,
                out leftColW,
                out rightKeyW,
                out rightColW,
                out boxW);
        }

        int rowHeight = bodyFont + 10;
        int headerHeight = titleFont + 18;
        int sectionTitleHeight = sectionFont + 14;
        int footerHeight = footerFont + 18;
        int maxRows = Math.Max(CameraShortcuts.Length, PlanetShortcuts.Length);

        int boxH = pad + headerHeight + sectionTitleHeight + maxRows * rowHeight + footerHeight + pad;
        int x = (screenWidth - boxW) / 2;
        int y = (screenHeight - boxH) / 2;

        // Dim backdrop + translucent dark-glass panel
        Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color(4, 6, 12, 120));
        Raylib.DrawRectangle(x, y, boxW, boxH, new Color(11, 16, 28, 240));
        Raylib.DrawRectangleLines(x, y, boxW, boxH, new Color(98, 160, 232, 225));
        Raylib.DrawRectangleLines(x + 1, y + 1, boxW - 2, boxH - 2, new Color(42, 74, 116, 170));

        // Title bar
        Raylib.DrawText("Controls & Keyboard Shortcuts", x + pad, y + pad - 2, titleFont, new Color(238, 244, 255, 255));
        int dividerY = y + pad + titleFont + 10;
        Raylib.DrawLine(x + pad, dividerY, x + boxW - pad, dividerY, new Color(72, 110, 162, 190));

        int leftX = x + pad;
        int rightX = x + pad + leftColW + colGap;
        int bodyY = dividerY + 14;

        // Subtle vertical separator between columns
        int sepX = leftX + leftColW + colGap / 2;
        Raylib.DrawLine(sepX, bodyY, sepX, bodyY + sectionTitleHeight + maxRows * rowHeight - 6, new Color(56, 86, 128, 130));

        DrawColumn("CAMERA & NAVIGATION", CameraShortcuts, leftX, bodyY, leftKeyW + keyGap, sectionFont, bodyFont, rowHeight);
        DrawColumn("TIME, PLANET & RENDERING", PlanetShortcuts, rightX, bodyY, rightKeyW + keyGap, sectionFont, bodyFont, rowHeight);

        // Footer
        string footer = "Press F1 to close";
        int footerW = Raylib.MeasureText(footer, footerFont);
        Raylib.DrawText(footer, x + (boxW - footerW) / 2, y + boxH - pad - footerFont + 2, footerFont, new Color(148, 178, 214, 235));
    }

    static void MeasureLayout(
        int bodyFont,
        int sectionFont,
        int pad,
        int keyGap,
        int colGap,
        out int leftKeyW,
        out int leftColW,
        out int rightKeyW,
        out int rightColW,
        out int boxW)
    {
        MeasureColumn("CAMERA & NAVIGATION", CameraShortcuts, bodyFont, sectionFont, keyGap, out leftKeyW, out leftColW);
        MeasureColumn("TIME, PLANET & RENDERING", PlanetShortcuts, bodyFont, sectionFont, keyGap, out rightKeyW, out rightColW);
        boxW = pad * 2 + leftColW + colGap + rightColW;
    }

    static void MeasureColumn(
        string title,
        ShortcutEntry[] entries,
        int bodyFont,
        int sectionFont,
        int keyGap,
        out int maxKeyW,
        out int colW)
    {
        maxKeyW = 0;
        int maxDescW = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            maxKeyW = Math.Max(maxKeyW, Raylib.MeasureText(entries[i].Key, bodyFont));
            maxDescW = Math.Max(maxDescW, Raylib.MeasureText(entries[i].Description, bodyFont));
        }

        int titleW = Raylib.MeasureText(title, sectionFont);
        colW = Math.Max(titleW, maxKeyW + keyGap + maxDescW);
    }

    static void DrawColumn(
        string title,
        ShortcutEntry[] entries,
        int x,
        int y,
        int descOffset,
        int sectionFont,
        int bodyFont,
        int rowHeight)
    {
        Raylib.DrawText(title, x, y, sectionFont, new Color(132, 198, 255, 255));
        int rowY = y + sectionFont + 14;

        for (int i = 0; i < entries.Length; i++)
        {
            ShortcutEntry entry = entries[i];
            Raylib.DrawText(entry.Key, x, rowY, bodyFont, new Color(246, 216, 128, 255));
            Raylib.DrawText(entry.Description, x + descOffset, rowY, bodyFont, new Color(214, 224, 240, 255));
            rowY += rowHeight;
        }
    }
}
