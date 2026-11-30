# ProceduralWorld

A 1:1 Earth-scale procedural SDF planet renderer built with **.NET 11**, **Rayforge**, and **Raylib-cs**, running natively on Desktop and in the browser via Blazor WebAssembly (WebGL).

**Live Web Demo:** [https://kenwi.github.io/ProceduralWorld/](https://kenwi.github.io/ProceduralWorld/)

## Features

- **1:1 Earth-scale GPU SDF raymarching** - 6,371 km planet radius, 8.85 km mountain relief, and 110 km atmosphere (`1 unit = 1 km`), powered by FastNoiseLite (`OpenSimplex2`, `Perlin`, and `Cellular`).
- **Screen-space pixel-footprint LOD** - Adaptive ridged detail octaves fade in smoothly near the Nyquist pixel limit as you descend from orbit down to surface altitude, with grazing-ray acceleration and analytical ocean-sphere horizon fallback.
- **Physically-inspired atmosphere** - Single-scattering Rayleigh and Mie atmospheric scattering with a subtle blue limb from space and gentler aerial perspective over terrain.
- **Climate-zone biomes and polar ice caps** - Koppen / Hadley-cell biome distribution driven by latitude, elevation lapse rate, and moisture noise (tropical rainforest, subtropical deserts, temperate forests/steppe, boreal taiga, tundra, alpine snow, and polar pack ice), plus 5 selectable biome palettes (`Terran`, `Martian`, `Glacial`, `Volcanic`, `Alien`).
- **Orbit and 6DOF Fly cameras** - Smoothly accelerated Earth-centered Orbit camera, gimbal-lock-free 6DOF Fly camera with SDF-scaled speed, and an `Enter` 500m surface-drop toggle that aligns the camera with the local horizon and restores your previous pose on a second press.
- **Progressive rendering** - Half-resolution interactive previews while moving, idle frame caching, tiled full-resolution refinement, and optional `2x` / `4x` RGSS SSAA and depth of field.
- **Quadcube rasterization (experimental)** - Alternative mesh path using a 6-face quadcube with screen-space quadtree LOD, heightfield displacement matching the SDF noise, wireframe debug, and sidebar LOD controls (`4` toggles SDF / Quadtree).

## Controls

### Camera

| Key / Input | Action |
|---|---|
| `Tab` | Switch between **Orbit** and **6DOF Fly** modes |
| `Enter` | Drop to **500m above the surface** directly beneath the camera (aligned to horizon in 6DOF Fly); press again to return to previous mode and position |
| `V` | Lock / unlock camera position and orientation to the rotating planet (works in both Orbit and 6DOF Fly) |
| `Left Drag` | Orbit around planet center (Orbit) / Pitch & yaw look (6DOF Fly) |
| `Scroll Wheel` | Zoom distance (Orbit) / Adjust fly speed multiplier (6DOF Fly) |
| `Double Click` | Zoom in toward planet (Orbit) |
| `W / A / S / D` | Orbit pitch & yaw (Orbit) / Move forward, left, back, right (6DOF Fly) |
| `Space / C` | Move up / down (6DOF Fly) |
| `Q / E` | Zoom out / in (Orbit) / Roll left / right (6DOF Fly) |
| `Arrow Keys` | Orbit pitch & yaw (Orbit) / Pitch & yaw look (6DOF Fly) |
| `Shift / Ctrl` | Speed boost / slow precision (6DOF Fly) |
| `X` | Level horizon (6DOF Fly) |
| `R` | Reset camera |

### Planet, Rendering & UI

| Key | Action |
|---|---|
| `H` | Toggle full HUD (starts hidden with altitude readout only) |
| `F1` | Toggle controls & keyboard shortcuts GUI box |
| `F2` | Toggle interactive parameter tweaks sidebar |
| `N` | Next planet seed |
| `P` | Cycle biome palette (`Terran`, `Martian`, `Glacial`, `Volcanic`, `Alien`, `Moon`) |
| `T` | Toggle time / planet rotation |
| `+` / `-` | Double / halve time speed (`0.125x` to `64x`) |
| `Y` | Cycle noise type (`OpenSimplex2`, `Perlin`, `Cellular`) |
| `[` / `]` | Decrease / increase terrain relief amplitude |
| `,` / `.` | Rotate sun azimuth |
| `G` | Toggle Rayleigh / Mie atmosphere |
| `M` | Toggle procedural cloud layer and cloud shadows |
| `L` | Toggle soft shadows |
| `K` | Toggle camera headlamp |
| `O` | Toggle depth of field |
| `1` | Cycle SSAA (`Off`, `2x`, `4x`) |
| `2` | Cycle quality tier (`Fast`, `Balanced`, `High`) |
| `3` | Cycle resolution mode (`Auto`, `HalfRes` no switchover, `FullRes`) |
| `4` | Toggle render mode (`SDF` raymarch / `Quadtree` raster) |
| `5` | Toggle quadtree wireframe (Quadtree mode) |
| `F` | Toggle fullscreen |
| `Esc` | Quit (Desktop) |

## Architecture

The project follows a **Vertical Slice Architecture** inside the portable `ProceduralWorld.Game` library, shared by thin Desktop and WebAssembly hosts:

```text
ProceduralWorld/
├── ProceduralWorld.Game/           # Portable .NET 11 game library
│   ├── App/
│   │   └── ProceduralWorldGame.cs  # Rayforge GameBase entry point
│   └── Features/
│       ├── Camera/                 # OrbitCamera, FlyCamera, CameraPose, CameraFeature
│       ├── Coloring/               # Biome palettes and GPU LUT texture
│       ├── Planet/                 # PlanetParams, PlanetMath, PlanetRenderer, PlanetFeature, GLSL shaders
│       ├── Quadtree/               # Quadcube LOD, mesh builder, raster shaders, QuadtreeFeature
│       └── Rendering/              # ShaderLoader (Desktop GLSL 330 / WebGL ES 1.00), SSAA resolve
├── ProceduralWorld.Desktop/        # Native desktop Rayforge host
├── ProceduralWorld.Web/            # Blazor WebAssembly host
└── .github/workflows/
    └── deploy-pages.yml            # CI build & deploy to GitHub Pages
```

## Running Locally

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/)
- For WebAssembly builds: `dotnet workload install wasm-tools`

### Desktop

```bash
dotnet run --project ProceduralWorld.Desktop/ProceduralWorld.Desktop.csproj
```

### Web (Blazor WebAssembly)

```bash
dotnet run --project ProceduralWorld.Web/ProceduralWorld.Web.csproj
```

### Release Web Publish

```bash
dotnet publish ProceduralWorld.Web/ProceduralWorld.Web.csproj -c Release -o artifacts/web
```

## Deployment

Pushes to `master` automatically build `ProceduralWorld.Web` in `Release` mode via `.github/workflows/deploy-pages.yml` and publish the static Blazor WebAssembly output to GitHub Pages.
