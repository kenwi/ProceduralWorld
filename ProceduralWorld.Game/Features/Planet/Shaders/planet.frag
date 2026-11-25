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

uniform sampler2D paletteLut;
uniform int paletteIndex;

const float PALETTE_COUNT = 5.0;
const float PI = 3.14159265359;

// Global FastNoiseLite state initialized once per pixel to avoid struct copies per SDF step
fnl_state gNoiseState;
float gMaxTerrainR;
float gMinTerrainR;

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

void initPlanetNoise(int octaves)
{
    gNoiseState = fnlCreateState(planetSeed);
    gNoiseState.frequency = noiseFrequency;
    gNoiseState.fractal_type = FNL_FRACTAL_FBM;
    gNoiseState.octaves = clamp(octaves, 1, 8);
    gNoiseState.lacunarity = noiseLacunarity;
    gNoiseState.gain = noiseGain;

    if (noiseType == 1)
        gNoiseState.noise_type = FNL_NOISE_PERLIN;
    else if (noiseType == 2)
        gNoiseState.noise_type = FNL_NOISE_CELLULAR;
    else
        gNoiseState.noise_type = FNL_NOISE_OPENSIMPLEX2;
}

// Returns vec2(signedDistance, normalizedElevation in [0, 1])
vec2 planetSdf(vec3 p)
{
    float r = length(p);
    if (r > gMaxTerrainR + 0.015)
        return vec2(r - gMaxTerrainR, 0.5);
    if (r < gMinTerrainR - 0.015)
        return vec2(r - gMinTerrainR, 0.0);
    if (r < 1e-5)
        return vec2(-planetRadius, 0.0);

    vec3 dir = p / r;
    float n = fnlGetNoise3D(gNoiseState, dir.x, dir.y, dir.z);
    float terrainH = n * terrainAmplitude;
    float oceanR = planetRadius + seaLevel;
    float landR = planetRadius + terrainH;

    float dTerrain = (r - landR) * 0.68;
    float dOcean = r - oceanR;
    float d = min(dTerrain, dOcean);

    float elev = clamp((terrainH - seaLevel) / max(0.001, terrainAmplitude * 2.0) + 0.5, 0.0, 1.0);
    if (dOcean < dTerrain)
    {
        float depth = clamp((oceanR - landR) / max(0.001, terrainAmplitude), 0.0, 1.0);
        elev = mix(0.47, 0.04, depth);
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
    for (int i = 0; i < 16; i++)
    {
        vec3 p = ro + rd * t;
        if (length(p) > gMaxTerrainR + 0.02) break;
        float h = planetSdf(p).x;
        if (h < 0.0008) return 0.0;
        res = min(res, 10.0 * h / t);
        t += clamp(h, 0.012, 0.18);
        if (t > tMax) break;
    }
    return clamp(res, 0.0, 1.0);
}

float calcAo(vec3 pos, vec3 nor)
{
    float occ = 0.0;
    float sca = 1.0;
    for (int i = 0; i < 4; i++)
    {
        float h = 0.015 + 0.075 * float(i) / 3.0;
        float d = planetSdf(pos + h * nor).x;
        occ += (h - d) * sca;
        sca *= 0.72;
    }
    return clamp(1.0 - 2.4 * occ * aoStrength, 0.15, 1.0);
}

vec3 renderSpaceBackground(vec3 rd)
{
    vec3 col = mix(vec3(0.0008, 0.0012, 0.0028), vec3(0.0022, 0.0032, 0.0065), clamp(rd.y * 0.5 + 0.5, 0.0, 1.0));
    vec3 cell = floor(rd * 260.0);
    float h = fract(sin(dot(cell, vec3(12.9898, 78.233, 45.164))) * 43758.5453);
    if (h > 0.9965)
    {
        float twinkle = (h - 0.9965) / 0.0035;
        col += vec3(0.85, 0.90, 1.0) * twinkle * 0.9;
    }
    return col;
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

    vec3 bg = renderSpaceBackground(rd);
    vec3 col = bg;
    vec2 atmoBounds = intersectSphere(ro, rd, boundingRadius);

    if (atmoBounds.y >= 0.0)
    {
        float maxAmp = abs(terrainAmplitude) * 1.15;
        gMaxTerrainR = planetRadius + max(seaLevel, maxAmp);
        gMinTerrainR = max(0.05, planetRadius + min(seaLevel, -maxAmp));

        float elRad = radians(lightElevation);
        vec3 sunDir = normalize(vec3(
            cos(elRad) * cos(lightAzimuth),
            sin(elRad),
            cos(elRad) * sin(lightAzimuth)));

        // Tight sphere intersection around terrain shell so atmosphere-only rays do 0 march steps
        vec2 terrainBounds = intersectSphere(ro, rd, gMaxTerrainR + 0.01);
        bool hit = false;
        float t = 0.0;
        float hitElev = 0.5;

        if (terrainBounds.y >= 0.0)
        {
            int surfaceOctaves = finalQuality == 1 ? noiseOctaves : min(noiseOctaves, 3);
            initPlanetNoise(surfaceOctaves);

            float tStart = max(0.0, terrainBounds.x);
            float tEnd = terrainBounds.y;
            int maxSteps = finalQuality == 1
                ? (qualityTier == 2 ? 140 : (qualityTier == 1 ? 96 : 64))
                : 48;
            float hitEps = finalQuality == 1 ? 0.0007 : 0.0024;

            t = tStart;
            for (int i = 0; i < 140; i++)
            {
                if (i >= maxSteps || t > tEnd) break;
                vec3 p = ro + rd * t;
                vec2 res = planetSdf(p);
                if (res.x < hitEps * max(1.0, t * 0.5))
                {
                    hit = true;
                    hitElev = res.y;
                    break;
                }
                t += res.x;
            }
        }

        if (hit)
        {
            vec3 pos = ro + rd * t;
            float normEps = max(0.0008, t * 0.0012);
            vec3 nor = calcNormal(pos, normEps);
            vec3 viewDir = -rd;
            bool isOcean = hitElev < 0.48;

            vec3 albedo = samplePalette(hitElev);
            float surfRough = isOcean ? 0.16 : roughness;
            float surfMetal = isOcean ? 0.05 : metallic;

            float ndl = max(dot(nor, sunDir), 0.0);
            float shadow = (softShadows == 1 && ndl > 0.01)
                ? calcSoftShadow(pos + nor * 0.01, sunDir, 0.018, gMaxTerrainR * 2.0)
                : 1.0;
            float ao = calcAo(pos, nor);

            vec3 halfVec = normalize(sunDir + viewDir);
            float ndh = max(dot(nor, halfVec), 0.0);
            float ndv = max(dot(nor, viewDir), 0.0);
            float specPow = mix(96.0, 6.0, surfRough * surfRough);
            float fresnel = pow(1.0 - ndv, 5.0);
            vec3 f0 = mix(vec3(0.04), albedo, surfMetal);
            vec3 specColor = f0 + (1.0 - f0) * fresnel;
            float spec = pow(ndh, specPow) * (1.0 - surfRough * 0.65);

            vec3 diffuse = albedo * (1.0 - surfMetal * 0.7) * ndl * shadow;
            vec3 specular = specColor * spec * ndl * shadow * (isOcean ? 1.4 : 0.7);
            vec3 ambient = albedo * vec3(0.11, 0.14, 0.20) * ao;

            if (headlamp == 1)
            {
                float headNdl = max(dot(nor, viewDir), 0.0);
                diffuse += albedo * headNdl * 0.35;
            }

            float rim = pow(1.0 - ndv, 3.2) * (0.35 + 0.65 * max(dot(normalize(pos), sunDir), 0.0));
            vec3 atmoColor = vec3(0.28, 0.58, 1.0) * rim * glowStrength;

            col = ambient + diffuse + specular + atmoColor;

            float fog = 1.0 - exp(-t * fogDensity * 0.08);
            col = mix(col, bg + vec3(0.05, 0.09, 0.16), clamp(fog, 0.0, 0.65));
        }
        else
        {
            float tClosest = max(0.0, -dot(ro, rd));
            vec3 pClosest = ro + rd * tClosest;
            float rClosest = length(pClosest);
            float innerR = planetRadius + seaLevel;
            float outerR = boundingRadius;
            float u = clamp((rClosest - innerR) / max(0.001, outerR - innerR), 0.0, 1.0);

            float window = (1.0 - u);
            window = window * window;
            float density = exp(-u * 5.2) * window;

            float sunLimb = 0.25 + 0.75 * smoothstep(-0.35, 0.65, dot(normalize(pClosest), sunDir));
            vec3 horizonTint = mix(vec3(0.32, 0.68, 1.0), vec3(0.14, 0.36, 0.88), u);
            col += horizonTint * density * sunLimb * glowStrength * 1.45;
        }
    }

    col = col / (col + vec3(1.0));
    col = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    finalColor = vec4(col, 1.0);
}
