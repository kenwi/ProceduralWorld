in vec3 fragWorldPos;
in vec3 fragNormal;
in vec2 fragTexCoord;
in vec4 fragColor;

uniform vec3 sunDir;
uniform vec3 camPos;
uniform int seed;
uniform float planetRotation;
uniform float planetRadius;
uniform float seaLevel;
uniform float boundingRadius;
uniform float glowStrength;
uniform float roughness;
uniform float metallic;
uniform int headlamp;
uniform int paletteIndex;
uniform int wireframeMode;
uniform sampler2D paletteLut;

out vec4 finalColor;

const float PALETTE_COUNT = 6.0;

vec2 intersectSphere(vec3 ro, vec3 rd, float radius)
{
    float b = dot(ro, rd);
    float c = dot(ro, ro) - radius * radius;
    float h = b * b - c;
    if (h < 0.0) return vec2(-1.0);
    h = sqrt(h);
    return vec2(-b - h, -b + h);
}

vec3 samplePalette(float t)
{
    float u = clamp(t, 0.0, 1.0);
    float v = (float(paletteIndex) + 0.5) / PALETTE_COUNT;
    return texture(paletteLut, vec2(u, v)).rgb;
}

vec3 toPlanetLocal(vec3 dir)
{
    float c = cos(planetRotation);
    float s = sin(planetRotation);
    return vec3(dir.x * c - dir.z * s, dir.y, dir.x * s + dir.z * c);
}

vec3 computeSeedOffset()
{
    float s = float(seed);
    return vec3(mod(s * 17.137, 251.0), mod(s * 31.293, 251.0), mod(s * 47.419, 251.0));
}

// Ashima 3D Simplex Noise (exact match to planet.frag)
vec4 permute(vec4 x) { return mod(((x * 34.0) + 1.0) * x, 289.0); }
vec4 taylorInvSqrt(vec4 r) { return 1.79284291400159 - 0.85373472095314 * r; }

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

// Multi-scale continuous continental relief:
// - Broad rolling hills & plateaus across all land (no dead-flat plains)
// - Domain-warped linear/arcuate tectonic belts (no circular mountain blobs)
// - Ridged mountain ranges & foothills transitioning smoothly from lowlands
float evalTerrainDetail(vec3 localDir, vec3 seedOffset)
{
    vec3 off = seedOffset + vec3(29.3, -19.7, 41.1);

    // 1. Continuous continental hills & plateaus (present everywhere on land)
    float hills = simplex3D(localDir * 5.5 + off * 0.41) * 0.50
                + simplex3D(localDir * 13.0 + off * 0.73 + vec3(7.1, -3.4, 12.6)) * 0.32
                + simplex3D(localDir * 29.0 + off * 1.13 + vec3(-9.3, 14.2, -5.8)) * 0.18;

    // 2. Elongated tectonic belts via domain-warped ridge mask (forms linear ranges, not round blobs)
    vec3 warp = vec3(
        simplex3D(localDir * 2.4 + seedOffset * 0.5),
        simplex3D(localDir * 2.4 + seedOffset * 0.5 + vec3(19.1, -7.3, 4.2)),
        simplex3D(localDir * 2.4 + seedOffset * 0.5 + vec3(-8.4, 13.7, -11.5))) * 0.35;
    float beltRidge = 1.0 - abs(simplex3D((localDir + warp) * 3.1 + seedOffset * 0.73 + vec3(11.4, -6.8, 19.2)));
    float mountainMask = smoothstep(0.45, 0.88, beltRidge);
    float rangeWeight = mix(0.22, 1.0, mountainMask);

    // 3. Multi-octave ridged mountains & foothills
    float r1 = 1.0 - abs(simplex3D(localDir * 22.0 + off));
    float r2 = 1.0 - abs(simplex3D(localDir * 54.0 + off + vec3(11.3, 7.9, 5.7)));
    float r3 = 1.0 - abs(simplex3D(localDir * 130.0 + off + vec3(-17.4, 21.8, -9.2)));
    float ridges = (r1 * r1 * 0.52 + r2 * r2 * 0.32 + r3 * r3 * 0.16) * rangeWeight;

    return hills * 0.24 + ridges * 0.76;
}

vec3 perturbMountainNormal(vec3 surfDir, vec3 nor, vec3 localDir, vec3 seedOffset, float landElev, float camDist, bool isOcean)
{
    if (isOcean)
        return nor;

    vec3 upRef = abs(surfDir.y) < 0.98 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 tangent = normalize(cross(upRef, surfDir));
    vec3 bitangent = cross(surfDir, tangent);

    vec3 localTan = toPlanetLocal(tangent);
    vec3 localBit = toPlanetLocal(bitangent);

    // Scale finite-difference step gently with camera distance to stay anti-aliased
    float eps = clamp(camDist / max(1.0, planetRadius) * 0.0022, 0.00018, 0.0032);
    float h0 = evalTerrainDetail(localDir, seedOffset);
    float hx = evalTerrainDetail(normalize(localDir + localTan * eps), seedOffset);
    float hy = evalTerrainDetail(normalize(localDir + localBit * eps), seedOffset);

    float landMask = smoothstep(0.0, 0.06, landElev);
    float gx = (hx - h0) / eps;
    float gy = (hy - h0) / eps;

    return normalize(nor - (tangent * gx + bitangent * gy) * (0.0042 * landMask));
}

// Koppen / Hadley-cell climate-zone biome shading (exact match to planet.frag)
vec3 computeClimateAlbedo(vec3 dir, vec3 nor, vec3 localDir, vec3 seedOffset, float hitElev, bool isOcean, out float iceMask)
{
    iceMask = 0.0;

    float lat = asin(clamp(abs(dir.y), 0.0, 1.0)) / 1.5707963;

    float mLow = simplex3D(localDir * 2.1 + seedOffset + vec3(51.7, 17.3, -23.9));
    float mHigh = simplex3D(localDir * 4.7 + seedOffset + vec3(-19.1, 63.4, 37.2));
    float moistureNoise = mLow * 0.7 + mHigh * 0.3;
    float tempNoise = simplex3D(localDir * 2.6 + seedOffset + vec3(83.2, -41.5, 11.8));

    if (paletteIndex == 5)
    {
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

    if (isOcean)
    {
        vec3 oceanCol = samplePalette(hitElev);
        oceanCol = mix(oceanCol, oceanCol * vec3(0.86, 0.92, 1.02), smoothstep(0.45, 0.85, lat));
        float seaIce = smoothstep(0.79, 0.86, lat + tempNoise * 0.065 + mHigh * 0.025);
        vec3 packIce = mix(vec3(0.78, 0.86, 0.93), vec3(0.90, 0.94, 0.98), clamp(0.5 + 0.5 * mHigh, 0.0, 1.0));
        iceMask = seaIce;
        return mix(oceanCol, packIce, seaIce);
    }

    float temp = cos(lat * 1.5707963);
    temp -= landElev * 0.72;
    temp += tempNoise * 0.085;
    temp = clamp(temp, 0.0, 1.0);

    float itcz = 0.40 * exp(-pow(lat / 0.14, 2.0));
    float subtropicalDry = -0.50 * exp(-pow((lat - 0.28) / 0.13, 2.0));
    float ferrelWet = 0.26 * exp(-pow((lat - 0.58) / 0.15, 2.0));
    float coastalHumidity = 0.12 * exp(-landElev * 7.0);
    float moisture = clamp(0.48 + itcz + subtropicalDry + ferrelWet + coastalHumidity + moistureNoise * 0.30, 0.0, 1.0);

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

    vec3 hotBiome = mix(colDesert, colSavanna, smoothstep(0.24, 0.48, moisture));
    hotBiome = mix(hotBiome, colRainforest, smoothstep(0.52, 0.78, moisture));

    vec3 tempBiome = mix(colDesert * 0.85 + colSteppe * 0.15, colSteppe, smoothstep(0.18, 0.40, moisture));
    tempBiome = mix(tempBiome, colTempForest, smoothstep(0.42, 0.70, moisture));

    vec3 coldBiome = mix(colTundra, colTaiga, smoothstep(0.32, 0.62, moisture));

    vec3 albedo = mix(coldBiome, tempBiome, smoothstep(0.26, 0.52, temp));
    albedo = mix(albedo, hotBiome, smoothstep(0.58, 0.82, temp));

    float beachMask = (1.0 - smoothstep(0.0, 0.035, landElev)) * smoothstep(0.24, 0.40, temp);
    albedo = mix(albedo, colBeach, beachMask * 0.75);

    float slope = 1.0 - clamp(dot(nor, dir), 0.0, 1.0);
    float rockMask = smoothstep(0.06, 0.28, slope);
    vec3 rockCol = mix(vec3(0.25, 0.23, 0.21), vec3(0.46, 0.32, 0.21), (1.0 - moisture) * smoothstep(0.45, 0.75, temp));
    albedo = mix(albedo, rockCol, rockMask * 0.85);

    float snowMask = 1.0 - smoothstep(0.14, 0.26, temp);
    float polarBoost = smoothstep(0.74, 0.84, lat + tempNoise * 0.05);
    snowMask = clamp(max(snowMask, polarBoost), 0.0, 1.0);
    snowMask *= (1.0 - smoothstep(0.28, 0.55, slope) * 0.7);
    albedo = mix(albedo, colSnow, snowMask);
    iceMask = snowMask;

    return albedo;
}

vec3 getRayleighBeta()
{
    if (paletteIndex == 1) return vec3(19.5, 11.2, 6.8);
    if (paletteIndex == 2) return vec3(7.2, 16.5, 34.0);
    if (paletteIndex == 3) return vec3(22.0, 9.5, 4.5);
    if (paletteIndex == 4) return vec3(11.5, 25.0, 19.5);
    return vec3(5.8, 13.5, 33.1);
}

vec3 computeSunTransmittance(vec3 pos, vec3 sDir, float innerR, float outerR)
{
    if (glowStrength <= 0.001)
        return vec3(1.0);

    float thickness = max(0.001, outerR - innerR);
    vec2 sunAtmo = intersectSphere(pos, sDir, outerR);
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
        vec3 sp = pos + sDir * ((float(j) + 0.5) * sunStep);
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
    vec3 sDir,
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
    const float HR = 0.18;
    const float HM = 0.07;

    const int VIEW_STEPS = 6;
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

        vec2 planetHit = intersectSphere(p, sDir, innerR * 0.992);
        if (planetHit.x > 0.0)
            continue;

        vec2 sunAtmo = intersectSphere(p, sDir, outerR);
        float sunSeg = max(0.0, sunAtmo.y);
        float sunStep = sunSeg / float(SUN_STEPS);
        float optSunR = 0.0;
        float optSunM = 0.0;

        for (int j = 0; j < SUN_STEPS; j++)
        {
            vec3 sp = p + sDir * ((float(j) + 0.5) * sunStep);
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

    float mu = dot(rd, sDir);
    float phaseR = 0.75 * (1.0 + mu * mu);
    float g = 0.76;
    float g2 = g * g;
    float phaseM = 1.5 * ((1.0 - g2) / (2.0 + g2)) * (1.0 + mu * mu) / pow(max(0.001, 1.0 + g2 - 2.0 * g * mu), 1.5);

    vec3 viewTau = betaR * optViewR + betaM * 1.1 * optViewM;
    transmittance = exp(-viewTau);
    return (sumR * betaR * phaseR + sumM * betaM * phaseM) * (4.2 * glowStrength);
}

void main()
{
    if (wireframeMode == 1)
    {
        finalColor = vec4(fragColor.rgb, 1.0);
        return;
    }

    vec3 N = normalize(fragNormal);
    vec3 L = normalize(sunDir);
    vec3 toFrag = fragWorldPos - camPos;
    float t = length(toFrag);
    vec3 rd = toFrag / max(1e-4, t);
    vec3 V = -rd;
    vec3 surfDir = normalize(fragWorldPos);

    float hitElev = fragTexCoord.x;
    bool isOcean = (paletteIndex != 5) && (hitElev < 0.48);

    vec3 localDir = toPlanetLocal(surfDir);
    vec3 seedOffset = computeSeedOffset();

    // Add continuous multi-scale hills & tectonic ridge detail so plains have gentle
    // relief and mountain chains form natural ranges from orbit down to ground.
    float landElev = clamp((hitElev - 0.48) / 0.52, 0.0, 1.0);
    float detailH = isOcean ? 0.0 : evalTerrainDetail(localDir, seedOffset);
    float detailedElev = isOcean ? hitElev : clamp(hitElev + (detailH - 0.18) * 0.22 * smoothstep(0.0, 0.06, landElev), 0.48, 1.0);
    vec3 shadeNor = perturbMountainNormal(surfDir, N, localDir, seedOffset, landElev, t, isOcean);

    float iceMask = 0.0;
    vec3 albedo = computeClimateAlbedo(surfDir, shadeNor, localDir, seedOffset, detailedElev, isOcean, iceMask);

    float surfRough = isOcean ? mix(0.16, 0.64, iceMask) : mix(roughness, 0.62, iceMask);
    float surfMetal = isOcean ? mix(0.05, 0.02, iceMask) : metallic;

    float innerR = planetRadius + seaLevel;
    vec3 sunLightCol = computeSunTransmittance(fragWorldPos, L, innerR, boundingRadius);

    float ndl = max(dot(shadeNor, L), 0.0);
    vec3 H = normalize(L + V);
    float ndh = max(dot(shadeNor, H), 0.0);
    float ndv = max(dot(shadeNor, V), 0.0);
    float specPow = mix(96.0, 6.0, surfRough * surfRough);
    float fresnel = pow(1.0 - ndv, 5.0);
    vec3 f0 = mix(vec3(0.04), albedo, surfMetal);
    vec3 specColor = f0 + (1.0 - f0) * fresnel;
    float spec = pow(ndh, specPow) * (1.0 - surfRough * 0.65);

    float dayDot = dot(surfDir, L);
    float dayFactor = smoothstep(-0.18, 0.25, dayDot);
    vec3 dayAmbient = vec3(0.08, 0.11, 0.17);
    vec3 nightAmbient = (paletteIndex == 5)
        ? vec3(0.001, 0.0012, 0.0018)
        : vec3(0.004, 0.006, 0.012);

    vec3 diffuse = albedo * (1.0 - surfMetal * 0.7) * ndl * sunLightCol;
    vec3 specular = specColor * spec * ndl * (isOcean ? 1.4 : 0.7) * sunLightCol;
    vec3 ambient = albedo * mix(nightAmbient, dayAmbient, dayFactor);

    if (headlamp == 1)
    {
        float headNdl = max(dot(shadeNor, V), 0.0);
        diffuse += albedo * headNdl * 0.35;
    }

    vec3 col = ambient + diffuse + specular;

    if (glowStrength > 0.001)
    {
        vec2 atmoBounds = intersectSphere(camPos, rd, boundingRadius);
        if (atmoBounds.y > 0.0)
        {
            float atmoStart = max(0.0, atmoBounds.x);
            float atmoEnd = min(t, atmoBounds.y);
            if (atmoEnd > atmoStart)
            {
                vec3 atmoTrans;
                vec3 inScatter = integrateAtmosphere(
                    camPos, rd, atmoStart, atmoEnd, L, innerR, boundingRadius, atmoTrans);
                const float aerialStrength = 0.24;
                vec3 groundTrans = mix(vec3(1.0), atmoTrans, aerialStrength);
                col = col * groundTrans + inScatter * aerialStrength;
            }
        }
    }

    col = col / (col + vec3(1.0));
    col = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    finalColor = vec4(col, 1.0);
}
