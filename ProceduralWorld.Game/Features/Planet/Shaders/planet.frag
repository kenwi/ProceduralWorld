in vec2 fragTexCoord;
out vec4 finalColor;

uniform vec2 resolution;
uniform vec2 subpixelOffset;
uniform vec2 lensJitter;
uniform float dofAperture;
uniform float dofFocusDist;

uniform vec3 camPos;
uniform vec3 camForward;
uniform vec3 camRight;
uniform vec3 camUp;
uniform float tanHalfFov;

uniform int planetSeed;
uniform float planetRadius;
uniform float planetRotation;
uniform int noiseType;
uniform float noiseFrequency;
uniform int noiseOctaves;
uniform float noiseLacunarity;
uniform float noiseGain;
uniform float terrainAmplitude;
uniform float seaLevel;
uniform float boundingRadius;
uniform int qualityTier;
uniform int finalQuality;

uniform float lightAzimuth;
uniform float lightElevation;
uniform int softShadows;
uniform int headlamp;
uniform float aoStrength;
uniform float fogDensity;
uniform float roughness;
uniform float metallic;
uniform float glowStrength;
uniform int cloudsEnabled;
uniform float cloudCoverage;
uniform vec3 moonPos;
uniform float moonRadius;

uniform sampler2D paletteLut;
uniform int paletteIndex;

const float PALETTE_COUNT = 6.0;
const float PI = 3.14159265359;

// Per-pixel noise parameters initialized once in main()
vec3 gSeedOffset;
int gBaseOctaves;
float gRotCos;
float gRotSin;
float gMaxTerrainR;
float gMinTerrainR;

vec3 toPlanetLocal(vec3 dir)
{
    return vec3(dir.x * gRotCos - dir.z * gRotSin, dir.y, dir.x * gRotSin + dir.z * gRotCos);
}

vec3 samplePalette(float t)
{
    float u = clamp(t, 0.0, 1.0);
    float v = (float(paletteIndex) + 0.5) / PALETTE_COUNT;
    return texture(paletteLut, vec2(u, v)).rgb;
}

vec2 intersectSphere(vec3 ro, vec3 rd, float radius)
{
    float b = dot(ro, rd);
    float c = dot(ro, ro) - radius * radius;
    float h = b * b - c;
    if (h < 0.0) return vec2(-1.0);
    h = sqrt(h);
    return vec2(-b - h, -b + h);
}

// --- Lean branchless GPU 3D noise (replaces FastNoiseLite.glsl for lower register pressure) ---

vec4 permute(vec4 x) { return mod(((x * 34.0) + 1.0) * x, 289.0); }
vec4 taylorInvSqrt(vec4 r) { return 1.79284291400159 - 0.85373472095314 * r; }

// Branchless 3D Simplex noise (Ashima / Gustavson), returns roughly [-1, 1]
float simplex3D(vec3 v)
{
    const vec2 C = vec2(1.0 / 6.0, 1.0 / 3.0);
    const vec4 D = vec4(0.0, 0.5, 1.0, 2.0);

    vec3 i  = floor(v + dot(v, C.yyy));
    vec3 x0 = v - i + dot(i, C.xxx);

    vec3 g = step(x0.yzx, x0.xyz);
    vec3 l = 1.0 - g;
    vec3 i1 = min(g.xyz, l.zxy);
    vec3 i2 = max(g.xyz, l.zxy);

    vec3 x1 = x0 - i1 + C.xxx;
    vec3 x2 = x0 - i2 + C.yyy;
    vec3 x3 = x0 - D.yyy;

    i = mod(i, 289.0);
    vec4 p = permute(permute(permute(
        i.z + vec4(0.0, i1.z, i2.z, 1.0))
        + i.y + vec4(0.0, i1.y, i2.y, 1.0))
        + i.x + vec4(0.0, i1.x, i2.x, 1.0));

    float n_ = 1.0 / 7.0;
    vec3 ns = n_ * D.wyz - D.xzx;

    vec4 j = p - 49.0 * floor(p * ns.z * ns.z);
    vec4 x_ = floor(j * ns.z);
    vec4 y_ = floor(j - 7.0 * x_);

    vec4 x = x_ * ns.x + ns.yyyy;
    vec4 y = y_ * ns.x + ns.yyyy;
    vec4 h = 1.0 - abs(x) - abs(y);

    vec4 b0 = vec4(x.xy, y.xy);
    vec4 b1 = vec4(x.zw, y.zw);

    vec4 s0 = floor(b0) * 2.0 + 1.0;
    vec4 s1 = floor(b1) * 2.0 + 1.0;
    vec4 sh = -step(h, vec4(0.0));

    vec4 a0 = b0.xzyw + s0.xzyw * sh.xxyy;
    vec4 a1 = b1.xzyw + s1.xzyw * sh.zzww;

    vec3 p0 = vec3(a0.xy, h.x);
    vec3 p1 = vec3(a0.zw, h.y);
    vec3 p2 = vec3(a1.xy, h.z);
    vec3 p3 = vec3(a1.zw, h.w);

    vec4 norm = taylorInvSqrt(vec4(dot(p0, p0), dot(p1, p1), dot(p2, p2), dot(p3, p3)));
    p0 *= norm.x;
    p1 *= norm.y;
    p2 *= norm.z;
    p3 *= norm.w;

    vec4 m = max(0.6 - vec4(dot(x0, x0), dot(x1, x1), dot(x2, x2), dot(x3, x3)), 0.0);
    m = m * m;
    return 42.0 * dot(m * m, vec4(dot(p0, x0), dot(p1, x1), dot(p2, x2), dot(p3, x3)));
}

float hash31(vec3 p)
{
    p = fract(p * 0.1031);
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

vec3 hash33(vec3 p)
{
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.xxy + p.yxx) * p.zyx);
}

float perlinNoise3D(vec3 p)
{
    vec3 i = floor(p);
    vec3 f = fract(p);
    vec3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

    float n000 = hash31(i + vec3(0.0, 0.0, 0.0));
    float n100 = hash31(i + vec3(1.0, 0.0, 0.0));
    float n010 = hash31(i + vec3(0.0, 1.0, 0.0));
    float n110 = hash31(i + vec3(1.0, 1.0, 0.0));
    float n001 = hash31(i + vec3(0.0, 0.0, 1.0));
    float n101 = hash31(i + vec3(1.0, 0.0, 1.0));
    float n011 = hash31(i + vec3(0.0, 1.0, 1.0));
    float n111 = hash31(i + vec3(1.0, 1.0, 1.0));

    float nx00 = mix(n000, n100, u.x);
    float nx10 = mix(n010, n110, u.x);
    float nx01 = mix(n001, n101, u.x);
    float nx11 = mix(n011, n111, u.x);
    float nxy0 = mix(nx00, nx10, u.y);
    float nxy1 = mix(nx01, nx11, u.y);
    return mix(nxy0, nxy1, u.z) * 2.0 - 1.0;
}

float cellularNoise3D(vec3 p)
{
    vec3 i = floor(p);
    vec3 f = fract(p);
    float minDist = 8.0;
    for (int z = -1; z <= 1; z++)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                vec3 neighbor = vec3(float(x), float(y), float(z));
                vec3 pt = hash33(i + neighbor);
                vec3 diff = neighbor + pt - f;
                minDist = min(minDist, dot(diff, diff));
            }
        }
    }
    return 1.0 - clamp(sqrt(minDist) * 1.4, 0.0, 2.0);
}

float sampleNoiseSingle3D(vec3 p)
{
    if (noiseType == 1) return perlinNoise3D(p);
    if (noiseType == 2) return cellularNoise3D(p);
    return simplex3D(p);
}

float fbmNoise3D(vec3 dir)
{
    vec3 p = dir * noiseFrequency + gSeedOffset;
    float sum = 0.0;
    float amp = 0.5;
    float ampNorm = 0.0;
    for (int i = 0; i < 8; i++)
    {
        if (i >= gBaseOctaves) break;
        sum += sampleNoiseSingle3D(p) * amp;
        ampNorm += amp;
        p = p * noiseLacunarity + vec3(13.7, -7.3, 5.1);
        amp *= noiseGain;
    }
    return sum / max(0.001, ampNorm);
}

void initPlanetNoise(int octaves)
{
    gBaseOctaves = clamp(octaves, 1, 8);
    gRotCos = cos(planetRotation);
    gRotSin = sin(planetRotation);
    float s = float(planetSeed);
    gSeedOffset = vec3(
        mod(s * 17.137, 251.0),
        mod(s * 31.293, 251.0),
        mod(s * 47.419, 251.0));
}

// Multi-scale geological relief: tectonic mountain ranges (15-150 km), rolling foothills (2-10 km),
// and local rocky crags (0.8-2 km) faded smoothly by screen-space Nyquist pixel footprint.
float evalDetailNoise(vec3 dir, float camDist, float baseH)
{
    // World-space size of one vertical pixel at camDist
    float pixelSize = (max(0.01, camDist) * tanHalfFov * 2.0) / max(1.0, resolution.y);

    // Smoothly ramp relief from coastline inland (keeps oceans clean and beaches natural)
    float landMask = (paletteIndex == 5)
        ? 1.0
        : smoothstep(seaLevel - terrainAmplitude * 0.12, seaLevel + terrainAmplitude * 0.14, baseH);
    if (landMask <= 0.001)
        return 0.0;

    // Regional tectonic belt mask: ~25% of land forms dramatic mountain ranges, ~75% is gentle plains & rolling hills
    float beltN = sampleNoiseSingle3D(dir * 6.0 + gSeedOffset * 0.73 + vec3(11.4, -6.8, 19.2));
    float mountainBelt = smoothstep(0.18, 0.62, beltN);
    float rangeWeight = mix(0.03, 0.85, mountainBelt);
    float hillWeight = mix(0.20, 0.78, mountainBelt);

    float sum = 0.0;
    vec3 detailOffset = gSeedOffset + vec3(29.3, -19.7, 41.1);
    int maxDetailOct = finalQuality == 1 ? 6 : 4;
    float minPx = finalQuality == 1 ? 2.5 : 4.0;
    float fullPx = finalQuality == 1 ? 10.0 : 14.0;

    float freq = 220.0;
    float amp = 0.17;
    for (int i = 0; i < 6; i++)
    {
        if (i >= maxDetailOct)
            break;

        float wavelength = (6.2831853 * planetRadius) / freq;
        float pxSpan = wavelength / max(1e-5, pixelSize);
        float fade = smoothstep(minPx, fullPx, pxSpan);
        if (fade <= 0.001)
            break;

        vec3 sp = dir * freq + detailOffset + vec3(float(i) * 11.3, float(i) * 7.9, float(i) * 5.7);
        float n = sampleNoiseSingle3D(sp);
        float ridged = 1.0 - abs(n);
        float peak = ridged * ridged;

        float shaped = (i < 2)
            ? (peak * 1.05 - 0.25) * rangeWeight
            : mix(n * 0.55, peak * 0.90 - 0.30, 0.35) * hillWeight;
        sum += shaped * amp * fade;

        freq *= 2.85;
        amp *= 0.44;
    }

    return sum * landMask;
}

// Single 3D Voronoi impact-crater layer with flat-bottomed bowl, raised ejecta rim, and optional central peak
float craterLayer(vec3 p, float density, float centralPeak)
{
    vec3 i = floor(p);
    vec3 f = fract(p);
    float disp = 0.0;

    for (int z = -1; z <= 1; z++)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                vec3 n = vec3(float(x), float(y), float(z));
                vec3 rnd = hash33(i + n);
                if (rnd.x > density)
                    continue;
                vec3 center = n + rnd;
                float d = length(center - f);
                float radius = mix(0.28, 0.56, rnd.y);
                float r = d / radius;
                if (r < 1.0)
                {
                    float bowl = max(-0.72, r * r * 1.45 - 1.0);
                    float rim = 0.28 * exp(-pow((r - 0.80) / 0.13, 2.0));
                    float peak = centralPeak * exp(-r * r * 36.0);
                    float edge = 1.0 - smoothstep(0.86, 1.0, r);
                    disp += (bowl + rim + peak) * edge;
                }
            }
        }
    }
    return disp;
}

// Multi-scale pixel-footprint LOD impact craters for the Moon preset (paletteIndex == 5)
float evalLunarCraters(vec3 dir, float camDist)
{
    float pixelSize = (max(0.01, camDist) * tanHalfFov * 2.0) / max(1.0, resolution.y);
    vec3 off = gSeedOffset * 0.5;

    // Large ancient impact basins (always visible from space)
    float sum = craterLayer(dir * 4.2 + off, 0.44, 0.22) * 0.36;

    // Medium Tycho/Copernicus craters
    float w2 = (6.2831853 * planetRadius) / 11.5;
    float f2 = smoothstep(2.5, 10.0, w2 / max(1e-5, pixelSize));
    if (f2 > 0.001)
        sum += craterLayer(dir * 11.5 + off * 1.7 + vec3(13.1, -7.4, 5.2), 0.55, 0.12) * 0.18 * f2;

    // Small craters
    float w3 = (6.2831853 * planetRadius) / 28.0;
    float f3 = smoothstep(2.5, 10.0, w3 / max(1e-5, pixelSize));
    if (f3 > 0.001)
        sum += craterLayer(dir * 28.0 - off * 1.3 + vec3(-9.2, 17.6, 3.8), 0.58, 0.0) * 0.08 * f3;

    // Close-up pockmarks
    if (finalQuality == 1)
    {
        float w4 = (6.2831853 * planetRadius) / 72.0;
        float f4 = smoothstep(2.5, 10.0, w4 / max(1e-5, pixelSize));
        if (f4 > 0.001)
            sum += craterLayer(dir * 72.0 + off * 2.1 + vec3(4.5, -19.2, 11.7), 0.55, 0.0) * 0.035 * f4;
    }

    return sum;
}

// Returns vec2(signedDistance, normalizedElevation in [0, 1])
vec2 planetSdf(vec3 p)
{
    float r = length(p);
    if (r < 1e-4)
        return vec2(-planetRadius, 0.0);

    vec3 dir = toPlanetLocal(p / r);
    float baseN = fbmNoise3D(dir);
    float camDist = length(p - camPos);

    float detailN;
    if (paletteIndex == 5)
    {
        // Flatten low basaltic maria basins and superimpose multi-scale lunar impact craters
        baseN = mix(baseN, -0.34, smoothstep(-0.12, -0.46, baseN) * 0.62);
        detailN = evalLunarCraters(dir, camDist) + evalDetailNoise(dir, camDist, baseN * terrainAmplitude) * 0.35;
    }
    else
    {
        // Only evaluate LOD mountain/hill relief near/above land (skip over deep ocean)
        float baseH = baseN * terrainAmplitude;
        detailN = (baseH > seaLevel - terrainAmplitude * 0.14)
            ? evalDetailNoise(dir, camDist, baseH)
            : 0.0;
    }

    float terrainH = (baseN + detailN) * terrainAmplitude;
    float oceanR = planetRadius + seaLevel;
    float landR = planetRadius + terrainH;

    float surfaceR = max(oceanR, landR);
    float stepScale = (camDist < 200.0) ? 0.44 : ((camDist < planetRadius * 0.25) ? 0.56 : 0.72);
    float d = (r - surfaceR) * stepScale;

    float elev;
    if (paletteIndex == 5)
    {
        elev = clamp(terrainH / max(0.001, terrainAmplitude * 2.0) + 0.5, 0.0, 1.0);
    }
    else if (landR < oceanR)
    {
        float depth = clamp((oceanR - landR) / max(0.001, terrainAmplitude), 0.0, 1.0);
        elev = mix(0.47, 0.04, depth);
    }
    else
    {
        elev = clamp((terrainH - seaLevel) / max(0.001, terrainAmplitude * 2.0) + 0.5, 0.0, 1.0);
    }
    return vec2(d, elev);
}

vec3 calcNormal(vec3 p, float eps)
{
    vec2 e = vec2(1.0, -1.0) * 0.5773 * eps;
    return normalize(
        e.xyy * planetSdf(p + e.xyy).x +
        e.yyx * planetSdf(p + e.yyx).x +
        e.yxy * planetSdf(p + e.yxy).x +
        e.xxx * planetSdf(p + e.xxx).x);
}

float calcSoftShadow(vec3 ro, vec3 rd, float tMin, float tMax)
{
    float res = 1.0;
    float t = tMin;
    float minStep = max(0.02, terrainAmplitude * 0.04);
    float maxStep = max(0.25, terrainAmplitude * 0.85);
    float hitTol = min(tMin * 0.25, max(0.002, terrainAmplitude * 0.001));
    for (int i = 0; i < 16; i++)
    {
        vec3 p = ro + rd * t;
        if (length(p) > gMaxTerrainR + terrainAmplitude * 0.25) break;
        float h = planetSdf(p).x;
        if (h < hitTol) return 0.0;
        res = min(res, 10.0 * h / t);
        t += clamp(h, minStep, maxStep);
        if (t > tMax) break;
    }
    return clamp(res, 0.0, 1.0);
}

float calcAo(vec3 pos, vec3 nor)
{
    float occ = 0.0;
    float sca = 1.0;
    float ampScale = max(0.05, terrainAmplitude);
    for (int i = 0; i < 4; i++)
    {
        float h = ampScale * (0.04 + 0.35 * float(i) / 3.0);
        float d = planetSdf(pos + h * nor).x;
        occ += ((h - d) / ampScale) * sca;
        sca *= 0.72;
    }
    return clamp(1.0 - 0.55 * occ * aoStrength, 0.15, 1.0);
}

vec3 starSpectralColor(float t)
{
    // Realistic stellar color temperatures: O/B blue-white -> A/F white -> G yellow -> K/M orange-amber
    vec3 colOB = vec3(0.66, 0.80, 1.00);
    vec3 colAF = vec3(0.96, 0.98, 1.00);
    vec3 colG  = vec3(1.00, 0.92, 0.74);
    vec3 colKM = vec3(1.00, 0.70, 0.44);

    if (t < 0.25) return mix(colOB, colAF, t / 0.25);
    if (t < 0.62) return mix(colAF, colG, (t - 0.25) / 0.37);
    return mix(colG, colKM, (t - 0.62) / 0.38);
}

vec3 starLayer(vec3 rd, float scale, float threshold, float maxRadius, float brightness)
{
    vec3 p = rd * scale;
    vec3 cell = floor(p);
    vec3 f = fract(p) - 0.5;
    vec3 rnd = hash33(cell);
    if (rnd.x < threshold)
        return vec3(0.0);

    vec3 jitter = (rnd - 0.5) * 0.58;
    float d = length(f - jitter);
    float mag = (rnd.x - threshold) / (1.0 - threshold);
    float radius = mix(maxRadius * 0.45, maxRadius, mag);
    float spot = smoothstep(radius, 0.0, d);
    spot = spot * spot;

    vec3 specCol = starSpectralColor(rnd.y);
    return specCol * spot * mix(0.28, 1.0, mag * mag) * brightness;
}

vec3 renderSpaceBackground(vec3 rd)
{
    vec3 col = vec3(0.00025, 0.0004, 0.0009);

    // Tilted Milky Way galactic band (~60 deg inclination) with delicate star-dust filaments & dark rift
    vec3 galPole = normalize(vec3(0.42, 0.50, 0.76));
    float galLat = dot(rd, galPole);
    float bandWide = exp(-galLat * galLat * 28.0);
    float bandCore = exp(-galLat * galLat * 95.0);

    if (bandWide > 0.005)
    {
        float mwCloud = simplex3D(rd * 4.5 + vec3(4.1, -2.7, 8.3)) * 0.50
                      + simplex3D(rd * 11.0 - vec3(6.2, 3.4, -1.9)) * 0.32
                      + simplex3D(rd * 22.0 + vec3(1.7, 8.9, -4.3)) * 0.18;
        float mwCloudMask = smoothstep(-0.20, 0.58, mwCloud);

        // Dark interstellar dust rift running along the galactic equator
        float riftNoise = simplex3D(rd * 7.5 + vec3(-9.4, 5.1, 2.8));
        float dustRift = exp(-pow((galLat + riftNoise * 0.032) * 20.0, 2.0));
        float dustAtten = 1.0 - dustRift * smoothstep(-0.15, 0.45, riftNoise) * 0.80;

        // Brighter galactic center bulge toward one side of the sky
        vec3 galCenterDir = normalize(vec3(-0.78, 0.48, 0.40));
        float bulge = 0.45 + 0.75 * smoothstep(-0.2, 0.85, dot(rd, galCenterDir));

        vec3 armCol = vec3(0.0032, 0.0048, 0.0088) * bandWide;
        vec3 coreCol = vec3(0.0085, 0.0068, 0.0050) * bandCore * bulge;
        col += (armCol + coreCol) * (0.30 + 0.85 * mwCloudMask) * dustAtten;
    }

    // Primary bright pinpoint colored stars + denser faint Milky Way dust stars
    col += starLayer(rd, 175.0, 0.991, 0.19, 2.8);
    float faintThresh = mix(0.985, 0.945, bandWide);
    col += starLayer(rd, 340.0, faintThresh, 0.22, 0.75 + bandCore * 0.65);

    return col;
}

vec3 getRayleighBeta()
{
    // Wavelength-dependent Rayleigh scattering coefficients per biome palette
    if (paletteIndex == 1) return vec3(19.5, 11.2, 6.8);   // Martian dusty salmon
    if (paletteIndex == 2) return vec3(7.2, 16.5, 34.0);   // Glacial crisp cyan-blue
    if (paletteIndex == 3) return vec3(22.0, 9.5, 4.5);    // Volcanic ember haze
    if (paletteIndex == 4) return vec3(11.5, 25.0, 19.5);  // Alien teal-violet
    return vec3(5.8, 13.5, 33.1);                          // Terran Earth-like blue
}

vec3 renderSun(vec3 rd, vec3 sunDir, float eclipseFactor)
{
    float sunCos = dot(rd, sunDir);
    if (sunCos <= 0.0)
        return vec3(0.0);

    // Exact sin(angle) via cross product avoids float32 cosine precision loss at telephoto zoom
    // Real ~0.266 deg apparent solar radius (0.00465 rad), matching the 1:1 Moon (~0.263 deg)
    float sinAng = length(cross(rd, sunDir));
    float disc = 1.0 - smoothstep(0.00448, 0.00470, sinAng);

    // Photosphere glare scales down proportionally as the Moon covers the Sun
    float glareFactor = clamp(eclipseFactor, 0.0, 1.0);
    float photosphereGlare = (exp(-sinAng * 125.0) * 1.25 + pow(sunCos, 650.0) * 1.10 + pow(sunCos, 42.0) * 0.16) * glareFactor;

    // Tight pearly-white solar corona hugging the limb (remains visible around the black Moon during totality)
    float limbDist = max(0.0, sinAng - 0.00455);
    float totalityCorona = exp(-limbDist * 340.0) * 1.20 + exp(-limbDist * 110.0) * 0.16;

    // 5778 K solar spectrum (pure white outside atmosphere before Beer-Lambert extinction)
    vec3 sunWhite = vec3(1.0, 0.99, 0.97);
    vec3 coronaCol = vec3(0.92, 0.96, 1.0);
    return sunWhite * (disc * 34.0 + photosphereGlare) + coronaCol * totalityCorona;
}

// Smooth umbra/penumbra solar eclipse attenuation cast by the orbiting Moon onto Earth
float computeMoonEclipse(vec3 pos, vec3 sunDir)
{
    if (moonRadius <= 0.5)
        return 1.0;

    vec3 toMoon = moonPos - pos;
    float proj = dot(toMoon, sunDir);
    if (proj <= 0.0)
        return 1.0;

    float moonDist = length(toMoon);
    float sinSep = length(cross(sunDir, toMoon / max(1.0, moonDist)));
    float moonAng = moonRadius / max(1.0, moonDist);
    const float sunAng = 0.00465; // ~0.266 deg real Sun angular radius
    float penumbra = smoothstep(abs(sunAng - moonAng), sunAng + moonAng, sinSep);
    return mix(0.003, 1.0, penumbra * penumbra);
}

// Renders the 1:1 orbiting Moon (1,737.4 km radius at 384,400 km) with tidally-locked maria,
// procedural craters, Earthshine, and Earth-shadow lunar eclipses.
vec3 shadeOrbitingMoon(vec3 mPos, vec3 mNor, vec3 sunDir)
{
    // Tidally-locked lunar coordinate frame (near side always faces Earth at origin)
    vec3 mFwd = normalize(-moonPos);
    vec3 mRight = normalize(cross(vec3(0.0, 1.0, 0.0), mFwd));
    vec3 mUp = cross(mFwd, mRight);
    vec3 localDir = vec3(dot(mNor, mRight), dot(mNor, mUp), dot(mNor, mFwd));

    float mariaNoise = simplex3D(localDir * 1.8 + vec3(2.3, -1.7, 4.1)) * 0.65
                     + simplex3D(localDir * 4.2 - vec3(3.1, 2.5, -1.4)) * 0.35;
    float craters = craterLayer(localDir * 4.4 + vec3(1.2, 3.4, -2.1), 0.48, 0.20) * 0.55
                  + craterLayer(localDir * 11.0 - vec3(4.2, -1.8, 3.7), 0.56, 0.10) * 0.25;

    // Approximate crater slope lighting via small offset along sunDir tangent
    vec3 sunTan = sunDir - mNor * dot(sunDir, mNor);
    float sunTanLen = length(sunTan);
    float craterShade = 0.0;
    if (sunTanLen > 1e-4)
    {
        vec3 sDir = sunTan / sunTanLen;
        vec3 localStep = vec3(dot(sDir, mRight), dot(sDir, mUp), dot(sDir, mFwd)) * 0.012;
        float cNext = craterLayer((localDir + localStep) * 4.4 + vec3(1.2, 3.4, -2.1), 0.48, 0.20) * 0.55
                    + craterLayer((localDir + localStep) * 11.0 - vec3(4.2, -1.8, 3.7), 0.56, 0.10) * 0.25;
        craterShade = clamp((cNext - craters) * 6.5, -0.35, 0.35);
    }

    float mariaMask = smoothstep(-0.18, 0.24, mariaNoise + craters * 0.22);
    vec3 colMaria = vec3(0.11, 0.115, 0.125);
    vec3 colHighland = vec3(0.36, 0.355, 0.345);
    vec3 colRim = vec3(0.56, 0.55, 0.53);
    vec3 albedo = mix(colMaria, colHighland, mariaMask);
    albedo = mix(albedo, colRim, smoothstep(0.08, 0.26, craters) * 0.65);

    float ndl = max(dot(mNor, sunDir) - craterShade, 0.0);

    // Lunar eclipse: Earth blocks direct sunlight and casts subtle coppery red refraction
    vec2 earthShadow = intersectSphere(mPos, sunDir, planetRadius);
    vec3 directLight = vec3(1.25, 1.23, 1.19);
    if (earthShadow.x > 0.0)
        directLight = vec3(0.16, 0.038, 0.014);

    // Very faint cool Earthshine on the Moon's night hemisphere (reads near-black during eclipses)
    vec3 earthshine = vec3(0.0012, 0.0016, 0.0024);
    return albedo * (earthshine + directLight * ndl);
}

// Physically-based Beer-Lambert Rayleigh + Mie optical depth from a surface point toward the Sun.
// Gives warm pale-yellow sunlight at noon, rich amber at golden hour, and deep orange-red at sunset.
vec3 computeSunTransmittance(vec3 pos, vec3 sunDir, float innerR, float outerR)
{
    if (glowStrength <= 0.001)
        return vec3(1.0);

    float thickness = max(0.001, outerR - innerR);
    vec2 sunAtmo = intersectSphere(pos, sunDir, outerR);
    float sunSeg = max(0.0, sunAtmo.y);
    if (sunSeg <= 0.0001)
        return vec3(1.0);

    vec3 betaR = getRayleighBeta() * 0.016;
    vec3 betaM = vec3(1.4) * 0.016;
    const float HR = 0.18;
    const float HM = 0.07;

    float sunStep = sunSeg / 4.0;
    float optR = 0.0;
    float optM = 0.0;
    for (int j = 0; j < 4; j++)
    {
        vec3 sp = pos + sunDir * ((float(j) + 0.5) * sunStep);
        float sh = clamp((length(sp) - innerR) / thickness, 0.0, 1.0);
        float sfade = 1.0 - sh;
        optR += exp(-sh / HR) * sfade * sunStep / thickness;
        optM += exp(-sh / HM) * sfade * sunStep / thickness;
    }

    vec3 tau = (betaR * optR + betaM * 1.1 * optM) * 2.6;
    return exp(-tau);
}

vec3 integrateAtmosphere(
    vec3 ro,
    vec3 rd,
    float tStart,
    float tEnd,
    vec3 sunDir,
    float innerR,
    float outerR,
    out vec3 transmittance,
    out vec3 sunTransmittance)
{
    float thickness = max(0.001, outerR - innerR);
    float segLen = max(0.0, tEnd - tStart);
    if (segLen <= 0.0001 || glowStrength <= 0.001)
    {
        transmittance = vec3(1.0);
        sunTransmittance = vec3(1.0);
        return vec3(0.0);
    }

    vec3 betaR = getRayleighBeta() * 0.016;
    vec3 betaM = vec3(1.4) * 0.016;
    const float HR = 0.18; // Earth-like Rayleigh scale height fraction
    const float HM = 0.07; // Earth-like Mie scale height fraction

    const int VIEW_STEPS = 8;
    const int SUN_STEPS = 4;
    float stepSize = segLen / float(VIEW_STEPS);

    vec3 sumR = vec3(0.0);
    vec3 sumM = vec3(0.0);
    float optViewR = 0.0;
    float optViewM = 0.0;

    for (int i = 0; i < VIEW_STEPS; i++)
    {
        float tSample = tStart + (float(i) + 0.5) * stepSize;
        vec3 p = ro + rd * tSample;
        float r = length(p);
        float h = clamp((r - innerR) / thickness, 0.0, 1.0);
        float fade = 1.0 - h;

        float dR = exp(-h / HR) * fade * stepSize / thickness;
        float dM = exp(-h / HM) * fade * stepSize / thickness;
        optViewR += dR;
        optViewM += dM;

        // Check if planet occludes the sun from this sample point
        vec2 planetHit = intersectSphere(p, sunDir, innerR * 0.992);
        if (planetHit.x > 0.0)
            continue;

        vec2 sunAtmo = intersectSphere(p, sunDir, outerR);
        float sunSeg = max(0.0, sunAtmo.y);
        float sunStep = sunSeg / float(SUN_STEPS);
        float optSunR = 0.0;
        float optSunM = 0.0;

        for (int j = 0; j < SUN_STEPS; j++)
        {
            vec3 sp = p + sunDir * ((float(j) + 0.5) * sunStep);
            float sh = clamp((length(sp) - innerR) / thickness, 0.0, 1.0);
            float sfade = 1.0 - sh;
            optSunR += exp(-sh / HR) * sfade * sunStep / thickness;
            optSunM += exp(-sh / HM) * sfade * sunStep / thickness;
        }

        vec3 tau = betaR * (optViewR + optSunR) + betaM * 1.1 * (optViewM + optSunM);
        vec3 attn = exp(-tau) * computeMoonEclipse(p, sunDir);
        sumR += attn * dR;
        sumM += attn * dM;
    }

    float mu = dot(rd, sunDir);
    float phaseR = 0.75 * (1.0 + mu * mu);
    float g = 0.76;
    float g2 = g * g;
    float phaseM = 1.5 * ((1.0 - g2) / (2.0 + g2)) * (1.0 + mu * mu) / pow(max(0.001, 1.0 + g2 - 2.0 * g * mu), 1.5);

    vec3 viewTau = betaR * optViewR + betaM * 1.1 * optViewM;
    transmittance = exp(-viewTau);
    sunTransmittance = exp(-viewTau * 2.6);
    return (sumR * betaR * phaseR + sumM * betaM * phaseM) * (4.2 * glowStrength);
}

// Domain-warped procedural cloud density in [0, 1] on a single spherical shell.
// Drifts slightly faster than planet rotation to simulate prevailing atmospheric winds.
float sampleCloudDensity(vec3 worldDir)
{
    float cloudRot = planetRotation * 1.18 + 0.4;
    float cc = cos(cloudRot);
    float cs = sin(cloudRot);
    vec3 cDir = vec3(worldDir.x * cc - worldDir.z * cs, worldDir.y, worldDir.x * cs + worldDir.z * cc);

    vec3 p = cDir * 2.4 + gSeedOffset * 0.7 + vec3(19.4, -8.2, 31.7);

    // Subtle cyclonic domain warp for realistic swirling weather fronts
    vec3 warp = vec3(
        simplex3D(p * 1.15),
        simplex3D(p * 1.15 + vec3(5.2, 1.3, -3.7)),
        simplex3D(p * 1.15 + vec3(-2.8, 6.1, 4.4))) * 0.42;

    vec3 wp = p + warp;
    float n1 = simplex3D(wp);
    float n2 = simplex3D(wp * 2.15 + vec3(11.3, -4.7, 7.9));
    float n3 = simplex3D(wp * 4.6 + vec3(-6.1, 9.4, -3.2));
    float fbm = n1 * 0.56 + n2 * 0.30 + n3 * 0.14;

    // Meteorological latitude bias: wetter ITCZ & Ferrel storm tracks, clearer subtropical desert belts
    float lat = asin(clamp(abs(worldDir.y), 0.0, 1.0)) / 1.5707963;
    float itczBoost = 0.11 * exp(-pow(lat / 0.15, 2.0));
    float desertClear = -0.13 * exp(-pow((lat - 0.28) / 0.12, 2.0));
    float stormTrack = 0.10 * exp(-pow((lat - 0.56) / 0.16, 2.0));

    float coverageBias = (cloudCoverage - 0.5) * 0.9;
    float coverage = fbm + itczBoost + desertClear + stormTrack + coverageBias;
    return smoothstep(0.10, 0.58, coverage) * smoothstep(0.0, 0.04, cloudCoverage);
}

// Emissive night-side city lights biased toward inhabited coastal lowlands and fertile plains.
// Early-outs on the day hemisphere and non-Terran worlds for zero daytime cost.
vec3 computeCityLights(vec3 surfDir, float hitElev, float dayDot)
{
    if (paletteIndex != 0 || dayDot > 0.08)
        return vec3(0.0);

    float nightMask = smoothstep(0.08, -0.20, dayDot);
    float landElev = clamp((hitElev - 0.48) / 0.52, 0.0, 1.0);
    // Concentrate cities along coastal lowlands and valleys, avoiding mountain peaks
    float elevMask = smoothstep(0.002, 0.018, landElev) * (1.0 - smoothstep(0.07, 0.26, landElev));
    if (elevMask <= 0.001)
        return vec3(0.0);

    float lat = asin(clamp(abs(surfDir.y), 0.0, 1.0)) / 1.5707963;
    float latMask = 1.0 - smoothstep(0.45, 0.72, lat);
    if (latMask <= 0.001)
        return vec3(0.0);

    vec3 localDir = toPlanetLocal(surfDir);
    float region = simplex3D(localDir * 11.0 + gSeedOffset + vec3(41.2, -17.8, 29.4));
    float regionMask = smoothstep(0.22, 0.62, region);
    if (regionMask <= 0.001)
        return vec3(0.0);

    float urban = simplex3D(localDir * 52.0 + gSeedOffset * 1.3);
    float sprawl = simplex3D(localDir * 135.0 - gSeedOffset * 0.9);
    float density = smoothstep(0.30, 0.78, urban * 0.65 + sprawl * 0.35);
    float core = smoothstep(0.55, 0.92, sprawl);

    float intensity = nightMask * elevMask * latMask * regionMask * density;
    vec3 lightCol = mix(vec3(1.0, 0.54, 0.16), vec3(1.0, 0.86, 0.52), core);
    return lightCol * intensity * 1.45;
}

// Pixel-footprint anti-aliased micro-height for bump mapping without extra raymarch steps.
// Evaluates 3 high-frequency octaves (from ~20 km ridges down to ~150 m crags) only when
// each octave is larger than ~2 screen pixels.
float evalMicroLandHeight(vec3 localDir, float pixelSize)
{
    float freq = 1800.0;
    float amp = 0.55;
    float sum = 0.0;
    vec3 offset = gSeedOffset * 1.7 + vec3(73.1, -29.4, 15.8);

    for (int i = 0; i < 4; i++)
    {
        float wavelength = (6.2831853 * planetRadius) / freq;
        float fade = smoothstep(4.0, 14.0, wavelength / max(1e-5, pixelSize));
        if (fade <= 0.001)
            break;

        vec3 sp = localDir * freq + offset + vec3(float(i) * 19.7, float(i) * -13.3, float(i) * 9.1);
        float n = simplex3D(sp);
        float ridged = 1.0 - abs(n);
        float shaped = mix(n, ridged * ridged * 2.0 - 1.0, 0.25);
        sum += shaped * amp * fade;

        freq *= 3.0;
        amp *= 0.42;
    }

    return sum;
}

// Tangent-space normal perturbation (bump mapping) for crisp close-up crags, snow drifts,
// and sparkling ocean ripples with zero extra SDF raymarch steps.
vec3 perturbSurfaceNormal(vec3 pos, vec3 nor, vec3 surfDir, float camDist, bool isOcean, float iceMask)
{
    if (camDist > planetRadius * 0.35)
        return nor;

    float pixelSize = (max(0.005, camDist) * tanHalfFov * 2.0) / max(1.0, resolution.y);

    vec3 refAxis = abs(surfDir.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 tangent = normalize(cross(refAxis, surfDir));
    vec3 bitangent = cross(surfDir, tangent);

    // Angular finite-difference step matched to ~1.25 pixels so bump gradients stay anti-aliased
    float angEps = clamp((pixelSize * 1.25) / max(1.0, planetRadius), 1e-6, 0.002);
    vec3 localDir = toPlanetLocal(surfDir);
    vec3 localTan = toPlanetLocal(tangent);
    vec3 localBit = toPlanetLocal(bitangent);

    if (isOcean && iceMask < 0.95)
    {
        // Anti-aliased ocean wavelet ripples (fades in smoothly below ~400 km altitude)
        float waveFade = smoothstep(planetRadius * 0.08, planetRadius * 0.008, camDist) * (1.0 - iceMask);
        if (waveFade <= 0.001)
            return nor;

        float wavePhase = planetRotation * 140.0;
        vec3 wDrift1 = vec3(wavePhase, -wavePhase * 0.6, wavePhase * 0.4);
        vec3 wDrift2 = vec3(-wavePhase * 0.7, wavePhase * 0.9, -wavePhase * 0.5);

        float wFreq1 = 9000.0;
        float wFreq2 = 28000.0;
        float f1 = smoothstep(2.0, 8.0, (6.2831853 * planetRadius / wFreq1) / max(1e-5, pixelSize));
        float f2 = smoothstep(2.0, 8.0, (6.2831853 * planetRadius / wFreq2) / max(1e-5, pixelSize));

        float h0 = simplex3D(localDir * wFreq1 + wDrift1) * f1 * 0.65
                 + simplex3D(localDir * wFreq2 + wDrift2) * f2 * 0.35;
        float hx = simplex3D((localDir + localTan * angEps) * wFreq1 + wDrift1) * f1 * 0.65
                 + simplex3D((localDir + localTan * angEps) * wFreq2 + wDrift2) * f2 * 0.35;
        float hy = simplex3D((localDir + localBit * angEps) * wFreq1 + wDrift1) * f1 * 0.65
                 + simplex3D((localDir + localBit * angEps) * wFreq2 + wDrift2) * f2 * 0.35;

        float gx = (hx - h0) / angEps;
        float gy = (hy - h0) / angEps;
        float strength = 0.000018 * waveFade;
        return normalize(nor - (tangent * gx + bitangent * gy) * strength);
    }

    float h0 = evalMicroLandHeight(localDir, pixelSize);
    float hx = evalMicroLandHeight(normalize(localDir + localTan * angEps), pixelSize);
    float hy = evalMicroLandHeight(normalize(localDir + localBit * angEps), pixelSize);

    float gx = (hx - h0) / angEps;
    float gy = (hy - h0) / angEps;

    float slope = 1.0 - clamp(dot(nor, surfDir), 0.0, 1.0);
    float distBoost = smoothstep(planetRadius * 0.30, planetRadius * 0.015, camDist);
    float bumpStrength = 0.000038 * (0.55 + slope * 1.2) * mix(1.0, 0.38, iceMask) * distBoost;

    return normalize(nor - (tangent * gx + bitangent * gy) * bumpStrength);
}

// Koppen / Hadley-cell climate-zone biome shading driven by latitude, elevation lapse rate,
// and low-frequency moisture/temperature noise. Outputs iceMask in [0, 1] for roughness tuning.
vec3 computeClimateAlbedo(vec3 dir, vec3 nor, float hitElev, bool isOcean, out float iceMask)
{
    iceMask = 0.0;

    // Exact normalized latitude: 0.0 = equator (0 deg), 0.33 = 30 deg, 0.67 = 60 deg, 1.0 = pole (90 deg)
    float lat = asin(clamp(abs(dir.y), 0.0, 1.0)) / 1.5707963;

    // Low-frequency continental moisture & temperature perturbation (monsoons, ocean currents, rain shadows)
    vec3 localDir = toPlanetLocal(dir);
    float mLow = simplex3D(localDir * 2.1 + gSeedOffset + vec3(51.7, 17.3, -23.9));
    float mHigh = simplex3D(localDir * 4.7 + gSeedOffset + vec3(-19.1, 63.4, 37.2));
    float moistureNoise = mLow * 0.7 + mHigh * 0.3;

    float tempNoise = simplex3D(localDir * 2.6 + gSeedOffset + vec3(83.2, -41.5, 11.8));

    if (paletteIndex == 5)
    {
        // Airless Moon: dark basaltic maria in low basins, dusty silver highlands, bright crater rims
        float mariaMask = smoothstep(0.32, 0.54, hitElev + mLow * 0.06);
        vec3 colMaria = vec3(0.09, 0.095, 0.105);
        vec3 colHighland = vec3(0.30, 0.30, 0.29);
        vec3 colRim = vec3(0.52, 0.51, 0.49);

        vec3 baseCol = mix(colMaria, colHighland, mariaMask);
        baseCol *= (0.90 + 0.20 * clamp(mHigh * 0.5 + 0.5, 0.0, 1.0));

        float slope = 1.0 - clamp(dot(nor, dir), 0.0, 1.0);
        float rimMask = clamp(smoothstep(0.06, 0.28, slope) * 0.75 + smoothstep(0.68, 0.90, hitElev) * 0.55, 0.0, 1.0);
        return mix(baseCol, colRim, rimMask);
    }

    if (paletteIndex != 0)
    {
        // Keep non-Terran palette identities while adding realistic polar frost/ice caps
        vec3 baseCol = samplePalette(hitElev);
        if (!isOcean)
        {
            float slope = 1.0 - clamp(dot(nor, dir), 0.0, 1.0);
            float rockMask = smoothstep(0.08, 0.34, slope);
            baseCol = mix(baseCol, samplePalette(0.84), rockMask * 0.85);
        }
        if (paletteIndex == 1 || paletteIndex == 2 || paletteIndex == 4)
        {
            float polarCap = smoothstep(0.76, 0.88, lat + tempNoise * 0.07);
            vec3 frostCol = (paletteIndex == 1) ? vec3(0.86, 0.84, 0.82) : vec3(0.86, 0.92, 0.98);
            baseCol = mix(baseCol, frostCol, polarCap * 0.85);
            iceMask = polarCap;
        }
        return baseCol;
    }

    // --- Terran (Earth-like) Hadley / Ferrel / Polar Cell Climate Model ---
    float landElev = clamp((hitElev - 0.48) / 0.52, 0.0, 1.0);

    // Polar sea ice over high-latitude oceans (~72+ deg with organic drifting ice edge)
    if (isOcean)
    {
        vec3 oceanCol = samplePalette(hitElev);
        // Slightly richer deep-blue ocean in tropics, cooler slate-blue toward poles
        oceanCol = mix(oceanCol, oceanCol * vec3(0.86, 0.92, 1.02), smoothstep(0.45, 0.85, lat));
        float seaIce = smoothstep(0.79, 0.86, lat + tempNoise * 0.065 + mHigh * 0.025);
        vec3 packIce = mix(vec3(0.78, 0.86, 0.93), vec3(0.90, 0.94, 0.98), clamp(0.5 + 0.5 * mHigh, 0.0, 1.0));
        iceMask = seaIce;
        return mix(oceanCol, packIce, seaIce);
    }

    // Temperature: solar insolation (cos lat) minus altitude lapse rate
    float temp = cos(lat * 1.5707963);
    temp -= landElev * 0.72;
    temp += tempNoise * 0.085;
    temp = clamp(temp, 0.0, 1.0);

    // Precipitation from 3-cell atmospheric circulation:
    //  - ITCZ equatorial rain belt (~0-12 deg, lat ~0.0)
    //  - Subtropical High desert belt (~18-35 deg, lat ~0.28)
    //  - Mid-latitude Ferrel storm track (~45-62 deg, lat ~0.58)
    float itcz = 0.40 * exp(-pow(lat / 0.14, 2.0));
    float subtropicalDry = -0.50 * exp(-pow((lat - 0.28) / 0.13, 2.0));
    float ferrelWet = 0.26 * exp(-pow((lat - 0.58) / 0.15, 2.0));
    float coastalHumidity = 0.12 * exp(-landElev * 7.0);
    float moisture = clamp(0.48 + itcz + subtropicalDry + ferrelWet + coastalHumidity + moistureNoise * 0.30, 0.0, 1.0);

    // Biome palette colors (calibrated for linear HDR -> Reinhard -> sRGB)
    vec3 colRainforest = vec3(0.05, 0.20, 0.06);
    vec3 colSavanna = vec3(0.29, 0.31, 0.11);
    vec3 colDesertSand = vec3(0.64, 0.49, 0.27);
    vec3 colDesertOchre = vec3(0.56, 0.33, 0.19);
    vec3 colDesert = mix(colDesertSand, colDesertOchre, clamp(0.5 + 0.6 * mHigh, 0.0, 1.0));

    vec3 colTempForest = vec3(0.09, 0.24, 0.08);
    vec3 colSteppe = vec3(0.35, 0.36, 0.17);
    vec3 colTaiga = vec3(0.06, 0.14, 0.08);
    vec3 colTundra = vec3(0.27, 0.27, 0.21);
    vec3 colSnow = vec3(0.88, 0.92, 0.97);
    vec3 colBeach = vec3(0.62, 0.54, 0.36);

    // Warm/tropical band (desert -> savanna -> rainforest)
    vec3 hotBiome = mix(colDesert, colSavanna, smoothstep(0.24, 0.48, moisture));
    hotBiome = mix(hotBiome, colRainforest, smoothstep(0.52, 0.78, moisture));

    // Temperate band (arid steppe -> temperate grassland -> temperate forest)
    vec3 tempBiome = mix(colDesert * 0.85 + colSteppe * 0.15, colSteppe, smoothstep(0.18, 0.40, moisture));
    tempBiome = mix(tempBiome, colTempForest, smoothstep(0.42, 0.70, moisture));

    // Boreal / cold band (tundra -> taiga)
    vec3 coldBiome = mix(colTundra, colTaiga, smoothstep(0.32, 0.62, moisture));

    // Blend across temperature zones
    vec3 albedo = mix(coldBiome, tempBiome, smoothstep(0.26, 0.52, temp));
    albedo = mix(albedo, hotBiome, smoothstep(0.58, 0.82, temp));

    // Subtle sandy beaches right above sea level (suppressed in freezing polar zones)
    float beachMask = (1.0 - smoothstep(0.0, 0.035, landElev)) * smoothstep(0.24, 0.40, temp);
    albedo = mix(albedo, colBeach, beachMask * 0.75);

    // Expose bare cliff rock on steep mountain slopes (warmer sandstone in deserts, granite elsewhere)
    float slope = 1.0 - clamp(dot(nor, dir), 0.0, 1.0);
    float rockMask = smoothstep(0.08, 0.32, slope);
    vec3 rockCol = mix(vec3(0.25, 0.23, 0.21), vec3(0.46, 0.32, 0.21), (1.0 - moisture) * smoothstep(0.45, 0.75, temp));
    albedo = mix(albedo, rockCol, rockMask * 0.85);

    // Polar ice sheets & alpine snowline (driven by temperature, slightly reduced on sheer vertical cliffs)
    float snowMask = 1.0 - smoothstep(0.14, 0.26, temp);
    float polarBoost = smoothstep(0.74, 0.84, lat + tempNoise * 0.05);
    snowMask = clamp(max(snowMask, polarBoost), 0.0, 1.0);
    snowMask *= (1.0 - smoothstep(0.28, 0.55, slope) * 0.7);
    albedo = mix(albedo, colSnow, snowMask);
    iceMask = snowMask;

    return albedo;
}

void main()
{
    vec2 fragCoord = gl_FragCoord.xy + subpixelOffset;
    vec2 ndc = (fragCoord / resolution) * 2.0 - 1.0;
    float aspect = resolution.x / max(1.0, resolution.y);

    vec3 rd = normalize(
        camForward
        + camRight * (ndc.x * aspect * tanHalfFov)
        + camUp * (ndc.y * tanHalfFov));
    vec3 ro = camPos;

    if (dofAperture > 0.0001)
    {
        vec3 focusPoint = ro + rd * dofFocusDist;
        vec3 lensOffset = (camRight * lensJitter.x + camUp * lensJitter.y) * dofAperture;
        ro += lensOffset;
        rd = normalize(focusPoint - ro);
    }

    float elRad = radians(lightElevation);
    vec3 sunDir = normalize(vec3(
        cos(elRad) * cos(lightAzimuth),
        sin(elRad),
        cos(elRad) * sin(lightAzimuth)));

    vec3 bg = renderSpaceBackground(rd);
    float camEclipse = computeMoonEclipse(ro, sunDir);
    vec3 sunCol = renderSun(rd, sunDir, camEclipse);

    // Check analytic intersection with the 1:1 orbiting Moon (occludes stars & Sun disc for eclipses)
    bool hitMoon = false;
    float tMoon = 1e20;
    vec3 moonCol = vec3(0.0);
    if (moonRadius > 0.5)
    {
        vec2 mHit = intersectSphere(ro - moonPos, rd, moonRadius);
        if (mHit.x > 0.0)
        {
            hitMoon = true;
            tMoon = mHit.x;
            vec3 mPos = ro + rd * tMoon;
            vec3 mNor = normalize(mPos - moonPos);
            moonCol = shadeOrbitingMoon(mPos, mNor, sunDir);
        }
    }

    vec3 col = hitMoon ? moonCol : (bg + sunCol);
    vec2 atmoBounds = intersectSphere(ro, rd, boundingRadius);

    if (atmoBounds.y >= 0.0)
    {
        float maxAmp = abs(terrainAmplitude) * 1.65;
        gMaxTerrainR = planetRadius + max(seaLevel, maxAmp);
        gMinTerrainR = max(0.05, planetRadius + min(seaLevel, -maxAmp));

        // Ensure noise/rotation globals are initialized even for atmosphere/cloud-only rays
        int baseOctaves = min(noiseOctaves, 4);
        initPlanetNoise(baseOctaves);

        // Tight sphere intersection around terrain shell so atmosphere-only rays do 0 march steps
        vec2 terrainBounds = intersectSphere(ro, rd, gMaxTerrainR + max(0.05, terrainAmplitude * 0.1));
        bool hit = false;
        float t = 0.0;
        float hitElev = 0.5;

        if (terrainBounds.y >= 0.0)
        {
            float oceanR = planetRadius + seaLevel;
            vec2 oceanBounds = intersectSphere(ro, rd, oceanR);
            bool hitsOceanSphere = oceanBounds.x > 0.0;

            float tStart = max(0.0, terrainBounds.x);
            float tEnd = hitsOceanSphere ? min(terrainBounds.y, oceanBounds.x) : terrainBounds.y;
            int maxSteps = finalQuality == 1
                ? (qualityTier == 2 ? 220 : (qualityTier == 1 ? 160 : 110))
                : 96;
            float baseEps = finalQuality == 1 ? 0.002 : 0.006;
            float distEpsScale = finalQuality == 1 ? 0.00025 : 0.0009;
            float minStepRatio = finalQuality == 1 ? 0.024 : 0.036;

            t = tStart;
            float prevT = tStart;
            for (int i = 0; i < 220; i++)
            {
                if (i >= maxSteps || t > tEnd) break;
                vec3 p = ro + rd * t;
                vec2 res = planetSdf(p);
                float eps = max(baseEps, t * distEpsScale);
                if (res.x < eps)
                {
                    // Refine intersection with short bisection if grazing min-step crossed a ridge
                    if (res.x < 0.0 && t > prevT)
                    {
                        float lo = prevT;
                        float hi = t;
                        for (int b = 0; b < 4; b++)
                        {
                            float mid = 0.5 * (lo + hi);
                            vec2 mRes = planetSdf(ro + rd * mid);
                            if (mRes.x < 0.0)
                            {
                                hi = mid;
                                res = mRes;
                            }
                            else
                            {
                                lo = mid;
                            }
                        }
                        t = hi;
                    }
                    hit = true;
                    hitElev = res.y;
                    break;
                }
                prevT = t;
                t += max(res.x, t * minStepRatio);
            }

            // Analytical sea-level sphere fallback so the distant horizon never vanishes at low altitude
            if (!hit && hitsOceanSphere && oceanBounds.x <= terrainBounds.y)
            {
                t = oceanBounds.x;
                hitElev = planetSdf(ro + rd * t).y;
                hit = true;
            }
        }

        if (hit)
        {
            vec3 pos = ro + rd * t;
            float normEps = max(0.004, t * 0.0012);
            vec3 nor = calcNormal(pos, normEps);
            vec3 viewDir = -rd;
            bool isOcean = (paletteIndex != 5) && (hitElev < 0.48);

            vec3 surfDir = normalize(pos);
            float iceMask = 0.0;
            vec3 albedo = computeClimateAlbedo(surfDir, nor, hitElev, isOcean, iceMask);
            float surfRough = isOcean ? mix(0.16, 0.64, iceMask) : mix(roughness, 0.62, iceMask);
            float surfMetal = isOcean ? mix(0.05, 0.02, iceMask) : metallic;

            // Perturb only the shading normal (keep geometric `nor` for shadow bias & AO)
            vec3 shadeNor = perturbSurfaceNormal(pos, nor, surfDir, t, isOcean, iceMask);

            float ndl = max(dot(shadeNor, sunDir), 0.0);
            float shadowBias = max(terrainAmplitude * 0.006, max(0.01, t * 0.003));
            float shadow = (softShadows == 1 && ndl > 0.01)
                ? calcSoftShadow(pos + nor * shadowBias, sunDir, shadowBias * 2.5, gMaxTerrainR * 2.0)
                : 1.0;
            float ao = calcAo(pos, nor);

            // Soft cloud shadows projected onto sunlit terrain and ocean
            float cloudR = planetRadius + 14.0;
            if (cloudsEnabled == 1 && ndl > 0.02 && length(pos) < cloudR)
            {
                vec2 cloudShadowHit = intersectSphere(pos, sunDir, cloudR);
                if (cloudShadowHit.y > 0.0)
                {
                    vec3 csDir = normalize(pos + sunDir * cloudShadowHit.y);
                    float cShadow = sampleCloudDensity(csDir);
                    float palShadow = (paletteIndex == 1) ? 0.18 : 0.52;
                    shadow *= (1.0 - cShadow * palShadow);
                }
            }

            vec3 halfVec = normalize(sunDir + viewDir);
            float ndh = max(dot(shadeNor, halfVec), 0.0);
            float ndv = max(dot(shadeNor, viewDir), 0.0);
            float specPow = mix(96.0, 6.0, surfRough * surfRough);
            float fresnel = pow(1.0 - ndv, 5.0);
            vec3 f0 = mix(vec3(0.04), albedo, surfMetal);
            vec3 specColor = f0 + (1.0 - f0) * fresnel;
            float spec = pow(ndh, specPow) * (1.0 - surfRough * 0.65);

            float eclipse = computeMoonEclipse(pos, sunDir);
            vec3 sunLightCol = computeSunTransmittance(pos, sunDir, planetRadius + seaLevel, boundingRadius) * eclipse;
            float dayDot = dot(surfDir, sunDir);
            float dayFactor = smoothstep(-0.18, 0.25, dayDot) * mix(0.06, 1.0, eclipse);
            vec3 dayAmbient = vec3(0.08, 0.11, 0.17);
            vec3 nightAmbient = (paletteIndex == 5)
                ? vec3(0.001, 0.0012, 0.0018)
                : vec3(0.004, 0.006, 0.012);

            vec3 diffuse = albedo * (1.0 - surfMetal * 0.7) * ndl * shadow * sunLightCol;
            vec3 specular = specColor * spec * ndl * shadow * (isOcean ? 1.4 : 0.7) * sunLightCol;
            vec3 ambient = albedo * mix(nightAmbient, dayAmbient, dayFactor) * ao;

            if (headlamp == 1)
            {
                float headNdl = max(dot(shadeNor, viewDir), 0.0);
                diffuse += albedo * headNdl * 0.35;
            }

            col = ambient + diffuse + specular;

            if (!isOcean)
                col += computeCityLights(surfDir, hitElev, dayDot);

            if (glowStrength <= 0.001 && paletteIndex != 5)
            {
                float fog = 1.0 - exp(-t * fogDensity * (0.08 / max(1.0, planetRadius)));
                col = mix(col, bg + vec3(0.05, 0.09, 0.16), clamp(fog, 0.0, 0.65));
            }
        }

        // Single-shell procedural cloud layer (visible both from orbit and from below at 500m)
        float cloudAlpha = 0.0;
        vec3 cloudColor = vec3(0.0);
        if (cloudsEnabled == 1)
        {
            float cloudR = planetRadius + 14.0;
            vec2 cb = intersectSphere(ro, rd, cloudR);
            float camR = length(ro);
            float tCloud = -1.0;
            if (camR > cloudR)
            {
                if (cb.x > 0.0 && (!hit || cb.x < t))
                    tCloud = cb.x;
            }
            else if (!hit && cb.y > 0.0)
            {
                tCloud = cb.y;
            }

            if (tCloud > 0.0 && (!hitMoon || tCloud < tMoon))
            {
                vec3 cloudPos = ro + rd * tCloud;
                vec3 cloudDir = normalize(cloudPos);
                float cDens = sampleCloudDensity(cloudDir);
                if (cDens > 0.005)
                {
                    float cNdl = max(dot(cloudDir, sunDir), 0.0);
                    float cEclipse = computeMoonEclipse(cloudPos, sunDir);
                    float cDay = smoothstep(-0.20, 0.22, dot(cloudDir, sunDir)) * mix(0.06, 1.0, cEclipse);
                    vec3 cSunCol = computeSunTransmittance(cloudPos, sunDir, planetRadius + seaLevel, boundingRadius) * cEclipse;
                    float silver = pow(max(0.0, dot(rd, sunDir)), 8.0) * 0.35 * cDay;

                    vec3 baseCloud = vec3(0.95, 0.96, 0.98);
                    float palOpacity = 0.88;
                    if (paletteIndex == 1) { baseCloud = vec3(0.84, 0.62, 0.48); palOpacity = 0.26; }
                    else if (paletteIndex == 2) { baseCloud = vec3(0.92, 0.96, 1.0); palOpacity = 0.78; }
                    else if (paletteIndex == 3) { baseCloud = vec3(0.32, 0.26, 0.24); palOpacity = 0.72; }
                    else if (paletteIndex == 4) { baseCloud = vec3(0.76, 0.88, 0.94); palOpacity = 0.80; }

                    vec3 cAmb = mix(vec3(0.006, 0.009, 0.018), vec3(0.11, 0.14, 0.21), cDay);
                    cloudColor = baseCloud * (cAmb + (cNdl * 0.95 + silver) * cSunCol);
                    cloudAlpha = clamp(cDens * palOpacity, 0.0, 0.92);
                }
            }
        }

        // Physically-based Rayleigh + Mie atmospheric scattering across view segment
        float atmoStart = max(0.0, atmoBounds.x);
        float occluderT = (hit && hitMoon) ? min(t, tMoon) : (hit ? t : (hitMoon ? tMoon : atmoBounds.y));
        float atmoEnd = min(occluderT, atmoBounds.y);
        vec3 atmoTransmittance;
        vec3 sunTransmittance;
        vec3 inScatter = integrateAtmosphere(
            ro,
            rd,
            atmoStart,
            atmoEnd,
            sunDir,
            planetRadius + seaLevel,
            boundingRadius,
            atmoTransmittance,
            sunTransmittance);
        if (hit && (!hitMoon || t < tMoon))
        {
            col = mix(col, cloudColor, cloudAlpha);
            // Keep sky at full Rayleigh intensity while applying gentler aerial perspective to terrain
            const float aerialStrength = 0.24;
            vec3 groundTrans = mix(vec3(1.0), atmoTransmittance, aerialStrength);
            col = col * groundTrans + inScatter * aerialStrength;
        }
        else if (hitMoon && (!hit || tMoon < t))
        {
            // Moon in front of planet or in sky: apply atmospheric extinction when viewed through Earth's sky
            vec3 moonSky = moonCol * atmoTransmittance + inScatter;
            col = mix(moonSky, cloudColor * mix(vec3(1.0), atmoTransmittance, 0.35) + inScatter * 0.35, cloudAlpha);
        }
        else
        {
            vec3 skyCol = bg * atmoTransmittance + sunCol * sunTransmittance + inScatter;
            col = mix(skyCol, cloudColor * mix(vec3(1.0), atmoTransmittance, 0.35) + inScatter * 0.35, cloudAlpha);
        }
    }

    col = col / (col + vec3(1.0));
    col = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    finalColor = vec4(col, 1.0);
}
