using System.Numerics;
using ProceduralWorld.Features.Coloring;
using ProceduralWorld.Features.Planet;
using Raylib_cs;

namespace ProceduralWorld.Features.Quadtree;

/// <summary>
/// Builds a displaced spherical mesh for one quadcube leaf patch, including
/// optional vertical skirts to hide cracks between adjacent LOD levels.
/// </summary>
public static class QuadtreeMeshBuilder
{
    // Heat map by subdivision depth (L0..L16): blue = coarse / far, red-white = fine / near.
    static readonly Color[] LodColors =
    [
        new Color(40, 80, 220, 255),   // L0 coarse
        new Color(40, 125, 255, 255),  // L1
        new Color(40, 185, 240, 255),  // L2
        new Color(40, 220, 190, 255),  // L3
        new Color(60, 230, 110, 255),  // L4
        new Color(145, 235, 55, 255),  // L5
        new Color(220, 225, 40, 255),  // L6
        new Color(250, 185, 40, 255),  // L7
        new Color(255, 130, 40, 255),  // L8
        new Color(255, 80, 40, 255),   // L9
        new Color(255, 45, 70, 255),   // L10
        new Color(255, 45, 135, 255),  // L11
        new Color(235, 70, 215, 255),  // L12
        new Color(195, 110, 255, 255), // L13
        new Color(185, 165, 255, 255), // L14
        new Color(225, 215, 255, 255), // L15
        new Color(255, 255, 255, 255), // L16 finest
    ];

    public static Mesh Build(in QuadPatchId patch, in PlanetParams planet, in QuadtreeParams qt)
    {
        QuadtreeParams p = qt.Clamp();
        int res = p.PatchResolution;
        int grid = res + 1;
        bool skirts = p.SkirtDepthKm > 1e-4f;

        int interiorVerts = grid * grid;
        int skirtVerts = skirts ? grid * 4 : 0;
        int vertexCount = interiorVerts + skirtVerts;

        int interiorTris = res * res * 2;
        int skirtTris = skirts ? res * 4 * 2 : 0;
        int triangleCount = interiorTris + skirtTris;

        var mesh = new Mesh(vertexCount, triangleCount);
        mesh.AllocVertices();
        mesh.AllocNormals();
        mesh.AllocTexCoords();
        mesh.AllocColors();
        mesh.AllocIndices();

        Span<Vector3> positions = mesh.VerticesAs<Vector3>();
        Span<Vector3> normals = mesh.NormalsAs<Vector3>();
        Span<Vector2> uvs = mesh.TexCoordsAs<Vector2>();
        Span<Color> colors = mesh.ColorsAs<Color>();
        Span<ushort> indices = mesh.IndicesAs<ushort>();

        Color lodColor = LodColors[Math.Clamp(patch.Level, 0, LodColors.Length - 1)];
        double size = 2.0 / (1 << patch.Level);
        double u0 = -1.0 + patch.X * size;
        double v0 = -1.0 + patch.Y * size;
        float amp = MathF.Max(0.001f, MathF.Abs(planet.Amplitude));
        double normalEps = Math.Clamp((size / res) * 0.45, 2e-6, 1e-3);

        // Interior vertices
        for (int j = 0; j < grid; j++)
        {
            double tv = j / (double)res;
            double v = v0 + tv * size;
            for (int i = 0; i < grid; i++)
            {
                double tu = i / (double)res;
                double u = u0 + tu * size;
                int idx = j * grid + i;
                WriteSurfaceVertex(idx, patch.Face, u, v, normalEps, planet, amp, lodColor, positions, normals, uvs, colors);
            }
        }

        int indexCursor = 0;
        for (int j = 0; j < res; j++)
        {
            for (int i = 0; i < res; i++)
            {
                ushort a = (ushort)(j * grid + i);
                ushort b = (ushort)(a + 1);
                ushort c = (ushort)(a + grid);
                ushort d = (ushort)(c + 1);

                // CCW when viewed from outside so GL front faces point outward
                indices[indexCursor++] = a;
                indices[indexCursor++] = b;
                indices[indexCursor++] = c;
                indices[indexCursor++] = b;
                indices[indexCursor++] = d;
                indices[indexCursor++] = c;
            }
        }

        if (skirts)
        {
            // Scale skirt depth down gracefully on tiny high-LOD patches so skirts
            // never dwarf the patch itself, while respecting the user's max depth.
            float patchArcKm = (float)(size * planet.Radius);
            float effectiveSkirtKm = MathF.Min(p.SkirtDepthKm, MathF.Max(0.01f, patchArcKm * 0.15f));
            int skirtBase = interiorVerts;

            // Order: -V edge, +V edge, -U edge, +U edge
            for (int edge = 0; edge < 4; edge++)
            {
                for (int i = 0; i < grid; i++)
                {
                    int surfaceIdx = edge switch
                    {
                        0 => i,
                        1 => (grid - 1) * grid + i,
                        2 => i * grid,
                        _ => i * grid + (grid - 1),
                    };

                    int skirtIdx = skirtBase + edge * grid + i;
                    Vector3 surfPos = positions[surfaceIdx];
                    float surfR = surfPos.Length();
                    Vector3 dir = surfR > 1e-4f ? surfPos / surfR : Vector3.UnitY;
                    float skirtR = MathF.Max(planet.Radius * 0.5f, surfR - effectiveSkirtKm);

                    positions[skirtIdx] = dir * skirtR;
                    normals[skirtIdx] = normals[surfaceIdx];
                    uvs[skirtIdx] = uvs[surfaceIdx];
                    colors[skirtIdx] = lodColor;
                }

                for (int i = 0; i < res; i++)
                {
                    int surfaceA = edge switch
                    {
                        0 => i,
                        1 => (grid - 1) * grid + i,
                        2 => i * grid,
                        _ => i * grid + (grid - 1),
                    };
                    int surfaceB = edge switch
                    {
                        0 => i + 1,
                        1 => (grid - 1) * grid + i + 1,
                        2 => (i + 1) * grid,
                        _ => (i + 1) * grid + (grid - 1),
                    };
                    ushort sa = (ushort)surfaceA;
                    ushort sb = (ushort)surfaceB;
                    ushort ka = (ushort)(skirtBase + edge * grid + i);
                    ushort kb = (ushort)(ka + 1);

                    // Outward CCW skirt quads
                    if (edge is 0 or 3)
                    {
                        indices[indexCursor++] = sa;
                        indices[indexCursor++] = ka;
                        indices[indexCursor++] = sb;
                        indices[indexCursor++] = sb;
                        indices[indexCursor++] = ka;
                        indices[indexCursor++] = kb;
                    }
                    else
                    {
                        indices[indexCursor++] = sa;
                        indices[indexCursor++] = sb;
                        indices[indexCursor++] = ka;
                        indices[indexCursor++] = sb;
                        indices[indexCursor++] = kb;
                        indices[indexCursor++] = ka;
                    }
                }
            }
        }

        Raylib.UploadMesh(ref mesh, false);
        return mesh;
    }

    static void WriteSurfaceVertex(
        int idx,
        CubeFace face,
        double u,
        double v,
        double eps,
        in PlanetParams planet,
        float ampRange,
        Color lodColor,
        Span<Vector3> positions,
        Span<Vector3> normals,
        Span<Vector2> uvs,
        Span<Color> colors)
    {
        Vector3 dir = CubeFaceMath.UvToSphere(face, u, v);
        float height = PlanetMath.EvaluateTerrainHeightKm(dir, planet);
        bool isOcean = planet.PaletteIndex != Palette.MoonIndex && height <= planet.SeaLevel;
        float radius = isOcean ? planet.Radius + planet.SeaLevel : planet.Radius + height;
        positions[idx] = dir * radius;

        if (isOcean)
        {
            normals[idx] = dir;
        }
        else
        {
            // Central-difference normal in face UV space scaled to vertex spacing
            Vector3 dU0 = CubeFaceMath.UvToSphere(face, u - eps, v);
            Vector3 dU1 = CubeFaceMath.UvToSphere(face, u + eps, v);
            Vector3 dV0 = CubeFaceMath.UvToSphere(face, u, v - eps);
            Vector3 dV1 = CubeFaceMath.UvToSphere(face, u, v + eps);

            Vector3 pU0 = dU0 * PlanetMath.EvaluateSurfaceRadius(dU0, planet);
            Vector3 pU1 = dU1 * PlanetMath.EvaluateSurfaceRadius(dU1, planet);
            Vector3 pV0 = dV0 * PlanetMath.EvaluateSurfaceRadius(dV0, planet);
            Vector3 pV1 = dV1 * PlanetMath.EvaluateSurfaceRadius(dV1, planet);

            Vector3 n = Vector3.Cross(pU1 - pU0, pV1 - pV0);
            float nLenSq = n.LengthSquared();
            if (nLenSq > 1e-10f)
            {
                n /= MathF.Sqrt(nLenSq);
                if (Vector3.Dot(n, dir) < 0f)
                    n = -n;
                normals[idx] = n;
            }
            else
            {
                normals[idx] = dir;
            }
        }

        // Match planet.frag's normalized elevation encoding:
        // Ocean in [0.04, 0.47], land in [0.50, 1.0], coastline threshold at 0.48.
        float elev;
        if (planet.PaletteIndex == Palette.MoonIndex)
        {
            elev = Math.Clamp(height / (ampRange * 2.0f) + 0.5f, 0f, 1f);
        }
        else if (isOcean)
        {
            float depth = Math.Clamp((planet.SeaLevel - height) / ampRange, 0f, 1f);
            elev = 0.47f + (0.04f - 0.47f) * depth;
        }
        else
        {
            elev = Math.Clamp((height - planet.SeaLevel) / (ampRange * 2.0f) + 0.5f, 0f, 1f);
        }

        float lat = MathF.Asin(Math.Clamp(MathF.Abs(dir.Y), 0f, 1f)) / (MathF.PI * 0.5f);
        uvs[idx] = new Vector2(elev, lat);
        colors[idx] = lodColor;
    }
}
