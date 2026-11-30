#version 100
precision highp float;

varying vec2 fragTexCoord;
varying vec4 fragColor;

uniform vec2 resolution;
uniform vec3 camPos;
uniform vec3 camForward;
uniform vec3 camRight;
uniform vec3 camUp;
uniform float tanHalfFov;

uniform vec3 sunDir;
uniform float planetRadius;
uniform float seaLevel;
uniform float boundingRadius;
uniform float glowStrength;
uniform int paletteIndex;

vec2 intersectSphere(vec3 ro, vec3 rd, float radius)
{
    float b = dot(ro, rd);
    float c = dot(ro, ro) - radius * radius;
    float h = b * b - c;
    if (h < 0.0) return vec2(-1.0);
    h = sqrt(h);
    return vec2(-b - h, -b + h);
}

vec3 hash33(vec3 p)
{
    p = fract(p * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return fract((p.xxy + p.yxx) * p.zyx);
}

vec3 starSpectralColor(float t)
{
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
    vec3 galPole = normalize(vec3(0.42, 0.50, 0.76));
    float galLat = dot(rd, galPole);
    float bandWide = exp(-galLat * galLat * 28.0);
    float bandCore = exp(-galLat * galLat * 95.0);

    vec3 galCenterDir = normalize(vec3(-0.78, 0.48, 0.40));
    float bulge = 0.45 + 0.75 * smoothstep(-0.2, 0.85, dot(rd, galCenterDir));
    col += vec3(0.0022, 0.0034, 0.0064) * bandWide;
    col += vec3(0.0060, 0.0048, 0.0036) * bandCore * bulge;

    col += starLayer(rd, 175.0, 0.991, 0.19, 2.8);
    float faintThresh = mix(0.985, 0.945, bandWide);
    col += starLayer(rd, 340.0, faintThresh, 0.22, 0.75 + bandCore * 0.65);
    return col;
}

vec3 renderSun(vec3 rd, vec3 sDir)
{
    float sunCos = dot(rd, sDir);
    if (sunCos <= 0.0)
        return vec3(0.0);

    float sinAng = length(cross(rd, sDir));
    float disc = 1.0 - smoothstep(0.00448, 0.00470, sinAng);
    float glare = exp(-sinAng * 125.0) * 1.25 + pow(sunCos, 650.0) * 1.10 + pow(sunCos, 42.0) * 0.16;
    vec3 sunWhite = vec3(1.0, 0.99, 0.97);
    return sunWhite * (disc * 34.0 + glare);
}

vec3 getRayleighBeta()
{
    if (paletteIndex == 1) return vec3(19.5, 11.2, 6.8);
    if (paletteIndex == 2) return vec3(7.2, 16.5, 34.0);
    if (paletteIndex == 3) return vec3(22.0, 9.5, 4.5);
    if (paletteIndex == 4) return vec3(11.5, 25.0, 19.5);
    return vec3(5.8, 13.5, 33.1);
}

vec3 integrateAtmosphere(
    vec3 ro,
    vec3 rd,
    float tStart,
    float tEnd,
    vec3 sDir,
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
    const float HR = 0.18;
    const float HM = 0.07;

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
    sunTransmittance = exp(-viewTau * 2.6);
    return (sumR * betaR * phaseR + sumM * betaM * phaseM) * (4.2 * glowStrength);
}

void main()
{
    vec2 ndc = (gl_FragCoord.xy / max(vec2(1.0), resolution)) * 2.0 - 1.0;
    float aspect = resolution.x / max(1.0, resolution.y);

    vec3 rd = normalize(
        camForward
        + camRight * (ndc.x * aspect * tanHalfFov)
        + camUp * (ndc.y * tanHalfFov));
    vec3 ro = camPos;
    vec3 sDir = normalize(sunDir);

    vec3 bg = renderSpaceBackground(rd);
    vec3 sunCol = renderSun(rd, sDir);
    vec3 col = bg + sunCol;

    vec2 atmoBounds = intersectSphere(ro, rd, boundingRadius);
    if (atmoBounds.y > 0.0 && glowStrength > 0.001)
    {
        float innerR = planetRadius + seaLevel;
        float atmoStart = max(0.0, atmoBounds.x);
        vec2 planetHit = intersectSphere(ro, rd, innerR * 0.996);
        float atmoEnd = (planetHit.x > 0.0) ? min(planetHit.x, atmoBounds.y) : atmoBounds.y;

        vec3 atmoTrans;
        vec3 sunTrans;
        vec3 inScatter = integrateAtmosphere(
            ro, rd, atmoStart, atmoEnd, sDir, innerR, boundingRadius, atmoTrans, sunTrans);
        col = bg * atmoTrans + sunCol * sunTrans + inScatter;
    }

    col = col / (col + vec3(1.0));
    col = pow(clamp(col, 0.0, 1.0), vec3(1.0 / 2.2));
    gl_FragColor = vec4(col, 1.0);
}
