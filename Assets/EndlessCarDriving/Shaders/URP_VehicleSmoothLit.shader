Shader "EndlessCarDriving/URP_VehicleSmoothLit"
{
    Properties
    {
        [MainTexture] _BaseMap ("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
        _AlphaClip ("Alpha Clip", Float) = 0.0
        _Smoothness ("Smoothness", Range(0.0, 1.0)) = 0.5
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "white" {}
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1.0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0.0, 1.0)) = 1.0
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _EmissionMap ("Emission Map", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2.0
        _SpecularAA ("Specular Anti-Aliasing", Range(0.0, 2.0)) = 1.25
        _MipBias ("Mip Soft Bias", Range(0.0, 1.0)) = 0.18
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "VehicleSmoothLitForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _METALLICGLOSSMAP
            #pragma shader_feature_local _EMISSION
            #pragma shader_feature_local _ALPHATEST_ON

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
                float3 tangentWS  : TEXCOORD2;
                float3 bitanWS    : TEXCOORD3;
                float2 uv         : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
            TEXTURE2D(_OcclusionMap);     SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_EmissionMap);      SAMPLER(sampler_EmissionMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                float  _Cutoff;
                float  _AlphaClip;
                float  _Smoothness;
                float  _Metallic;
                float  _BumpScale;
                float  _OcclusionStrength;
                half4  _EmissionColor;
                float  _SpecularAA;
                float  _MipBias;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;
            float _VRRenderMipBoost;
            float _VRIsMirrorPass;

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.tangentWS  = normInputs.tangentWS;
                OUT.bitanWS    = normInputs.bitangentWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float distT = saturate((camDist - 8.0) / 55.0);
                float mipBias = _MipBias + distT * 0.55 + _VRRenderMipBoost;

                half4 baseSample = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, mipBias);
                half3 albedo = baseSample.rgb * _BaseColor.rgb;
                half alpha = baseSample.a * _BaseColor.a;

                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    float fw = clamp(fwidth((float)alpha) * 1.1 + 0.05, 0.04, 0.25);
                    float aa = saturate(((float)alpha - _Cutoff) / fw + 0.5);
                    clip(aa - 0.02);
                }
                #endif

                float3 N = normalize(IN.normalWS) * (isFrontFace ? 1.0 : -1.0);
                #ifdef _NORMALMAP
                if (_BumpScale > 0.01 && camDist < 55.0 && _VRIsMirrorPass < 0.5)
                {
                    float uvDeriv = length(fwidth(IN.uv));
                    float normalAA = 1.0 - saturate(uvDeriv * 14.0);
                    float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_BumpMap, sampler_BumpMap, IN.uv, mipBias + 0.25), _BumpScale * normalAA * (1.0 - distT * 0.65));
                    N = normalize(normalize(IN.tangentWS) * tNorm.x + normalize(IN.bitanWS) * tNorm.y + N * tNorm.z);
                }
                #endif

                float metallic = _Metallic;
                float smoothness = _Smoothness;
                #ifdef _METALLICGLOSSMAP
                {
                    half4 mg = SAMPLE_TEXTURE2D_BIAS(_MetallicGlossMap, sampler_MetallicGlossMap, IN.uv, mipBias);
                    metallic *= (float)mg.r;
                    smoothness *= (float)mg.a;
                }
                #endif

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Toksvig-style screen-space normal & view derivative AA kills 1-px highlight & trim-edge shimmer in VR
                float3 dndx = ddx(N), dndy = ddy(N);
                float3 vddx = ddx(V), vddy = ddy(V);
                float variance = saturate((dot(dndx, dndx) + dot(dndy, dndy) + (dot(vddx, vddx) + dot(vddy, vddy)) * 0.45) * 1.30 * _SpecularAA);
                float effSmooth = min(smoothness, 0.88) * (1.0 - variance * 0.90) * (1.0 - distT * 0.35);

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(N, L));
                half3 shFill = SampleSH(N) * 0.60h + lerp(_EnvSkyHorizonColor.rgb * 0.26h, _EnvSkyZenithColor.rgb * 0.24h, (half)saturate(N.y * 0.5 + 0.5)) * 0.45h;
                half3 directLit = (half3)mainLight.color * (half)(ndotl * 0.92);

                half metH = saturate((half)metallic);
                half3 diffColor = albedo * (1.0h - metH * 0.88h);
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metH);
                half NdotV = saturate((half)dot(N, V));
                half fresnel = pow(1.0h - NdotV, 4.0h) * (half)(1.0 - variance * 0.78);
                half3 F = F0 + (1.0h - F0) * fresnel;

                float3 R = reflect(-V, N);
                half3 skyRefl = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 0.9 + 0.12));
                float horizGlint = smoothstep(-0.08, 0.18, R.y) * (1.0 - smoothstep(0.24, 0.60, R.y));
                half3 envCol = lerp(half3(0.07h, 0.08h, 0.11h), skyRefl, (half)smoothstep(-0.20, 0.25, R.y))
                             + _EnvSkyHorizonColor.rgb * (half)(horizGlint * 0.28);
                half envWeight = lerp(lerp(0.04h, 0.52h, (half)effSmooth), lerp(0.55h, 1.15h, (half)effSmooth), metH) * (half)(1.0 - variance * 0.75);

                float specPow = lerp(12.0, 96.0, effSmooth * effSmooth);
                float specAmt = pow(max(1e-4, saturate(dot(N, H))), specPow) * lerp(0.06, 0.85, effSmooth) * (1.0 - variance * 0.72) * (0.25 + 0.75 * ndotl);

                half3 color = diffColor * (shFill + directLit) + F * ((half3)mainLight.color * (half)specAmt + envCol * envWeight);

                #ifdef _EMISSION
                {
                    half3 em = SAMPLE_TEXTURE2D_BIAS(_EmissionMap, sampler_EmissionMap, IN.uv, mipBias).rgb * _EmissionColor.rgb;
                    color += em;
                }
                #else
                color += _EmissionColor.rgb;
                #endif

                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
