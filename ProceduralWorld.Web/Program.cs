using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using ProceduralWorld.App;
using ProceduralWorld.Web;
using Rayforge;
using Rayforge.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The web host is only configuration. Game rules, assets and rendering belong in ProceduralWorld.Game.
builder.Services.AddRayforge<ProceduralWorldGame>(options =>
{
    options.Title = "ProceduralWorld - SDF Planet Generator";
    options.Width = 1280;
    options.Height = 720;
    options.ScaleMode = CanvasScaleMode.Fit;
    options.AssetMode = AssetMode.Bundled;
    options.EnableAudio = false;
    options.RequireUserGesture = false;
});

await builder.Build().RunAsync();
