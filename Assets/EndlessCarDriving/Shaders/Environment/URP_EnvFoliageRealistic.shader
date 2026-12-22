Shader "EndlessCarDriving/URP_EnvFoliageRealistic"
{
    Properties
    {
        _BaseMap ("Albedo (RGBA)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _AlphaClip ("Alpha Clip (0/1)", Float) = 1
        _Cutoff ("Alpha Cutoff", Range(0.05, 0.9)) = 0.35
        _Cull ("Cull Mode (0=Off, 2=Back)", Float) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.16
        _SubsurfaceStrength ("Subsurface Glow", Range(0, 1)) = 0.32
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _AlphaClip;
                float _Cutoff;
                float _Cull;
                float _Smoothness;
                float _SubsurfaceStrength;
                float _NightDim;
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

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                // Slight negative mip bias keeps foliage crisp without sub-pixel sparkle
                half4 texCol = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, -0.25);

                if (_AlphaClip > 0.5)
                {
                    // Screen-space derivative anti-aliased alpha for AlphaToMask (eliminates VR edge shimmer)
                    float fw = max(fwidth(texCol.a), 0.001);
                    float aaAlpha = saturate((texCol.a - _Cutoff) / fw + 0.5);
                    clip(aaAlpha - 0.05);
                    texCol.a = aaAlpha;
                }
                else
                {
                    texCol.a = 1.0h;
                }

                float3 N = normalize(IN.normalWS);
                if (!isFrontFace) N = -N;
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Specular Anti-Aliasing via screen-space normal variance (reduces edge sparkle)
                float3 dndx = ddx(N);
                float3 dndy = ddy(N);
                float variance = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.5);
                float effectiveSmooth = _Smoothness * (1.0 - variance);

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                // Soft wrap diffuse + ground/sky hemisphere matching environment tone
                float ndotl = saturate(dot(N, L));
                float wrap = saturate(dot(N, L) * 0.55 + 0.45);
                float upMask = saturate(N.y * 0.5 + 0.5);

                half3 skyFill = lerp(_EnvSkyHorizonColor.rgb * 0.28h, _EnvSkyZenithColor.rgb * 0.24h + _EnvSkyHorizonColor.rgb * 0.30h, (half)upMask);
                half3 shFill = SampleSH(N) * 0.42h;
                half3 ambientCol = lerp(shFill, skyFill * 0.55h + shFill * 0.50h, 0.60h);

                // Subtle rim-only sunlight translucency (never washes out backlit trees into flat lime)
                float backLit = pow(saturate(dot(V, -L)), 5.0) * (_SubsurfaceStrength * 0.22) * (_AlphaClip > 0.5 ? 1.0 : 0.0);
                half3 sssCol = (half3)mainLight.color * (half)backLit * texCol.rgb;

                half3 directCol = (half3)mainLight.color * (ndotl * 0.86h + wrap * 0.14h);

                // Subtle roughness-damped specular highlight
                float specPow = lerp(8.0, 32.0, effectiveSmooth);
                float spec = pow(max(1e-4, saturate(dot(N, H))), specPow) * effectiveSmooth * 0.18;

                // Ground-up natural AO so trunks/lower branches feel grounded
                float heightAO = lerp(0.74, 1.0, saturate(IN.positionWS.y * 0.22));
                half3 litCol = texCol.rgb * _BaseColor.rgb * (ambientCol + directCol) * (half)heightAO + sssCol + (half3)mainLight.color * (half)spec;

                // Seamless Nighttime dimming matching Skybox & Terrain
                float nightBlend = smoothstep(0.20, 0.90, _EnvNightFactor);
                litCol *= lerp(1.0h, (half)_NightDim, (half)nightBlend);

                // Atmospheric distance tint + Unity fog
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float hazeT = saturate((camDist - 120.0) / 480.0) * 0.35;
                litCol = lerp(litCol, _EnvSkyHorizonColor.rgb * lerp(0.65h, 0.22h, (half)nightBlend), (half)hazeT);
                litCol = MixFog(litCol, IN.fogFactor);

                return half4(litCol, texCol.a);
            }
            ENDHLSL
        }
    }
}
