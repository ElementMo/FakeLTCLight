Shader "Recreate/FakePointLight"
{
	Properties
	{
		[Enum(Diffuse,0,Specular,1,FullLighting,2)] _LightMode("Light Mode", float) = 0
		[Enum(None,0,Linear,1, Exponential,2)] _AttenMode("Light Attenuation Mode", float) = 2
		[HDR]_LightColorCustom("Light Color", Color) = (1,1,1,1)
		_LightFade("Light Fade", Range( 0, 1 )) = 0.1
		_LightIntensity("Light Intensity", float) = 1
		
		[Toggle] _OverwriteMetallicSmoothness("Overwrite Metallic and Smoothness", float) = 0
		_OverwriteMetallic("Overwrite Metallic", Range(0,2)) = 1
		_OverwriteSmoothness("Overwrite Smoothness", Range(0,2)) = 1
		
        _StencilRef ("Stencil Ref", Int) = 1
		_StencilReadMask("Read Mask", Int) = 1
        [Enum(Less, 2,Equal, 3, LEqual, 4,Greater, 5,NotEqual, 6,GEqual, 7,Always, 8)]_StencilComp ("Stencil Comparison", float) = 8
        [Enum(Keep,0,Zero,1,Replace,2,IncrSat,3,DecrSat,4,IncrWrap,6,DecrWrap,7)]_StencilPass ("Stencil Pass", float) = 0
	}

	SubShader
	{
		
		Tags { "RenderType"="Transparent" "Queue"="Transparent" "DisableBatching"="False" }

		Cull Back
		AlphaToMask Off
		ZWrite On
		ZTest LEqual
		ColorMask RGBA
		Blend One Zero
		

		CGINCLUDE
		
			float Remap(float value, float minOld, float maxOld, float minNew, float maxNew)
			{
				return minNew + (value - minOld) * (maxNew - minNew) / (maxOld - minOld);
			}
		
			float4 ComputeClipSpacePosition( float2 screenPosNorm, float deviceDepth )
			{
				float4 positionCS = float4( screenPosNorm * 2.0 - 1.0, deviceDepth, 1.0 );
			#if UNITY_UV_STARTS_AT_TOP
				positionCS.y = -positionCS.y;
			#endif
				return positionCS;
			}
		ENDCG

		
		Pass
		{
			
			Tags {  }
			ZWrite Off
			ZTest Always
			Blend One One	
			Cull Front
			
	        Stencil
	        {
	            Ref [_StencilRef]
	            Comp [_StencilComp]    // Equal
	            Pass [_StencilPass]    // Keep
	        	
				Fail Keep
				ZFail Keep
				ReadMask [_StencilReadMask]
	        }
			
			CGPROGRAM
				#define ASE_GEOMETRY
				#define ASE_FRAGMENT_NORMAL 0
				#pragma multi_compile_instancing
				#define ASE_NO_AMBIENT 1
				#define ASE_VERSION 19904

				#pragma vertex vert
				#pragma fragment frag
				#pragma target 3.5
				#pragma multi_compile_fwdadd_fullshadows
				#ifndef UNITY_PASS_FORWARDADD
					#define UNITY_PASS_FORWARDADD
				#endif
				#include "HLSLSupport.cginc"
				#if defined( ASE_GEOMETRY ) || defined( ASE_IMPOSTOR )
					#ifndef UNITY_INSTANCED_LOD_FADE
						#define UNITY_INSTANCED_LOD_FADE
					#endif
					#ifndef UNITY_INSTANCED_SH
						#define UNITY_INSTANCED_SH
					#endif
					#ifndef UNITY_INSTANCED_LIGHTMAPSTS
						#define UNITY_INSTANCED_LIGHTMAPSTS
					#endif
				#endif
				#include "UnityShaderVariables.cginc"
				#include "UnityCG.cginc"
				#include "Lighting.cginc"
				#include "UnityPBSLighting.cginc"
				#include "AutoLight.cginc"

				UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

				#define ASE_NEEDS_FRAG_SCREEN_POSITION_NORMALIZED


				struct appdata
				{
					float4 vertex : POSITION;
					half3 normal : NORMAL;
					half4 tangent : TANGENT;
					float4 texcoord : TEXCOORD0;
					float4 texcoord1 : TEXCOORD1;
					float4 texcoord2 : TEXCOORD2;
					
					UNITY_VERTEX_INPUT_INSTANCE_ID
				};

				struct v2f
				{
					float4 pos : SV_POSITION;
					float4 positionWS : TEXCOORD0; // xyz = positionWS, w = fogCoord
					half3 normalWS : TEXCOORD1;
					float4 tangentWS : TEXCOORD2; // holds terrainUV ifdef ENABLE_TERRAIN_PERPIXEL_NORMAL
					UNITY_LIGHTING_COORDS( 3, 4 )
					
					UNITY_VERTEX_INPUT_INSTANCE_ID
					UNITY_VERTEX_OUTPUT_STEREO
				};
			
				uniform sampler2D _CameraGBufferTexture0;
				uniform sampler2D _CameraGBufferTexture1;
				uniform sampler2D _CameraGBufferTexture2;
				uniform float _Occlusion;
				uniform float _LightMode;
				uniform float _AttenMode;
				uniform float _LightFade;
				uniform float4 _LightColorCustom;
				uniform float _LightIntensity;

				uniform float _OverwriteMetallicSmoothness;
				uniform float _OverwriteSmoothness;
				uniform float _OverwriteMetallic;


				float2 UnStereo( float2 UV )
				{
					#if UNITY_SINGLE_PASS_STEREO
					float4 scaleOffset = unity_StereoScaleOffset[ unity_StereoEyeIndex ];
					UV.xy = (UV.xy - scaleOffset.zw) / scaleOffset.xy;
					#endif
					return UV;
				}
				
				float3 InvertDepthDir72_g6( float3 In )
				{
					float3 result = In;
					#if !defined(ASE_SRP_VERSION) || ASE_SRP_VERSION <= 70301
					result *= float3(1,1,-1);
					#endif
					return result;
				}

				v2f VertexFunction (appdata v  ) {
					UNITY_SETUP_INSTANCE_ID(v);
					v2f o;
					UNITY_INITIALIZE_OUTPUT(v2f,o);
					UNITY_TRANSFER_INSTANCE_ID(v,o);
					UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
					

					#ifdef ASE_ABSOLUTE_VERTEX_POS
						float3 defaultVertexValue = v.vertex.xyz;
					#else
						float3 defaultVertexValue = float3(0, 0, 0);
					#endif
					float3 vertexValue = defaultVertexValue;
					#ifdef ASE_ABSOLUTE_VERTEX_POS
						v.vertex.xyz = vertexValue;
					#else
						v.vertex.xyz += vertexValue;
					#endif
					v.vertex.w = 1;
					v.normal = v.normal;
					v.tangent = v.tangent;

					float3 positionWS = mul( unity_ObjectToWorld, v.vertex ).xyz;
					half3 normalWS = UnityObjectToWorldNormal( v.normal );
					half3 tangentWS = UnityObjectToWorldDir( v.tangent.xyz );

					o.pos = UnityObjectToClipPos( v.vertex );
					o.positionWS.xyz = positionWS;
					o.normalWS = normalWS;
					o.tangentWS = half4( tangentWS, v.tangent.w );

					UNITY_TRANSFER_LIGHTING(o, v.texcoord1.xy);
					
					return o;
				}

				float3 WorldFromDepthTexture(float4 ScreenPosNorm)
				{
					float2 UV22_g7 = ScreenPosNorm.xy;
					float2 localUnStereo22_g7 = UnStereo( UV22_g7 );
					float2 break64_g6 = localUnStereo22_g7;
					float depth01_69_g6 = SAMPLE_DEPTH_TEXTURE( _CameraDepthTexture, ScreenPosNorm.xy );
					#ifdef UNITY_REVERSED_Z
					float staticSwitch38_g6 = ( 1.0 - depth01_69_g6 );
					#else
					float staticSwitch38_g6 = depth01_69_g6;
					#endif
					float3 appendResult39_g6 = (float3(break64_g6.x , break64_g6.y , staticSwitch38_g6));
					float4 appendResult42_g6 = (float4((appendResult39_g6*2.0 + -1.0) , 1.0));
					float4 temp_output_43_0_g6 = mul( unity_CameraInvProjection, appendResult42_g6 );
					float3 temp_output_46_0_g6 = ( (temp_output_43_0_g6).xyz / (temp_output_43_0_g6).w );
					float3 In72_g6 = temp_output_46_0_g6;
					float3 localInvertDepthDir72_g6 = InvertDepthDir72_g6( In72_g6 );
					float4 appendResult49_g6 = (float4(localInvertDepthDir72_g6 , 1.0));
					float4 WorldPos181 = mul( unity_CameraToWorld, appendResult49_g6 );

					return WorldPos181;
				}
			
				//-------------------------------------------------------------------------------------

				// Note: BRDF entry points use smoothness and oneMinusReflectivity for optimization
				// purposes, mostly for DX9 SM2.0 level. Most of the math is being done on these (1-x) values, and that saves
				// a few precious ALU slots.


				// Main Physically Based BRDF
				// Derived from Disney work and based on Torrance-Sparrow micro-facet model
				//
				//   BRDF = kD / pi + kS * (D * V * F) / 4
				//   I = BRDF * NdotL
				//
				// * NDF (depending on UNITY_BRDF_GGX):
				//  a) Normalized BlinnPhong
				//  b) GGX
				// * Smith for Visiblity term
				// * Schlick approximation for Fresnel
				half4 BRDF_Unity_PBS_Custom (half3 diffColor, half3 specColor, half oneMinusReflectivity, half smoothness,
				    float3 normal, float3 viewDir,
				    UnityLight light, UnityIndirect gi, float lightMode)
				{
				    float perceptualRoughness = SmoothnessToPerceptualRoughness (smoothness);
				    float3 halfDir = Unity_SafeNormalize (float3(light.dir) + viewDir);

				// NdotV should not be negative for visible pixels, but it can happen due to perspective projection and normal mapping
				// In this case normal should be modified to become valid (i.e facing camera) and not cause weird artifacts.
				// but this operation adds few ALU and users may not want it. Alternative is to simply take the abs of NdotV (less correct but works too).
				// Following define allow to control this. Set it to 0 if ALU is critical on your platform.
				// This correction is interesting for GGX with SmithJoint visibility function because artifacts are more visible in this case due to highlight edge of rough surface
				// Edit: Disable this code by default for now as it is not compatible with two sided lighting used in SpeedTree.
				#define UNITY_HANDLE_CORRECTLY_NEGATIVE_NDOTV 0

				#if UNITY_HANDLE_CORRECTLY_NEGATIVE_NDOTV
				    // The amount we shift the normal toward the view vector is defined by the dot product.
				    half shiftAmount = dot(normal, viewDir);
				    normal = shiftAmount < 0.0f ? normal + viewDir * (-shiftAmount + 1e-5f) : normal;
				    // A re-normalization should be applied here but as the shift is small we don't do it to save ALU.
				    //normal = normalize(normal);

				    half nv = saturate(dot(normal, viewDir)); // TODO: this saturate should no be necessary here
				#else
				    half nv = abs(dot(normal, viewDir));    // This abs allow to limit artifact
				#endif

				    half nl = saturate(dot(normal, light.dir));
				    float nh = saturate(dot(normal, halfDir));

				    half lv = saturate(dot(light.dir, viewDir));
				    half lh = saturate(dot(light.dir, halfDir));

				    // Diffuse term
				    half diffuseTerm = DisneyDiffuse(nv, nl, lh, perceptualRoughness) * nl;

				    // Specular term
				    // HACK: theoretically we should divide diffuseTerm by Pi and not multiply specularTerm!
				    // BUT 1) that will make shader look significantly darker than Legacy ones
				    // and 2) on engine side "Non-important" lights have to be divided by Pi too in cases when they are injected into ambient SH
				    float roughness = PerceptualRoughnessToRoughness(perceptualRoughness);
				#if UNITY_BRDF_GGX
				    half V = SmithJointGGXVisibilityTerm (nl, nv, roughness);
				    float D = GGXTerm (nh, roughness);
				#else
				    // Legacy
				    half V = SmithBeckmannVisibilityTerm (nl, nv, roughness);
				    half D = NDFBlinnPhongNormalizedTerm (nh, PerceptualRoughnessToSpecPower(perceptualRoughness));
				#endif

				    half specularTerm = V*D * UNITY_PI; // Torrance-Sparrow model, Fresnel is applied later

				#   ifdef UNITY_COLORSPACE_GAMMA
				        specularTerm = sqrt(max(1e-4h, specularTerm));
				#   endif

				    // specularTerm * nl can be NaN on Metal in some cases, use max() to make sure it's a sane value
				    specularTerm = max(0, specularTerm * nl);
				#if defined(_SPECULARHIGHLIGHTS_OFF)
				    specularTerm = 0.0;
				#endif
					
				    // surfaceReduction = Int D(NdotH) * NdotH * Id(NdotL>0) dH = 1/(roughness^2+1)
				    half surfaceReduction;
				#   ifdef UNITY_COLORSPACE_GAMMA
				        surfaceReduction = 1.0-0.28*roughness*perceptualRoughness;      // 1-0.28*x^3 as approximation for (1/(x^4+1))^(1/2.2) on the domain [0;1]
				#   else
				        surfaceReduction = 1.0 / (roughness*roughness + 1.0);           // fade \in [0.5;1]
				#   endif

				    // To provide true Lambert lighting, we need to be able to kill specular completely.
				    specularTerm *= any(specColor) ? 1.0 : 0.0;

				    half grazingTerm = saturate(smoothness + (1-oneMinusReflectivity));
					half3 color = 0;
				    if (lightMode == 0)
				    {
					    color =  diffColor * (gi.diffuse + light.color * diffuseTerm);
				    }
				    else if (lightMode == 1)
				    {
					    color =  specularTerm * light.color * FresnelTerm (specColor, lh);
				    }
					else if(lightMode == 2)
				    {
					    color =  diffColor * (gi.diffuse + light.color * diffuseTerm)
				                    + specularTerm * light.color * FresnelTerm (specColor, lh)
				                    + surfaceReduction * gi.specular * FresnelLerp (specColor, grazingTerm, nv);
				    }
				     

				    return half4(color, 1);
				}
			
				inline half4 PointLightingStandard (SurfaceOutputStandard s, float3 viewDir, UnityGI gi, float lightMode)
				{
				    s.Normal = normalize(s.Normal);

				    half oneMinusReflectivity;
				    half3 specColor;
				    s.Albedo = DiffuseAndSpecularFromMetallic (s.Albedo, s.Metallic, /*out*/ specColor, /*out*/ oneMinusReflectivity);

				    // shader relies on pre-multiply alpha-blend (_SrcBlend = One, _DstBlend = OneMinusSrcAlpha)
				    // this is necessary to handle transparency in physically correct way - only diffuse component gets affected by alpha
				    half outputAlpha;
				    s.Albedo = PreMultiplyAlpha (s.Albedo, s.Alpha, oneMinusReflectivity, /*out*/ outputAlpha);

				    half4 c = BRDF_Unity_PBS_Custom (s.Albedo, specColor, oneMinusReflectivity, s.Smoothness, s.Normal, viewDir, gi.light, gi.indirect, lightMode);
				    c.a = outputAlpha;
				    return c;
				}
			
				float LightFalloff(float4 lightPosRadius, float3 worldPos)
				{
				    float3 lightCoord = worldPos - lightPosRadius.xyz;
				    float distSq = dot(lightCoord, lightCoord);
				    float falloff = saturate(1.0f - pow(sqrt(distSq * lightPosRadius.w), 2.0f)) / (distSq + 1.0f);
				    return falloff;
				}

				float LinearAttenuation(float4 lightPosRadius, float3 worldPos)
				{
					float dis = distance(worldPos, lightPosRadius.xyz);
					float range = lightPosRadius.w;
				    return saturate(1.0 - dis / range);
				}
			
				float SimpleQuadraticAttenuation(float4 lightPosRadius, float3 worldPos)
				{
					float dis = distance(worldPos, lightPosRadius.xyz);
					float range = lightPosRadius.w;
					
				    float normalizedDist = saturate(dis / range);
				    float attenuation = 1.0 - normalizedDist * normalizedDist;
				    return attenuation * attenuation;  // 四次方衰减，更平滑
				}
			
				float InverseSquareAttenuation(float4 lightPosRadius, float3 worldPos)
				{
					float dis = distance(worldPos, lightPosRadius.xyz);
					float range = lightPosRadius.w;
					
				    float denom = dis / range + 1.0;
				    float attenuation = 1.0 / (denom * denom);
				    
				    // 平滑边缘衰减
				    float smoothFactor = saturate(1.0 - pow(dis / range, 4.0));
				    return attenuation * smoothFactor * smoothFactor;
				}
			
				v2f vert ( appdata v )
				{
					return VertexFunction( v );
				}

				half4 frag ( v2f IN 
					#if defined( ASE_DEPTH_WRITE_ON )
					, out float outputDepth : SV_Depth
					#endif
					) : SV_Target
				{
					UNITY_SETUP_INSTANCE_ID(IN);

					// float3 PositionWS = IN.positionWS.xyz;
					float4 ScreenPosNorm = float4( IN.pos.xy * ( _ScreenParams.zw - 1.0 ), IN.pos.zw );
					float3 PositionWS = WorldFromDepthTexture(ScreenPosNorm);
					
					float4 lightPos = mul(unity_ObjectToWorld, float4(0,0,0,1));
					lightPos.w = 0;

					float sphereRadius = distance(IN.positionWS, lightPos);
					float distanceToLight = distance(PositionWS, lightPos);
					float lightRange01 = Remap(distanceToLight, 0, sphereRadius, 0, 1);
					float lightFade = 1 - smoothstep(_LightFade,1,lightRange01);
					lightPos.w = sphereRadius;

					if (distanceToLight > sphereRadius)
					{
						 return 0;
					}
					
					
					SurfaceOutputStandard o = (SurfaceOutputStandard)0;
					
					half atten;
					{
						#if defined( ASE_RECEIVE_SHADOWS )
							UNITY_LIGHT_ATTENUATION( temp, IN, PositionWS.xyz )
							atten = temp;
						#else
							atten = 1;
						#endif
					}
					
					half3 ViewDirWS = normalize( UnityWorldSpaceViewDir( PositionWS ) );
					float4 ClipPos = ComputeClipSpacePosition( ScreenPosNorm.xy, IN.pos.z ) * IN.pos.w;
					float4 ScreenPos = ComputeScreenPos( ClipPos );
					half3 NormalWS = IN.normalWS;
					half3 TangentWS = IN.tangentWS.xyz;
					half3 BitangentWS = cross( IN.normalWS, IN.tangentWS.xyz ) * IN.tangentWS.w * unity_WorldTransformParams.w;
					
					float2 uv = ScreenPosNorm.xy;
				    half4 gbuffer0 = tex2D (_CameraGBufferTexture0, uv);
				    half4 gbuffer1 = tex2D (_CameraGBufferTexture1, uv);
				    half4 gbuffer2 = tex2D (_CameraGBufferTexture2, uv);
				    UnityStandardData data = UnityStandardDataFromGbuffer(gbuffer0, gbuffer1, gbuffer2);

					if (_OverwriteMetallicSmoothness)
					{
						data.specularColor *= _OverwriteMetallic;
						data.smoothness *= _OverwriteSmoothness;
					}
					
					o.Albedo = data.diffuseColor;
					o.Normal = data.normalWorld;
					o.Metallic = data.specularColor;
					o.Occlusion = data.occlusion;
					o.Smoothness = data.smoothness;
					o.Emission = 0;
					o.Alpha = 1;

					float lightAtten = 1;
					if (_AttenMode == 0)
					{
					}
					else if (_AttenMode == 1)
					{
						lightPos.w = sphereRadius;
						lightAtten = LinearAttenuation(lightPos, PositionWS);
					}
					else if (_AttenMode == 2)
					{
						lightPos.w = 0;
						lightAtten = LightFalloff(lightPos, PositionWS);
					}
					
					lightAtten *= lightFade;
					
					half3 lightDir = normalize(lightPos.xyz - PositionWS) ;

					UnityGI gi;
					UNITY_INITIALIZE_OUTPUT(UnityGI, gi);
					gi.indirect.diffuse = 0;
					gi.indirect.specular = 0;
					gi.light.color = _LightColorCustom.rgb * _LightIntensity;
					gi.light.dir = lightDir;
					gi.light.color *= lightAtten; // TODO

					float lightMode = _LightMode;
					half4 c = 0;
					c += PointLightingStandard(o, ViewDirWS, gi, lightMode);
						
					return c;
				}
			ENDCG
		}
	}
	
	Fallback Off
}