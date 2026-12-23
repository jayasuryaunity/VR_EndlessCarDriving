Shader "EndlessCarDriving/URP_HighwayAsphalt"
{
    Properties
    {
        _BaseMap ("Asphalt & Markings Albedo", 2D) = "gray" {}
        _BumpMap ("Macro Road Normal Map", 2D) = "bump" {}
        [NoScaleOffset] _DetailBumpMap ("Micro Granite Detail Normal", 2D) = "bump" {}
        _BumpScale ("Macro Normal Strength", Range(0.0, 2.5)) = 0.85
        _DetailBumpScale ("Micro Detail Normal Strength", Range(0.0, 2.5)) = 1.45
        _DetailTiling ("Micro Detail World Tiling", Float) = 0.42
        _BaseColor ("Asphalt Tint", Color) = (1.0, 1.0, 1.0, 1.0)
        _Smoothness ("Dry Asphalt Sheen", Range(0.05, 0.9)) = 0.30
        _WetNightSmoothness ("Night/Wet Sheen Boost", Range(0.0, 0.5)) = 0.24
        _ReflectTint ("Sky Fresnel Reflect Tint", Color) = (0.55, 0.72, 0.95, 1.0)
        _CatEyeColor ("Reflector Stud Color", Color) = (1.0, 0.92, 0.72, 1.0)
        _CatEyeIntensity ("Reflector Stud Brightness", Range(0.0, 3.0)) = 1.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "HighwayAsphaltForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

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
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float3 tangentWS  : TEXCOORD3;
                float3 bitangentWS: TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_DetailBumpMap); SAMPLER(sampler_DetailBumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _BumpScale;
                float _DetailBumpScale;
                float _DetailTiling;
                float _Smoothness;
                float _WetNightSmoothness;
                half4 _ReflectTint;
                half4 _CatEyeColor;
                float _CatEyeIntensity;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            float4 _EnvTunnelBounds; // x = minZ, y = maxZ, z = fadeMeters, w = active(0/1)

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.tangentWS = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 baseUV = float2((IN.positionWS.x + 12.0) * (1.0 / 24.0), IN.positionWS.z * 0.05);
                half3 texAlbedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, baseUV).rgb * _BaseColor.rgb;

                float paintMask = smoothstep(0.32, 0.52, max(texAlbedo.r, texAlbedo.b));
                half3 albedo = lerp(texAlbedo * 0.88h, texAlbedo * 1.14h, (half)paintMask);

                // Dual-scale crushed granite detail normal + macro road normal
                float3 tMacro = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, baseUV), _BumpScale * (1.0 - paintMask * 0.65));
                float3 tDetail = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailBumpMap, sampler_DetailBumpMap, IN.positionWS.xz * _DetailTiling), _DetailBumpScale * (1.0 - paintMask * 0.55));
                float3 tCombined = normalize(float3(tMacro.xy + tDetail.xy, tMacro.z * tDetail.z));

                float3x3 tbn = float3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS));
                float3 N = normalize(mul(tCombined, tbn));
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(N, L));
                half3 ambient = lerp(half3(0.28, 0.30, 0.34), SampleSH(N) * 0.65h + _EnvSkyHorizonColor.rgb * 0.25h, 0.55h);
                half3 diffuse = albedo * (ambient + (half3)mainLight.color * (ndotl * 0.78h * mainLight.shadowAttenuation));

                // Dark tire-wear groove polish creates subtle longitudinal roughness realism
                float smooth = saturate(_Smoothness + _WetNightSmoothness * _EnvNightFactor);
                float specPow = lerp(28.0, 128.0, smooth);
                float spec = pow(saturate(dot(N, H)), specPow) * lerp(0.18, 0.52, smooth) * mainLight.shadowAttenuation;

                float fresnel = pow(1.0 - saturate(dot(N, V)), 4.6);
                half3 envReflectCol = lerp(_ReflectTint.rgb, _EnvSkyHorizonColor.rgb, 0.55h);
                half3 specCol = (half3)mainLight.color * spec + envReflectCol * (fresnel * lerp(0.08h, 0.32h, (half)smooth));

                float wx = IN.positionWS.x;
                // Procedural Tunnel Lighting Integration inside tunnel Z-span
                float tunnelMask = smoothstep(0.0, _EnvTunnelBounds.z, IN.positionWS.z - _EnvTunnelBounds.x)
                                 * smoothstep(0.0, _EnvTunnelBounds.z, _EnvTunnelBounds.y - IN.positionWS.z)
                                 * _EnvTunnelBounds.w;
                if (tunnelMask > 0.001)
                {
                    float dxT = abs(wx) - 6.13;
                    float dzT = (frac(IN.positionWS.z * 0.1) - 0.5) * 10.0;
                    float tPool = exp(-(dxT * dxT * 0.015 + dzT * dzT * 0.020));
                    float centerWash = exp(-wx * wx * 0.008) * 0.14;
                    float tGlow = 0.06 + 0.25 * tPool + centerWash;
                    half3 tRoadDiff = albedo * (half3(0.055h, 0.060h, 0.070h) + half3(1.0h, 0.88h, 0.68h) * (half)tGlow);
                    float3 L_tun = normalize(float3(-sign(wx + 1e-4) * (abs(wx) - 6.13) * 0.25, 1.0, -dzT * 0.08));
                    float tSpec = pow(saturate(dot(N, normalize(L_tun + V))), 44.0) * (0.06 + 0.22 * tPool);
                    half3 tSpecCol = half3(1.0h, 0.89h, 0.72h) * (half)(tSpec + fresnel * 0.02h);
                    diffuse = lerp(diffuse, tRoadDiff, (half)tunnelMask);
                    specCol = lerp(specCol, tSpecCol, (half)tunnelMask);
                }

                // Zero-cost cinematic night streetlight pools (alternating cool cyan-ice LED & warm amber sodium)
                float lampPeriod = 30.0;
                float lampSlot = floor(IN.positionWS.z / lampPeriod);
                float lampZ = (frac(IN.positionWS.z / lampPeriod) - 0.5) * lampPeriod;
                float sideMask = exp(-pow(abs(wx) - 8.5, 2.0) * 0.032) + exp(-wx * wx * 0.015) * 0.55;
                float poolFalloff = exp(-(lampZ * lampZ) * 0.020) * saturate(sideMask);
                float isAmberPool = step(0.55, frac(sin(lampSlot * 12.9898) * 43758.5453));
                half3 poolTint = lerp(half3(0.14, 0.68, 0.94), half3(1.0, 0.62, 0.22), (half)isAmberPool);
                float nightPoolMask = smoothstep(0.35, 0.95, _EnvNightFactor) * (1.0 - tunnelMask);
                half3 streetPools = poolTint * (half)(poolFalloff * nightPoolMask * 0.42) * (albedo * 1.4h + (half3)fresnel * 0.55h);

                // World-locked reflective Cat's-Eye lane studs every 10m
                float wzRepeat = frac(IN.positionWS.z * 0.1) * 10.0;
                float studZ = 1.0 - smoothstep(0.05, 0.12, abs(wzRepeat - 5.0));
                float dLane = min(min(abs(wx + 5.250), abs(wx - 0.0235)), abs(wx - 5.2965));
                float whiteStud = (1.0 - smoothstep(0.04, 0.09, dLane)) * studZ;
                float amberStud = (1.0 - smoothstep(0.04, 0.09, abs(wx + 10.58))) * studZ;

                float studVis = lerp(0.28, 1.45, _EnvNightFactor) * _CatEyeIntensity;
                half3 catEyes = _CatEyeColor.rgb * (whiteStud * studVis) + half3(1.0, 0.68, 0.12) * (amberStud * studVis * 1.15);

                half3 color = diffuse + specCol + streetPools + catEyes;
                half3 tunFogCol = lerp(unity_FogColor.rgb, half3(0.10h, 0.095h, 0.09h), (half)tunnelMask);
                color = MixFogColor(color, tunFogCol, IN.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
