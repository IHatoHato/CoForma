#ifndef COFORMA_FIGMA_SDF_INCLUDED
#define COFORMA_FIGMA_SDF_INCLUDED

// Signed distance to a rounded box centred at the origin. b = half size, r = corner radius.
float FigmaSdRoundBox(float2 p, float2 b, float r)
{
    r = min(r, min(b.x, b.y));
    float2 q = abs(p) - b + r;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

// Abramowitz-Stegun erf approximation (max error ~1.5e-7).
float FigmaErf(float x)
{
    float s = sign(x);
    x = abs(x);
    float t = 1.0 / (1.0 + 0.3275911 * x);
    float y = 1.0 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * exp(-x * x);
    return s * y;
}

// Coverage of the region d < 0, optionally gaussian blurred (sigma in the same units as d).
float FigmaCoverage(float d, float sigma, float aa)
{
    if (sigma < 0.5)
        return saturate(0.5 - d / aa);
    return 0.5 * (1.0 - FigmaErf(d / (sigma * 1.41421356)));
}

float3 FigmaSRGBToLinear(float3 c)
{
    c = saturate(c);
    return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4);
}

float3 FigmaLinearToSRGB(float3 c)
{
    c = max(c, 0.0);
    return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

float3 FigmaOutputColor(float3 srgb)
{
#ifdef UNITY_COLORSPACE_GAMMA
    return srgb;
#else
    return FigmaSRGBToLinear(srgb);
#endif
}

#endif
