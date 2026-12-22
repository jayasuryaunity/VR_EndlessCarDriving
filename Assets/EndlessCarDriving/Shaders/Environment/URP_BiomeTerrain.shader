Shader "EndlessCarDriving/URP_BiomeTerrain"
{
    Properties
    {
        _PrimaryAlbedo ("Primary Flat/Slope Albedo (Sand / Pine Turf)", 2D) = "white" {}
        _PrimaryNormal ("Primary Normal", 2D) = "bump" {}
        _SteepAlbedo   ("Steep Cliff/Mesa Albedo (Sandstone / Granite)", 2D) = "white" {}
        _SteepNormal   ("Steep Cliff/Mesa Normal", 2D) = "bump" {}
        _FlatScale     ("World Scale Flat", Float) = 0.085
        _SteepScale    ("World Scale Steep Strata", Float) = 0.045
        _BumpStrength  ("Normal Bump Strength", Range(0.2, 2.5)) = 1.45
        _FlatTint      ("Flat Surface Tint", Color) = (1, 1, 1, 1)
        _SteepTint     ("Steep Cliff Tint", Color) = (1, 1, 1, 1)
        _SmoothFlat    ("Flat Smoothness", Range(0.0, 0.7)) = 0.14
        _SmoothSteep   ("Cliff Smoothness", Range(0.0, 0.7)) = 0.24
        _IsDesertMode  ("Desert Strata Mode (0=Alpine, 1=Desert)", Range(0, 1)) = 0.0
        _FogFadeFactor ("Atmospheric Fog Multiplier", Range(0.2, 1.4)) = 1.0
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
            Name "BiomeTerrainForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR; // r = steepRockBias, g = extraTintVar, b = snow/var, a = AO
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : COLOR;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_PrimaryAlbedo); SAMPLER(sampler_PrimaryAlbedo);
            TEXTURE2D(_PrimaryNormal); SAMPLER(sampler_PrimaryNormal);
            TEXTURE2D(_SteepAlbedo);   SAMPLER(sampler_SteepAlbedo);
            TEXTURE2D(_SteepNormal);   SAMPLER(sampler_SteepNormal);

            CBUFFER_START(UnityPerMaterial)
                float _FlatScale;
                float _SteepScale;
                float _BumpStrength;
                half4 _FlatTint;
                half4 _SteepTint;
                float _SmoothFlat;
                float _SmoothSteep;
                float _IsDesertMode;
                float _FogFadeFactor;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;

            float TerrainHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float TerrainValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = TerrainHash21(i);
                float b = TerrainHash21(i + float2(1.0, 0.0));
                float c = TerrainHash21(i + float2(0.0, 1.0));
                float d = TerrainHash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Dual-scale anti-tiling triplanar albedo sampling (single-scale beyond 160m for high VR FPS)
            half3 SampleTriplanarDetailAlbedo(TEXTURE2D_PARAM(tex, samp), float3 posWS, float3 absN, float scale, float camDist)
            {
                float3 w = pow(absN, 3.5);
                w /= max(0.0001, w.x + w.y + w.z);

                half3 cx1 = SAMPLE_TEXTURE2D(tex, samp, posWS.zy * scale).rgb;
                half3 cy1 = SAMPLE_TEXTURE2D(tex, samp, posWS.xz * scale).rgb;
                half3 cz1 = SAMPLE_TEXTURE2D(tex, samp, posWS.xy * scale).rgb;
                half3 nearCol = cx1 * (half)w.x + cy1 * (half)w.y + cz1 * (half)w.z;

                if (camDist > 165.0)
                    return nearCol * 1.05h;

                // Secondary rotated macro sample only in near/mid range to break periodic repetition
                float2 rotXZ = float2(posWS.x * 0.866 - posWS.z * 0.5, posWS.x * 0.5 + posWS.z * 0.866);
                half3 cx2 = SAMPLE_TEXTURE2D(tex, samp, posWS.zy * (scale * 0.27) + float2(0.37, 0.19)).rgb;
                half3 cy2 = SAMPLE_TEXTURE2D(tex, samp, rotXZ * (scale * 0.27) + float2(0.13, 0.61)).rgb;
                half3 cz2 = SAMPLE_TEXTURE2D(tex, samp, posWS.xy * (scale * 0.27) + float2(0.53, 0.29)).rgb;
                half3 macroCol = cx2 * (half)w.x + cy2 * (half)w.y + cz2 * (half)w.z;

                float macroBlend = 0.48 * (1.0 - smoothstep(100.0, 165.0, camDist));
                return lerp(nearCol, nearCol * macroCol * 1.45h, (half)macroBlend);
            }

            float3 SampleTriplanarNormalWS(TEXTURE2D_PARAM(tex, samp), float3 posWS, float3 N, float3 absN, float scale, float bumpStr)
            {
                float3 w = pow(absN, 3.5);
                w /= max(0.0001, w.x + w.y + w.z);

                float3 nx = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.zy * scale), bumpStr);
                float3 ny = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.xz * scale), bumpStr);
                float3 nz = UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.xy * scale), bumpStr);

                float3 tx = float3(0.0, nx.y, nx.x) + N;
                float3 ty = float3(ny.x, 0.0, ny.y) + N;
                float3 tz = float3(nz.x, nz.y, 0.0) + N;

                return normalize(tx * w.x + ty * w.y + tz * w.z);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.color      = IN.color;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z) * _FogFadeFactor;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float3 absN = abs(N);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float detailFade = 1.0 - smoothstep(140.0, 520.0, camDist);

                // Slope-driven transition: rock/cliff faces take steep texture, gentle slopes take turf/sand
                float slopeSteep = smoothstep(0.32, 0.72, 1.0 - saturate(N.y));
                float cliffBlend = saturate(max(slopeSteep, IN.color.r));

                half3 albFlat  = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(_PrimaryAlbedo, sampler_PrimaryAlbedo), IN.positionWS, absN, _FlatScale, camDist) * _FlatTint.rgb;
                half3 albSteep = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(_SteepAlbedo, sampler_SteepAlbedo), IN.positionWS, absN, _SteepScale, camDist) * _SteepTint.rgb;

                // World-space procedural macro patch variation (breaks uniformity across kilometers of terrain)
                float macroNoise = TerrainValueNoise(IN.positionWS.xz * 0.014);
                float fineNoise  = TerrainValueNoise(IN.positionWS.xz * 0.16);
                float macroTint  = lerp(0.84, 1.16, macroNoise);

                if (_IsDesertMode > 0.5)
                {
                    // Multi-band sedimentary Navajo sandstone strata + dark vertical desert varnish streaks
                    float warp = (macroNoise - 0.5) * 4.5 + (fineNoise - 0.5) * 0.9;
                    float strata1 = sin((IN.positionWS.y + warp) * 0.52);
                    float strata2 = sin((IN.positionWS.y + warp * 0.5) * 1.85);
                    float varnish = smoothstep(0.45, 0.85, TerrainValueNoise(float2(IN.positionWS.x * 0.09, IN.positionWS.z * 0.09)));

                    half3 redBand  = half3(0.58, 0.24, 0.14);
                    half3 buffBand = half3(0.92, 0.64, 0.39);
                    half3 sienna   = half3(0.74, 0.36, 0.20);
                    half3 strataCol = lerp(redBand, sienna, (half)(strata1 * 0.5 + 0.5));
                    strataCol = lerp(strataCol, buffBand, (half)smoothstep(0.35, 0.85, strata2 * 0.5 + 0.5) * 0.65h);
                    strataCol *= lerp(1.0h, 0.72h, (half)(varnish * slopeSteep * 0.55));
                    albSteep = lerp(albSteep, albSteep * strataCol * 1.45h, 0.68h);

                    // Dry sun-baked red-ochre gravel/hardpan near highway shoulder vs golden dunes further out
                    float roadGravel = 1.0 - smoothstep(14.0, 26.0, abs(IN.positionWS.x));
                    half3 gravelCol = half3(0.52, 0.38, 0.28) * (half)lerp(0.85, 1.15, fineNoise);
                    albFlat = lerp(albFlat, gravelCol, (half)(roadGravel * 0.55));
                }
                else
                {
                    // Alpine forest floor pine loam + rocky talus scree + lichen mineral variation
                    float screeMask = smoothstep(0.22, 0.58, 1.0 - saturate(N.y)) * 0.55 + macroNoise * 0.25;
                    albFlat = lerp(albFlat * half3(0.84, 0.94, 0.78), albSteep * 0.92h, (half)saturate(screeMask * 0.45));

                    // Geological granite vein bands
                    float vein = smoothstep(0.72, 0.92, TerrainValueNoise(float2(IN.positionWS.x * 0.04 + IN.positionWS.y * 0.08, IN.positionWS.z * 0.04)));
                    albSteep = lerp(albSteep, albSteep * half3(0.68, 0.70, 0.74), (half)(vein * 0.45));
                }

                half3 albedo = lerp(albFlat, albSteep, (half)cliffBlend) * (half)macroTint;

                // Realistic slope-gated snow accumulation ONLY on flatter upper alpine ridges (not sheer cliffs!)
                float snowSlopeGate = smoothstep(0.45, 0.85, saturate(N.y));
                float snowMask = saturate(IN.color.b) * snowSlopeGate * (1.0 - _IsDesertMode);
                albedo = lerp(albedo, half3(0.90, 0.93, 0.97), (half)(snowMask * 0.88));

                float3 finalN = N;
                if (camDist < 135.0)
                {
                    float nStr = (_IsDesertMode > 0.5 ? _BumpStrength * 0.70 : _BumpStrength) * lerp(0.55, 1.0, detailFade);
                    float3 nFlat  = SampleTriplanarNormalWS(TEXTURE2D_ARGS(_PrimaryNormal, sampler_PrimaryNormal), IN.positionWS, N, absN, _FlatScale, nStr);
                    float3 nSteep = SampleTriplanarNormalWS(TEXTURE2D_ARGS(_SteepNormal, sampler_SteepNormal), IN.positionWS, N, absN, _SteepScale, _BumpStrength * 1.15);
                    finalN = normalize(lerp(nFlat, nSteep, cliffBlend));
                }

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(finalN, L));
                float wrap = saturate(dot(finalN, L) * 0.52 + 0.48);
                half3 skyFill = lerp(half3(0.18, 0.22, 0.26), _EnvSkyHorizonColor.rgb * 0.48h + SampleSH(finalN) * 0.65h, 0.74h);
                half3 directLit = (half3)mainLight.color * (ndotl * 0.96h + wrap * 0.14h);

                float smoothVal = lerp(_SmoothFlat, _SmoothSteep, cliffBlend);
                // Specular Anti-Aliasing via screen-space normal variance to suppress sub-pixel edge flicker
                float3 dndx = ddx(finalN);
                float3 dndy = ddy(finalN);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.6);
                smoothVal *= (1.0 - nVar);
                float specPow = lerp(12.0, 54.0, smoothVal);
                float spec = pow(max(1e-4, saturate(dot(finalN, H))), specPow) * smoothVal * 0.34;

                half3 litCol = albedo * (skyFill + directLit) * IN.color.a + (half3)mainLight.color * (half)spec;

                // Nighttime moonlit alpine & desert canyon atmosphere (clearly visible under silvery moonlight)
                float nightBoost = smoothstep(0.25, 0.90, _EnvNightFactor);
                float moonRim = pow(max(1e-4, 1.0 - saturate(dot(finalN, V))), 2.6) * saturate(finalN.y * 0.6 + 0.4);
                half3 nightMoonTint = lerp(half3(0.30, 0.44, 0.66), half3(0.38, 0.34, 0.48), (half)_IsDesertMode);
                litCol *= lerp(1.0h, 0.68h, (half)nightBoost);
                litCol += nightMoonTint * (half)(moonRim * nightBoost * 0.36);

                // Subtle highway verge streetlight spill onto nearest low shoulders
                float nearRoad = (1.0 - smoothstep(13.0, 25.0, abs(IN.positionWS.x))) * (1.0 - smoothstep(2.5, 8.0, IN.positionWS.y));
                float poolCycle = 0.5 + 0.5 * cos((IN.positionWS.z - 20.0) * (6.2831853 / 40.0));
                float pool = pow(max(1e-4, poolCycle), 2.6) * nearRoad * nightBoost;
                half3 lampCol = lerp(half3(0.08, 0.68, 0.95), half3(0.98, 0.58, 0.18), step(0.0, sin(IN.positionWS.z * 0.0523599)));
                litCol += lampCol * (half)(pool * 0.22);

                litCol = MixFog(litCol, IN.fogFactor);
                return half4(litCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
