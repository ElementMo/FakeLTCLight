Shader "LTCLightMinimal/Area Light Volume"
{
    Properties
    {
        _StencilRef ("Stencil Ref", Int) = 0
        _StencilReadMask ("Stencil Read Mask", Int) = 255
        [Enum(Always, 8, Equal, 3)] _StencilComp ("Stencil Comp", Float) = 8
        _LTC_EmissionTex ("Emission Texture", 2D) = "white" {}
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

            #include "HLSLSupport.cginc"
            #include "UnityShaderVariables.cginc"
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "UnityPBSLighting.cginc"
            #include "AutoLight.cginc"

            #include "LTCLightMinimal_LTC.cginc"

            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            sampler2D _CameraGBufferTexture0;
            sampler2D _CameraGBufferTexture1;
            sampler2D _CameraGBufferTexture2;
            sampler2D _LTC_EmissionTex;

            float4 _LTC_V0;
            float4 _LTC_V1;
            float4 _LTC_V2;
            float4 _LTC_V3;
            float4 _LTC_LightColorIntensity;
            float4 _LTC_Params;
            float4 _LTC_EmissionTex_ST;
            float4 _LTC_TextureParams;

            static const int LTCLight_MaxTextureSamples = 2;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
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
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 uv = i.pos.xy * (_ScreenParams.zw - 1.0);

                float depth01;
                float3 worldPos = WorldFromDepthTexture(uv, depth01);
                if (depth01 > 0.999999) return 0;

                float3 lightCenter = (_LTC_V0.xyz + _LTC_V1.xyz + _LTC_V2.xyz + _LTC_V3.xyz) * 0.25;
                float3 toLightCenter = lightCenter - worldPos;
                float distToCenter = length(toLightCenter);
                float range = _LTC_Params.x;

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
                Lw[0] = _LTC_V0.xyz - worldPos;
                Lw[1] = _LTC_V1.xyz - worldPos;
                Lw[2] = _LTC_V2.xyz - worldPos;
                Lw[3] = _LTC_V3.xyz - worldPos;

                float3 screenNorm = cross(Lw[1] - Lw[0], Lw[2] - Lw[0]);
                float facing = dot(screenNorm, Lw[0]);
                bool flipWinding = false;
                if (_LTC_Params.y <= 0.5)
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
                float3 lightColor = _LTC_LightColorIntensity.rgb * _LTC_LightColorIntensity.a;
                bool useEmissionTexture = _LTC_TextureParams.x > 0.5;

                if (!useEmissionTexture)
                {
                    if (_LTC_Params.z > 0.5)
                    {
                        float diffIntensity = LTCLight_EvaluateIntensity(Lw[0], Lw[1], Lw[2], Lw[3], identityBrdf);
                        outCol += data.diffuseColor * (diffIntensity * lightColor);
                    }

                    if (_LTC_Params.w > 0.5)
                    {
                        float specIntensity = LTCLight_EvaluateIntensity(Lw[0], Lw[1], Lw[2], Lw[3], Minv);
                        outCol += data.specularColor * (specIntensity * lightColor * spec_amp);
                    }
                }
                else
                {
                    int sampleCountX = clamp((int)round(_LTC_TextureParams.y), 1, LTCLight_MaxTextureSamples);
                    int sampleCountY = clamp((int)round(_LTC_TextureParams.z), 1, LTCLight_MaxTextureSamples);

                    [unroll]
                    for (int sampleY = 0; sampleY < LTCLight_MaxTextureSamples; sampleY++)
                    {
                        if (sampleY >= sampleCountY) continue;

                        [unroll]
                        for (int sampleX = 0; sampleX < LTCLight_MaxTextureSamples; sampleX++)
                        {
                            if (sampleX >= sampleCountX) continue;

                            float2 uvMin = float2(sampleX / (float)sampleCountX, sampleY / (float)sampleCountY);
                            float2 uvMax = float2((sampleX + 1.0) / sampleCountX, (sampleY + 1.0) / sampleCountY);
                            float2 sampleUv = LTCLight_TransformUV((uvMin + uvMax) * 0.5, _LTC_EmissionTex_ST);
                            float3 sampledColor = tex2D(_LTC_EmissionTex, sampleUv).rgb;

                            if (max(sampledColor.r, max(sampledColor.g, sampledColor.b)) <= 1e-4) continue;

                            float3 subV0;
                            float3 subV1;
                            float3 subV2;
                            float3 subV3;
                            LTCLight_BuildSubRect(_LTC_V0.xyz, _LTC_V1.xyz, _LTC_V2.xyz, _LTC_V3.xyz, uvMin, uvMax, subV0, subV1, subV2, subV3);

                            float3 subLw0 = subV0 - worldPos;
                            float3 subLw1 = subV1 - worldPos;
                            float3 subLw2 = subV2 - worldPos;
                            float3 subLw3 = subV3 - worldPos;
                            float3 subLightColor = lightColor * sampledColor;

                            if (flipWinding)
                            {
                                float3 tmp = subLw1;
                                subLw1 = subLw2;
                                subLw2 = tmp;
                            }

                            if (_LTC_Params.z > 0.5)
                            {
                                float diffIntensity = LTCLight_EvaluateIntensity(subLw0, subLw1, subLw2, subLw3, identityBrdf);
                                outCol += data.diffuseColor * (diffIntensity * subLightColor);
                            }

                            if (_LTC_Params.w > 0.5)
                            {
                                float specIntensity = LTCLight_EvaluateIntensity(subLw0, subLw1, subLw2, subLw3, Minv);
                                outCol += data.specularColor * (specIntensity * subLightColor * spec_amp);
                            }
                        }
                    }
                }

                float edgeFalloff = 1 - smoothstep(0, range, distToCenter);
                return half4(outCol * edgeFalloff, 1);
            }
            ENDCG
        }
    }

    Fallback Off
}
