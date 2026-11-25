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

// Screen-space pixel-footprint LOD for high-frequency ridged detail octaves.
// Each octave fades in smoothly right at the Nyquist pixel limit (~2.5 -> 10 px)
// so there is never a hard distance circle at any altitude, and orbital views
// automatically keep full coastline & mountain-chain detail.
float evalDetailNoise(vec3 dir, float camDist)
{
    // World-space size of one vertical pixel at camDist
    float pixelSize = (max(0.01, camDist) * tanHalfFov * 2.0) / max(1.0, resolution.y);

    int baseOct = gNoiseState.octaves;
    float freq = noiseFrequency * pow(noiseLacunarity, float(baseOct));
    float amp = pow(noiseGain, float(baseOct)) * 0.95;
    float sum = 0.0;
    int seed = planetSeed + 97;
    int maxDetailOct = finalQuality == 1 ? 10 : 4;
    float minPx = finalQuality == 1 ? 2.5 : 4.0;
    float fullPx = finalQuality == 1 ? 10.0 : 14.0;

    for (int i = 0; i < 10; i++)
    {
        if (i >= maxDetailOct)
            break;

        float wavelength = (6.2831853 * planetRadius) / max(1.0, freq);
        float pxSpan = wavelength / max(1e-5, pixelSize);
        float fade = smoothstep(minPx, fullPx, pxSpan);
        if (fade <= 0.001)
            break;

        vec3 sp = dir * freq;
        float n = _fnlGenNoiseSingle3D(gNoiseState, seed + i * 17, sp.x, sp.y, sp.z);
        float ridged = 1.0 - abs(n);
        float shaped = mix(n, (ridged * ridged * 2.0 - 1.0) * 0.85, 0.55);
        sum += shaped * amp * fade;

        freq *= noiseLacunarity;
        amp *= noiseGain;
    }

    return sum;
}

// Returns vec2(signedDistance, normalizedElevation in [0, 1])
vec2 planetSdf(vec3 p)
{
    float r = length(p);
    if (r < 1e-4)
        return vec2(-planetRadius, 0.0);

    vec3 dir = p / r;
    float baseN = fnlGetNoise3D(gNoiseState, dir.x, dir.y, dir.z);
    float camDist = length(p - camPos);

    // Only evaluate LOD detail octaves near/above land (skip over deep ocean)
    float detailN = (baseN * terrainAmplitude > seaLevel - terrainAmplitude * 0.35)
        ? evalDetailNoise(dir, camDist)
        : 0.0;

    float terrainH = (baseN + detailN) * terrainAmplitude;
    float oceanR = planetRadius + seaLevel;
    float landR = planetRadius + terrainH;

    float surfaceR = max(oceanR, landR);
    float stepScale = (camDist < planetRadius * 0.25) ? 0.58 : 0.72;
    float d = (r - surfaceR) * stepScale;

    float elev;
    if (landR < oceanR)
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

vec3 getRayleighBeta()
{
    // Wavelength-dependent Rayleigh scattering coefficients per biome palette
    if (paletteIndex == 1) return vec3(19.5, 11.2, 6.8);   // Martian dusty salmon
    if (paletteIndex == 2) return vec3(7.2, 16.5, 34.0);   // Glacial crisp cyan-blue
    if (paletteIndex == 3) return vec3(22.0, 9.5, 4.5);    // Volcanic ember haze
    if (paletteIndex == 4) return vec3(11.5, 25.0, 19.5);  // Alien teal-violet
    return vec3(5.8, 13.5, 33.1);                          // Terran Earth-like blue
}

vec3 integrateAtmosphere(
    vec3 ro,
    vec3 rd,
    float tStart,
    float tEnd,
    vec3 sunDir,
    float innerR,
    float outerR,
    out vec3 transmittance)
{
    float thickness = max(0.001, outerR - innerR);
    float segLen = max(0.0, tEnd - tStart);
    if (segLen <= 0.0001 || glowStrength <= 0.001)
    {
        transmittance = vec3(1.0);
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
        vec3 attn = exp(-tau);
        sumR += attn * dR;
        sumM += attn * dM;
    }

    float mu = dot(rd, sunDir);
    float phaseR = 0.75 * (1.0 + mu * mu);
    float g = 0.76;
    float g2 = g * g;
    float phaseM = 1.5 * ((1.0 - g2) / (2.0 + g2)) * (1.0 + mu * mu) / pow(max(0.001, 1.0 + g2 - 2.0 * g * mu), 1.5);

    transmittance = exp(-(betaR * optViewR + betaM * 1.1 * optViewM));
    return (sumR * betaR * phaseR + sumM * betaM * phaseM) * (4.2 * glowStrength);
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
        vec2 terrainBounds = intersectSphere(ro, rd, gMaxTerrainR + max(0.05, terrainAmplitude * 0.1));
        bool hit = false;
        float t = 0.0;
        float hitElev = 0.5;

        if (terrainBounds.y >= 0.0)
        {
            // Keep base continental octaves identical between moving and still so ridged LOD
            // octaves always start at the same frequency and finalQuality adds strictly more detail.
            int baseOctaves = min(noiseOctaves, 4);
            initPlanetNoise(baseOctaves);

            float tStart = max(0.0, terrainBounds.x);
            float tEnd = terrainBounds.y;
            int maxSteps = finalQuality == 1
                ? (qualityTier == 2 ? 140 : (qualityTier == 1 ? 96 : 64))
                : 48;
            float baseEps = finalQuality == 1 ? 0.0025 : 0.008;
            float distEpsScale = finalQuality == 1 ? 0.00025 : 0.001;

            t = tStart;
            for (int i = 0; i < 140; i++)
            {
                if (i >= maxSteps || t > tEnd) break;
                vec3 p = ro + rd * t;
                vec2 res = planetSdf(p);
                if (res.x < max(baseEps, t * distEpsScale))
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
            float normEps = max(0.004, t * 0.0012);
            vec3 nor = calcNormal(pos, normEps);
            vec3 viewDir = -rd;
            bool isOcean = hitElev < 0.48;

            vec3 albedo = samplePalette(hitElev);
            if (!isOcean)
            {
                // Expose rocky cliff coloration on steep terrain slopes
                float slope = 1.0 - clamp(dot(nor, normalize(pos)), 0.0, 1.0);
                float rockMask = smoothstep(0.08, 0.34, slope);
                vec3 rockCol = samplePalette(0.84);
                albedo = mix(albedo, rockCol, rockMask * 0.85);
            }
            float surfRough = isOcean ? 0.16 : roughness;
            float surfMetal = isOcean ? 0.05 : metallic;

            float ndl = max(dot(nor, sunDir), 0.0);
            float shadowBias = max(terrainAmplitude * 0.006, max(0.01, t * 0.003));
            float shadow = (softShadows == 1 && ndl > 0.01)
                ? calcSoftShadow(pos + nor * shadowBias, sunDir, shadowBias * 2.5, gMaxTerrainR * 2.0)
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

            col = ambient + diffuse + specular;

            if (glowStrength <= 0.001)
            {
                float fog = 1.0 - exp(-t * fogDensity * (0.08 / max(1.0, planetRadius)));
                col = mix(col, bg + vec3(0.05, 0.09, 0.16), clamp(fog, 0.0, 0.65));
            }
        }

        // Physically-based Rayleigh + Mie atmospheric scattering across view segment
        float atmoStart = max(0.0, atmoBounds.x);
        float atmoEnd = hit ? min(t, atmoBounds.y) : atmoBounds.y;
        vec3 atmoTransmittance;
        vec3 inScatter = integrateAtmosphere(
            ro,
            rd,
            atmoStart,
            atmoEnd,
            sunDir,
            planetRadius + seaLevel,
            boundingRadius,
            atmoTransmittance);
        if (hit)
        {
            // Keep sky at full Rayleigh intensity while applying gentler aerial perspective to terrain
            const float aerialStrength = 0.24;
            vec3 groundTrans = mix(vec3(1.0), atmoTransmittance, aerialStrength);
            col = col * groundTrans + inScatter * aerialStrength;
        }
        else
        {
            col = col * atmoTransmittance + inScatter;
        }
    }

    col = col / (col + vec3(1.0));
    col = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    finalColor = vec4(col, 1.0);
}
