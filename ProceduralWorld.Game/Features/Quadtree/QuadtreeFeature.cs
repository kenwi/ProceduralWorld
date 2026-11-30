using System.Globalization;
using ProceduralWorld.Features.Camera;
using ProceduralWorld.Features.Planet;
using Raylib_cs;

namespace ProceduralWorld.Features.Quadtree;

public enum PlanetRenderMode
{
    Sdf = 0,
    Quadtree = 1,
}

/// <summary>
/// Vertical slice owning quadcube rasterization state, LOD parameters, and draw/HUD for
/// the alternative planet rendering path.
/// </summary>
public sealed class QuadtreeFeature : IDisposable
{
    readonly QuadtreeRenderer _renderer = new();

    public PlanetRenderMode Mode { get; private set; } = PlanetRenderMode.Sdf;
    public QuadtreeParams State { get; private set; } = QuadtreeParams.Default;
    public bool IsAvailable => _renderer.IsAvailable;
    public int LeafCount => _renderer.LeafCount;
    public int MeshCacheCount => _renderer.MeshCacheCount;
    public bool HasFrameTime => _renderer.HasFrameTime;
    public double LastFrameMs => _renderer.LastFrameMs;
    public double LastBuildMs => _renderer.LastBuildMs;

    public void Load(bool isBrowser) => _renderer.Load(isBrowser);

    public void SetMode(PlanetRenderMode mode) => Mode = mode;

    public void CycleMode() =>
        Mode = Mode == PlanetRenderMode.Sdf ? PlanetRenderMode.Quadtree : PlanetRenderMode.Sdf;

    public void UpdateState(Func<QuadtreeParams, QuadtreeParams> updater) =>
        State = updater(State).Clamp();

    public void ResetDefaults() => State = QuadtreeParams.Default;

    public bool HandleKeys()
    {
        bool changed = false;
        if (Raylib.IsKeyPressed(KeyboardKey.Four))
        {
            CycleMode();
            changed = true;
        }
        if (Mode == PlanetRenderMode.Quadtree && Raylib.IsKeyPressed(KeyboardKey.Five))
        {
            State = State with { Wireframe = !State.Wireframe };
            changed = true;
        }
        return changed;
    }

    public void DrawCanvas(int width, int height, CameraPose pose, in PlanetParams planet)
    {
        if (!_renderer.IsAvailable)
        {
            Raylib.DrawText("Quadtree mode requires GPU shaders.", 24, 24, 20, Color.RayWhite);
            return;
        }

        _renderer.Draw(width, height, pose, planet, State);
    }

    public void DrawHudOverlay(int y)
    {
        if (Mode != PlanetRenderMode.Quadtree)
            return;

        int fps = Raylib.GetFPS();
        string wire = State.Wireframe ? " Wire" : string.Empty;
        string timing = HasFrameTime
            ? $"  {LastFrameMs.ToString("0.0", CultureInfo.InvariantCulture)} ms (build {LastBuildMs.ToString("0.0", CultureInfo.InvariantCulture)})"
            : string.Empty;
        string line =
            $"Quadcube LOD  depth {State.MaxDepth}  factor {State.LodFactor.ToString("0", CultureInfo.InvariantCulture)}  " +
            $"res {State.PatchResolution}  leaves {LeafCount}  cache {MeshCacheCount}{wire}{timing}  {fps} fps";
        Raylib.DrawText(line, 16, y, 20, new Color(172, 210, 168, 255));
        if (State.Wireframe)
            Raylib.DrawText("Wire colors: blue = coarse   red = fine (closer to camera = finer)", 16, y + 22, 18, new Color(160, 170, 190, 220));
    }

    public void Dispose() => _renderer.Dispose();
}
