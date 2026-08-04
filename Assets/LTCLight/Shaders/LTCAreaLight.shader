Shader "LTCLight/AreaLightVolume"
{
    Properties
    {
        _StencilRef ("Stencil Ref", Int) = 0
        _StencilReadMask ("Stencil Read Mask", Int) = 255
        [Enum(Always, 8, Equal, 3)] _StencilComp ("Stencil Comp", Float) = 8
        _Udon_LTCGI_lut1("LUT Mat", 2D) = "white" {}
        _Udon_LTCGI_lut2("LUT Mag", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "DisableBatching"="False" }

        Cull Front
        ZWrite Off
        ZTest Always
        Blend One One

        Pass
        {
            Stencil
            {
                Ref [_StencilRef]
                Comp [_StencilComp]
                Pass Keep
                Fail Keep
                ZFail Keep
                ReadMask [_StencilReadMask]
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_instancing

            #include "HLSLSupport.cginc"
            #include "UnityShaderVariables.cginc"
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "UnityPBSLighting.cginc"
            #include "AutoLight.cginc"

            #include "LTCLightCore.cginc"

            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            sampler2D _CameraGBufferTexture0;
            sampler2D _CameraGBufferTexture1;
            sampler2D _CameraGBufferTexture2;

            Texture3D<float4> _LTC_ShadowSdfTex;
            SamplerState sampler_LTC_ShadowSdfTex;

            UNITY_INSTANCING_BUFFER_START(LTCLightProps)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_V0)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_V1)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_V2)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_V3)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_LightColorIntensity)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_Params)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_ShadowSdfMin)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_ShadowSdfInvSize)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_ShadowParams)
                UNITY_DEFINE_INSTANCED_PROP(float, _LTC_ShadowCorners)
                UNITY_DEFINE_INSTANCED_PROP(float4, _LTC_ShadowAdaptive)
            UNITY_INSTANCING_BUFFER_END(LTCLightProps)

            #define LTCLIGHT_V0 UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_V0)
            #define LTCLIGHT_V1 UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_V1)
            #define LTCLIGHT_V2 UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_V2)
            #define LTCLIGHT_V3 UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_V3)
            #define LTCLIGHT_COLOR_INTENSITY UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_LightColorIntensity)
            #define LTCLIGHT_PARAMS UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_Params)
            #define LTCLIGHT_SHADOW_SDF_MIN UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_ShadowSdfMin)
            #define LTCLIGHT_SHADOW_SDF_INVSIZE UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_ShadowSdfInvSize)
            #define LTCLIGHT_SHADOW_PARAMS UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_ShadowParams)
            #define LTCLIGHT_SHADOW_CORNERS UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_ShadowCorners)
            #define LTCLIGHT_SHADOW_ADAPTIVE UNITY_ACCESS_INSTANCED_PROP(LTCLightProps, _LTC_ShadowAdaptive)

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float2 UnStereo(float2 uv)
            {
                #if UNITY_SINGLE_PASS_STEREO
                    float4 scaleOffset = unity_StereoScaleOffset[unity_StereoEyeIndex];
                    uv = (uv - scaleOffset.zw) / scaleOffset.xy;
                #endif
                return uv;
            }

            float3 WorldFromDepthTexture(float2 uv, out float depth01)
            {
                uv = UnStereo(uv);
                depth01 = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                #ifdef UNITY_REVERSED_Z
                    depth01 = 1.0 - depth01;
                #endif

                float4 clipPos = float4(uv * 2.0 - 1.0, depth01 * 2.0 - 1.0, 1.0);
                float4 viewPos4 = mul(unity_CameraInvProjection, clipPos);
                float3 viewPos = viewPos4.xyz / viewPos4.w;
                #if !defined(ASE_SRP_VERSION) || ASE_SRP_VERSION <= 70301
                    viewPos *= float3(1, 1, -1);
                #endif
                return mul(unity_CameraToWorld, float4(viewPos, 1.0)).xyz;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            // Soft shadow via fixed-step sampling with optional adaptive step
            // count. Each sample contributes the classic k*h/t clearance; the
            // minimum wins.
            //
            // Adaptive mode keeps the sample density at least as fine as the
            // requested uniform steps near occluder surfaces (where the SDF
            // clearance h is small and thin edges/occluders would otherwise be
            // skipped), while expanding the step in open space up to
            // seg * maxFactor. Skipped open-space samples have large h, so
            // their k*h/t is far from the minimum and they cannot affect the
            // result. The worst-case sample count is bounded by
            // ceil(steps / minFactor), so the performance ceiling is explicit.
            float LTCLight_SoftShadow(
                float3 worldPos,
                float3 worldNorm,
                float3 target,
                float k,
                float bias,
                float steps,
                float4 adaptive)
            {
                float3 toTarget = target - worldPos;
                float maxT = length(toTarget);
                if (maxT < 1e-5) return 1.0;
                float3 rd = toTarget / maxT;

                float3 ro = worldPos + worldNorm * bias;

                float3 bmin = LTCLIGHT_SHADOW_SDF_MIN.xyz;
                float3 bmax = bmin + 1.0 / max(LTCLIGHT_SHADOW_SDF_INVSIZE.xyz, 1e-6);

                // Ray / AABB slab intersection. Rays may start outside the
                // bake box (receivers outside the baked volume); marching
                // begins at the box entry point instead of bailing out.
                float tNear = 0.0;
                float tFar = maxT;
                if (abs(rd.x) > 1e-6)
                {
                    float t1 = (bmin.x - ro.x) / rd.x;
                    float t2 = (bmax.x - ro.x) / rd.x;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    tNear = max(tNear, t1);
                    tFar = min(tFar, t2);
                }
                if (abs(rd.y) > 1e-6)
                {
                    float t1 = (bmin.y - ro.y) / rd.y;
                    float t2 = (bmax.y - ro.y) / rd.y;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    tNear = max(tNear, t1);
                    tFar = min(tFar, t2);
                }
                if (abs(rd.z) > 1e-6)
                {
                    float t1 = (bmin.z - ro.z) / rd.z;
                    float t2 = (bmax.z - ro.z) / rd.z;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    tNear = max(tNear, t1);
                    tFar = min(tFar, t2);
                }
                if (tNear > tFar) return 1.0;

                float t0 = max(tNear, bias);
                float t1 = min(tFar, maxT);
                if (t1 <= t0) return 1.0;

                float seg = (t1 - t0) / max(steps, 1.0);
                float res = 1.0;
                float t = t0 + seg * 0.5;

                float adaptiveOn = adaptive.x > 0.5;
                float stepScale = max(adaptive.y, 0.1);
                float minFactor = clamp(adaptive.z, 0.1, 1.0);
                float effMinFactor = adaptiveOn ? minFactor : 1.0;
                float minStep = seg * effMinFactor;
                float maxStep = seg * max(adaptive.w, 1.0);
                float maxStepsF = ceil(steps / effMinFactor);

                for (int i = 0; i < 264; i++)
                {
                    if ((float)i >= maxStepsF || t >= t1) break;
                    float3 p = ro + rd * t;
                    float3 uvw = (p - bmin) * LTCLIGHT_SHADOW_SDF_INVSIZE.xyz;
                    float h = max(_LTC_ShadowSdfTex.SampleLevel(sampler_LTC_ShadowSdfTex, saturate(uvw), 0).r, 1e-4);
                    res = min(res, k * h / t);
                    if (res < 0.0001) break;

                    if (adaptiveOn)
                    {
                        t += clamp(h * stepScale, minStep, maxStep);
                    }
                    else
                    {
                        t += seg;
                    }
                }
                res = saturate(res);
                return res * res * (3.0 - 2.0 * res);
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.pos.xy * (_ScreenParams.zw - 1.0);

                float depth01;
                float3 worldPos = WorldFromDepthTexture(uv, depth01);
                if (depth01 > 0.999999) return 0;

                float3 lightCenter = (LTCLIGHT_V0.xyz + LTCLIGHT_V1.xyz + LTCLIGHT_V2.xyz + LTCLIGHT_V3.xyz) * 0.25;
                float3 toLightCenter = lightCenter - worldPos;
                float distToCenter = length(toLightCenter);
                float range = LTCLIGHT_PARAMS.x;
                if (distToCenter > range) return 0;

                half4 g0 = tex2D(_CameraGBufferTexture0, uv);
                half4 g1 = tex2D(_CameraGBufferTexture1, uv);
                half4 g2 = tex2D(_CameraGBufferTexture2, uv);
                UnityStandardData data = UnityStandardDataFromGbuffer(g0, g1, g2);

                float3 worldNorm = LTCLight_SafeNormalize((float3)data.normalWorld);
                float3 viewDir = LTCLight_SafeNormalize(_WorldSpaceCameraPos - worldPos);

                float smoothness = data.smoothness;
                float perceptualRoughness = SmoothnessToPerceptualRoughness(smoothness);
                float roughness = saturate(perceptualRoughness);

                float theta = LTCLight_acos_fast(dot(worldNorm, viewDir));
                float2 lutUv = float2(roughness, theta / (0.5 * UNITY_PI));
                lutUv = lutUv * LTCLight_LutScale + LTCLight_LutBias;

                float4 t = _Udon_LTCGI_lut1.SampleLevel(LTCGI_SAMPLER, lutUv, 0);
                if (!any(t)) return 0;
                float3x3 Minv = float3x3(
                    float3(1, 0, t.w),
                    float3(0, t.z, 0),
                    float3(t.y, 0, t.x)
                );

                float spec_amp = 1.0;
                #ifndef LTCGI_DISABLE_LUT2
                    spec_amp = _Udon_LTCGI_lut2.SampleLevel(LTCGI_SAMPLER, lutUv, 0).x;
                #endif

                float3 T1p = viewDir - worldNorm * dot(viewDir, worldNorm);
                float useX = step(0.999, abs(worldNorm.y));
                float3 axis = lerp(float3(0, 1, 0), float3(1, 0, 0), useX);
                float3 T1s = LTCLight_SafeNormalize(cross(axis, worldNorm));
                float3 T1 = LTCLight_SafeNormalize(T1p + T1s * 1e-4);
                float3 T2 = cross(worldNorm, T1);
                float3x3 identityBrdf = float3x3(float3(T1), float3(T2), float3(worldNorm));
                Minv = mul(Minv, identityBrdf);

                float3 Lw[4];
                Lw[0] = LTCLIGHT_V0.xyz - worldPos;
                Lw[1] = LTCLIGHT_V1.xyz - worldPos;
                Lw[2] = LTCLIGHT_V2.xyz - worldPos;
                Lw[3] = LTCLIGHT_V3.xyz - worldPos;

                float3 screenNorm = cross(Lw[1] - Lw[0], Lw[2] - Lw[0]);
                float facing = dot(screenNorm, Lw[0]);
                bool flipWinding = false;
                if (LTCLIGHT_PARAMS.y <= 0.5)
                {
                    if (facing < 0) return 0;
                }
                else
                {
                    flipWinding = facing < 0;
                }

                if (flipWinding)
                {
                    float3 tmp = Lw[1];
                    Lw[1] = Lw[2];
                    Lw[2] = tmp;
                }

                float3 outCol = 0;
                float3 lightColor = LTCLIGHT_COLOR_INTENSITY.rgb * LTCLIGHT_COLOR_INTENSITY.a;
                if (LTCLIGHT_PARAMS.z > 0.5)
                {
                    float diffIntensity = LTCLight_EvaluateIntensity(Lw[0], Lw[1], Lw[2], Lw[3], identityBrdf);
                    outCol += data.diffuseColor * (diffIntensity * lightColor);
                }

                if (LTCLIGHT_PARAMS.w > 0.5)
                {
                    float specIntensity = LTCLight_EvaluateIntensity(Lw[0], Lw[1], Lw[2], Lw[3], Minv);
                    outCol += data.specularColor * (specIntensity * lightColor * spec_amp);
                }

                if (LTCLIGHT_SHADOW_PARAMS.x > 0.5)
                {
                    float k = LTCLIGHT_SHADOW_PARAMS.y;
                    float bias = LTCLIGHT_SHADOW_PARAMS.z;
                    float steps = LTCLIGHT_SHADOW_PARAMS.w;
                    float shadowAtt;
                    if (LTCLIGHT_SHADOW_CORNERS > 1.5)
                    {
                        shadowAtt = 0.0;
                        shadowAtt += LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V0.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE);
                        shadowAtt += LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V1.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE);
                        shadowAtt += LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V2.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE);
                        shadowAtt += LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V3.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE);
                        shadowAtt *= 0.25;
                    }
                    else if (LTCLIGHT_SHADOW_CORNERS > 0.5)
                    {
                        // Two diagonal corners: their average has the same
                        // centroid as the full quad, so the penumbra stays
                        // close to the 4-corner result at half the cost.
                        shadowAtt = 0.5 * (
                            LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V0.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE)
                            + LTCLight_SoftShadow(worldPos, worldNorm, LTCLIGHT_V3.xyz, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE));
                    }
                    else
                    {
                        shadowAtt = LTCLight_SoftShadow(worldPos, worldNorm, lightCenter, k, bias, steps, LTCLIGHT_SHADOW_ADAPTIVE);
                    }
                    outCol *= shadowAtt;
                }

                float edgeFalloff = 1 - smoothstep(0, range, distToCenter);
                return half4(outCol * edgeFalloff, 1);
            }
            ENDCG
        }
    }

    Fallback Off
}
