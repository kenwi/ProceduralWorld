using ProceduralWorld.App;
using Rayforge;
using Rayforge.Desktop;

// The desktop host is only configuration. The same ProceduralWorldGame class runs in the browser.
DesktopRunner.Run<ProceduralWorldGame>(new GameOptions
{
    Title = "ProceduralWorld - SDF Planet Generator",
    Width = 1280,
    Height = 720,
    ScaleMode = CanvasScaleMode.Fit,
    AssetMode = AssetMode.Bundled,
    EnableAudio = false,
});
