#ifndef LTC_LIGHT_MINIMAL_INCLUDED
#define LTC_LIGHT_MINIMAL_INCLUDED

SamplerState sampler_LTCGI_trilinear_clamp_sampler;
#define LTCGI_SAMPLER sampler_LTCGI_trilinear_clamp_sampler

Texture2D<float4> _Udon_LTCGI_lut1;
Texture2D<float4> _Udon_LTCGI_lut2;

static const float LTCLight_LutSize = 256.0;
static const float LTCLight_LutScale = (LTCLight_LutSize - 1.0) / LTCLight_LutSize;
static const float LTCLight_LutBias = 0.5 / LTCLight_LutSize;

float3 LTCLight_SafeNormalize(float3 v)
{
    return v * rsqrt(max(dot(v, v), 1e-12));
}

float LTCLight_acos_fast(float inX)
{
    inX = clamp(inX, -1.0, 1.0);
    float x = abs(inX);
    float res = -0.156583f * x + UNITY_HALF_PI;
    res *= sqrt(1.0f - x);
    return (inX >= 0) ? res : UNITY_PI - res;
}

float3 LTCLight_IntegrateEdge(float3 v1, float3 v2)
{
    float x = dot(v1, v2);
    float y = abs(x);

    float a = 0.8543985 + (0.4965155 + 0.0145206 * y) * y;
    float b = 3.4175940 + (4.1616724 + y) * y;
    float vv = a / b;
    float theta_sintheta = (x > 0.0) ? vv : 0.5 * rsqrt(max(1.0 - x * x, 1e-7)) - vv;

    return cross(v1, v2) * theta_sintheta;
}

void LTCLight_ClipQuadToHorizon(inout float3 L[5], out int n)
{
    uint config = 0;
    if (L[0].z > 0.0) config += 1;
    if (L[1].z > 0.0) config += 2;
    if (L[2].z > 0.0) config += 4;
    if (L[3].z > 0.0) config += 8;

    n = 0;

    [forcecase]
    switch (config)
    {
        case 13:
            n = 5;
            L[4] = L[3];
            L[3] = L[2];
            L[2] = -L[1].z * L[2] + L[2].z * L[1];
            L[1] = -L[1].z * L[0] + L[0].z * L[1];
            break;
        case 15:
            n = 4;
            break;
        case 9:
            n = 4;
            L[1] = -L[1].z * L[0] + L[0].z * L[1];
            L[2] = -L[2].z * L[3] + L[3].z * L[2];
            break;
        case 0:
            break;
        case 1:
            n = 3;
            L[1] = -L[1].z * L[0] + L[0].z * L[1];
            L[2] = -L[3].z * L[0] + L[0].z * L[3];
            L[3] = L[0];
            break;
        case 2:
            n = 3;
            L[0] = -L[0].z * L[1] + L[1].z * L[0];
            L[2] = -L[2].z * L[1] + L[1].z * L[2];
            L[3] = L[0];
            break;
        case 3:
            n = 4;
            L[2] = -L[2].z * L[1] + L[1].z * L[2];
            L[3] = -L[3].z * L[0] + L[0].z * L[3];
            break;
        case 4:
            n = 3;
            L[0] = -L[3].z * L[2] + L[2].z * L[3];
            L[1] = -L[1].z * L[2] + L[2].z * L[1];
            L[3] = L[0];
            break;
        case 5:
            break;
        case 6:
            n = 4;
            L[0] = -L[0].z * L[1] + L[1].z * L[0];
            L[3] = -L[3].z * L[2] + L[2].z * L[3];
            break;
        case 7:
            n = 5;
            L[4] = -L[3].z * L[0] + L[0].z * L[3];
            L[3] = -L[3].z * L[2] + L[2].z * L[3];
            break;
        case 8:
            n = 3;
            L[0] = -L[0].z * L[3] + L[3].z * L[0];
            L[1] = -L[2].z * L[3] + L[3].z * L[2];
            L[2] = L[3];
            break;
        case 10:
            break;
        case 11:
            n = 5;
            L[4] = L[3];
            L[3] = -L[2].z * L[3] + L[3].z * L[2];
            L[2] = -L[2].z * L[1] + L[1].z * L[2];
            break;
        case 12:
            n = 4;
            L[1] = -L[1].z * L[2] + L[2].z * L[1];
            L[0] = -L[0].z * L[3] + L[3].z * L[0];
            break;
        case 14:
            n = 5;
            L[4] = -L[0].z * L[3] + L[3].z * L[0];
            L[0] = -L[0].z * L[1] + L[1].z * L[0];
            break;
        default:
            break;
    }

    if (n == 3)
        L[3] = L[0];
    if (n == 4)
        L[4] = L[0];
}

float LTCLight_EvaluateIntensity(float3 Lw0, float3 Lw1, float3 Lw2, float3 Lw3, float3x3 Minv)
{
    float3 L[5];
    L[0] = mul(Minv, Lw0);
    L[1] = mul(Minv, Lw1);
    L[2] = mul(Minv, Lw3);
    L[3] = mul(Minv, Lw2);
    L[4] = 0;

    int n;
    LTCLight_ClipQuadToHorizon(L, n);
    if (n == 0) return 0;

    L[0] = LTCLight_SafeNormalize(L[0]);
    L[1] = LTCLight_SafeNormalize(L[1]);
    L[2] = LTCLight_SafeNormalize(L[2]);
    L[3] = LTCLight_SafeNormalize(L[3]);

    float sum = 0;
    sum += LTCLight_IntegrateEdge(L[0], L[1]).z;
    sum += LTCLight_IntegrateEdge(L[1], L[2]).z;
    sum += LTCLight_IntegrateEdge(L[2], L[3]).z;
    [branch]
    if (n >= 4)
    {
        L[4] = LTCLight_SafeNormalize(L[4]);
        sum += LTCLight_IntegrateEdge(L[3], L[4]).z;
        [branch]
        if (n == 5)
            sum += LTCLight_IntegrateEdge(L[4], L[0]).z;
    }

    return abs(sum);
}

float3 LTCLight_Bilerp(float3 v0, float3 v1, float3 v2, float3 v3, float2 uv)
{
    float3 left = lerp(v0, v1, uv.y);
    float3 right = lerp(v2, v3, uv.y);
    return lerp(left, right, uv.x);
}

float2 LTCLight_TransformUV(float2 uv, float4 st)
{
    return uv * st.xy + st.zw;
}

void LTCLight_BuildSubRect(
    float3 v0,
    float3 v1,
    float3 v2,
    float3 v3,
    float2 uvMin,
    float2 uvMax,
    out float3 outV0,
    out float3 outV1,
    out float3 outV2,
    out float3 outV3)
{
    outV0 = LTCLight_Bilerp(v0, v1, v2, v3, float2(uvMin.x, uvMin.y));
    outV1 = LTCLight_Bilerp(v0, v1, v2, v3, float2(uvMin.x, uvMax.y));
    outV2 = LTCLight_Bilerp(v0, v1, v2, v3, float2(uvMax.x, uvMin.y));
    outV3 = LTCLight_Bilerp(v0, v1, v2, v3, float2(uvMax.x, uvMax.y));
}

#endif
