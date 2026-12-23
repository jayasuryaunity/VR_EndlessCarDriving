Shader "EndlessCarDriving/URP_EnvFoliageRealistic"
{
    Properties
    {
        _BaseMap ("Albedo (RGBA)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0, 1.5)) = 0.55
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _AlphaClip ("Alpha Clip (0/1)", Float) = 1
        _Cutoff ("Alpha Cutoff", Range(0.05, 0.9)) = 0.34
        _Cull ("Cull Mode (0=Off, 2=Back)", Float) = 0
        _EdgeSoftness ("Soft Edge Feather", Range(0, 1)) = 0.55
        _CanopySmoothness ("Volumetric Crown Normal Blend", Range(0, 1)) = 0.62
        _MipBiasClose ("Close Mip Softness", Range(0, 1)) = 0.15
        _MipBiasFar ("Distance Mip Filter", Range(0, 1.5)) = 0.85
        _WindStrength ("Gentle Breeze Sway", Range(0, 0.15)) = 0.025
        _Smoothness ("Smoothness", Range(0, 1)) = 0.12
        _SubsurfaceStrength ("Subsurface Glow", Range(0, 1)) = 0.36
        _NightDim ("Night Dimming", Range(0.05, 0.8)) = 0.62
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Cull [_Cull]
        AlphaToMask On

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _NORMALMAP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 crownNrmWS : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                float  instHash   : TEXCOORD5;
                float3 tangentWS  : TEXCOORD6;
                float3 bitanWS    : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            float4 _BaseMap_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float  _BumpScale;
                half4  _BaseColor;
                float  _AlphaClip;
                float  _Cutoff;
                float  _Cull;
                float  _EdgeSoftness;
                float  _CanopySmoothness;
                float  _MipBiasClose;
                float  _MipBiasFar;
                float  _WindStrength;
                float  _Smoothness;
                float  _SubsurfaceStrength;
                float  _NightDim;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posOS = IN.positionOS.xyz;

                // Per-instance stable hash from world matrix translation (works with RenderMeshInstanced)
                float4x4 objToWorld = GetObjectToWorldMatrix();
                float3 instOriginWS = float3(objToWorld._m03, objToWorld._m13, objToWorld._m23);
                float instHash = frac(sin(dot(instOriginWS.xz, float2(12.9898, 78.233))) * 43758.5453);

                // Ultra-gentle, smooth breeze sway ONLY on outer leafy tips (roots/trunks locked cleanly)
                if (_WindStrength > 0.001)
                {
                    float radialMask = smoothstep(0.18, 1.35, length(posOS.xz));
                    float heightMask = smoothstep(0.55, 2.8, posOS.y);
                    float swayMask = radialMask * heightMask;
                    if (swayMask > 0.001)
                    {
                        float phase = _Time.y * 1.15 + instHash * 6.28318 + posOS.y * 0.42;
                        posOS.x += sin(phase) * _WindStrength * swayMask;
                        posOS.z += cos(phase * 0.83 + 1.1) * _WindStrength * 0.72 * swayMask;
                    }
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                // Smooth radial-upward volumetric canopy vector centered around tree crown
                float3 crownDirOS = normalize(float3(
                    IN.positionOS.x,
                    max(0.20, IN.positionOS.y - 1.15) * 0.68 + 0.35,
                    IN.positionOS.z));
                float3 crownNrmWS = TransformObjectToWorldDir(crownDirOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.crownNrmWS = crownNrmWS;
                OUT.tangentWS  = normInputs.tangentWS;
                OUT.bitanWS    = normInputs.bitangentWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                OUT.instHash   = instHash;
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float distT = saturate((camDist - 10.0) / 70.0);

                // Positive distance mip filtering replaces sharp negative bias to eliminate VR sub-pixel shimmer
                float mipBias = lerp(_MipBiasClose, _MipBiasFar, distT);
                half4 centerTex = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, mipBias);

                half3 leafAlbedo = centerTex.rgb;
                half outAlpha = 1.0h;
                half edgeTranslucencyMask = 0.0h;

                if (_AlphaClip > 0.5)
                {
                    float softAlpha = (float)centerTex.a;

                    // Fast path: skip 4 neighbor taps for empty sky, fully opaque leaf interiors, or beyond 26m where mipBias already filters
                    if (camDist < 26.0 && centerTex.a > 0.005h && centerTex.a < 0.985h)
                    {
                        float2 texelStep = max(_BaseMap_TexelSize.xy, float2(0.0005, 0.0005)) * lerp(0.85, 1.45, _EdgeSoftness);
                        half4 tapN = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(0.0,  texelStep.y), mipBias + 0.15);
                        half4 tapS = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(0.0, -texelStep.y), mipBias + 0.15);
                        half4 tapE = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2( texelStep.x, 0.0), mipBias + 0.15);
                        half4 tapW = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(-texelStep.x, 0.0), mipBias + 0.15);

                        softAlpha = (float)centerTex.a * 0.52 + ((float)tapN.a + (float)tapS.a + (float)tapE.a + (float)tapW.a) * 0.12;

                        half3 accumCol = centerTex.rgb * max(centerTex.a, 0.001h)
                                       + tapN.rgb * max(tapN.a, 0.001h)
                                       + tapS.rgb * max(tapS.a, 0.001h)
                                       + tapE.rgb * max(tapE.a, 0.001h)
                                       + tapW.rgb * max(tapW.a, 0.001h);
                        half accumWeight = max(centerTex.a + tapN.a + tapS.a + tapE.a + tapW.a, 0.005h);
                        half3 cleanLeafCol = accumCol / accumWeight;
                        leafAlbedo = lerp(cleanLeafCol, centerTex.rgb, saturate(centerTex.a * 1.35h));
                    }

                    // Lower cutoff gently at distance so thin pine needles stay lush without flickering stipples
                    float dynCutoff = lerp(_Cutoff, _Cutoff * 0.72, distT);
                    float fw = clamp(fwidth(softAlpha) * 1.10 + _EdgeSoftness * (0.09 + distT * 0.11), 0.055, 0.34);
                    float aaAlpha = saturate((softAlpha - dynCutoff) / fw + 0.5);

                    clip(aaAlpha - 0.02);
                    outAlpha = (half)aaAlpha;
                    edgeTranslucencyMask = (half)(1.0 - smoothstep(0.35, 0.98, aaAlpha));
                }

                // Volumetric canopy normal blend removes harsh crossed-card lighting seams
                float3 N_geo = normalize(IN.normalWS);
                if (!isFrontFace) N_geo = -N_geo;

                #ifdef _NORMALMAP
                float normalFade = 1.0 - saturate((camDist - 8.0) / 30.0);
                if (normalFade > 0.01 && _BumpScale > 0.01)
                {
                    float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale * normalFade);
                    float3 T = normalize(IN.tangentWS);
                    float3 B = normalize(IN.bitanWS) * (isFrontFace ? 1.0 : -1.0);
                    N_geo = normalize(T * tNorm.x + B * tNorm.y + N_geo * tNorm.z);
                }
                #endif

                float3 N_crown = normalize(IN.crownNrmWS);
                float3 N = normalize(lerp(N_geo, N_crown, saturate(_CanopySmoothness)));
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Aggressive Specular Anti-Aliasing so foliage never sparkles with white dots
                float3 dndx = ddx(N);
                float3 dndy = ddy(N);
                float variance = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.75);
                float effectiveSmooth = _Smoothness * (1.0 - variance) * (1.0 - distT * 0.75);

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(N, L));
                float wrap = saturate(dot(N, L) * 0.45 + 0.55);
                float upMask = saturate(N.y * 0.5 + 0.5);

                half3 skyFill = lerp(_EnvSkyHorizonColor.rgb * 0.30h, _EnvSkyZenithColor.rgb * 0.25h + _EnvSkyHorizonColor.rgb * 0.32h, (half)upMask);
                half3 shFill = SampleSH(N) * 0.46h;
                half3 ambientCol = lerp(shFill, skyFill * 0.56h + shFill * 0.50h, 0.58h);

                // Soft warm edge-aware sunlight translucency (makes soft-edge leaves glow gently against sun)
                float sssMask = (_AlphaClip > 0.5 || _CanopySmoothness > 0.1) ? 1.0 : 0.0;
                float backLit = (pow(saturate(dot(V, -L)), 3.8) * 0.85 + 0.18 * (float)edgeTranslucencyMask) * (_SubsurfaceStrength * 0.30) * sssMask;
                half3 sssCol = (half3)mainLight.color * (half)backLit * leafAlbedo * half3(1.06h, 1.12h, 0.78h);

                half3 directCol = (half3)mainLight.color * (ndotl * 0.78h + wrap * 0.22h);

                float specPow = lerp(8.0, 28.0, effectiveSmooth);
                float specScale = (_AlphaClip > 0.5 || _CanopySmoothness > 0.1) ? 0.05 : 0.14;
                float spec = pow(max(1e-4, saturate(dot(N, H))), specPow) * effectiveSmooth * specScale;

                // Ground-up & crown depth AO + subtle per-tree natural organic hue variation
                float heightAO = lerp(0.66, 1.0, saturate(IN.positionWS.y * 0.16));
                float canopyShade = lerp(0.80, 1.06, saturate(N.y * 0.5 + 0.5));
                half3 instanceTint = lerp(half3(0.93h, 0.97h, 0.91h), half3(1.06h, 1.02h, 0.92h), (half)IN.instHash);
                half3 envColorGrade = lerp(half3(1.0, 1.0, 1.0), normalize(max(half3(0.05, 0.05, 0.05), _EnvSkyHorizonColor.rgb + (half3)mainLight.color * 0.5h)), 0.20h);

                half3 baseAlbedo = leafAlbedo * _BaseColor.rgb * instanceTint * envColorGrade;
                half3 litCol = baseAlbedo * (ambientCol + directCol) * (half)(heightAO * canopyShade) + sssCol + (half3)mainLight.color * (half)spec;

                float nightBlend = smoothstep(0.20, 0.90, _EnvNightFactor);
                litCol *= lerp(1.0h, (half)_NightDim, (half)nightBlend);

                float hazeT = saturate((camDist - 120.0) / 480.0) * 0.35;
                litCol = lerp(litCol, _EnvSkyHorizonColor.rgb * lerp(0.65h, 0.22h, (half)nightBlend), (half)hazeT);
                litCol = MixFog(litCol, IN.fogFactor);

                return half4(litCol, outAlpha);
            }
            ENDHLSL
        }
    }
}
