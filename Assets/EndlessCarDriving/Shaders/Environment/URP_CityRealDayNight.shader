Shader "EndlessCarDriving/URP_CityRealDayNight"
{
    Properties
    {
        _CityTexArray ("City Albedo Texture Array", 2DArray) = "" {}
        _CityNormArray ("City Normal Texture Array", 2DArray) = "" {}
        _CityMaskArray ("City Night/Glass Mask Array (R:Win,G:Smooth,B:Temp,A:Sign)", 2DArray) = "" {}
        _InteriorAtlas ("Interior Mapping Room Atlas (2x2)", 2D) = "white" {}
        _BumpScale ("Facade Normal Bump Strength", Range(0.2, 2.5)) = 1.35
        _WindowFill ("Night Window Occupancy", Range(0.1, 0.95)) = 0.36
        _GlassReflect ("Glass Sky Reflection", Range(0.0, 1.8)) = 0.95
        _EmissivePower ("Night Window & Sign Glow", Range(0.0, 3.0)) = 1.68
        _CrownGlowPower ("Skyline Crown Rim Glow", Range(0.0, 3.0)) = 1.85
        _StreetWashPower ("Night Street Cyan/Amber Wash", Range(0.0, 1.5)) = 0.44
        _WarmWindowColor ("Warm Window Light Color", Color) = (1.0, 0.74, 0.36, 1.0)
        _CoolWindowColor ("Cool Office Light Color", Color) = (0.62, 0.93, 1.0, 1.0)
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
            Name "CityRealDayNightForward"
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
                float4 tangentOS  : TANGENT;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1; // x = texSlice, y = buildingSeed
                float2 uv2        : TEXCOORD2; // x = heightNorm (0..1), y = tierFlag (0=front,0.5=mid,0.65=hero,1=far)
                half4  color      : COLOR;     // rgb = subtle stone/glass tint, a = baked cavity/ground AO
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 tangentWS  : TEXCOORD2;
                float3 bitangentWS: TEXCOORD3;
                float2 uv0        : TEXCOORD4;
                float2 uv1        : TEXCOORD5;
                float2 uv2        : TEXCOORD6;
                half4  color      : COLOR;
                float  fogFactor  : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D_ARRAY(_CityTexArray);  SAMPLER(sampler_CityTexArray);
            TEXTURE2D_ARRAY(_CityNormArray); SAMPLER(sampler_CityNormArray);
            TEXTURE2D_ARRAY(_CityMaskArray); SAMPLER(sampler_CityMaskArray);
            TEXTURE2D(_InteriorAtlas); SAMPLER(sampler_InteriorAtlas);

            CBUFFER_START(UnityPerMaterial)
                float _BumpScale;
                float _WindowFill;
                float _GlassReflect;
                float _EmissivePower;
                float _CrownGlowPower;
                float _StreetWashPower;
                half4 _WarmWindowColor;
                half4 _CoolWindowColor;
                float _FogFadeFactor;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;

            float RealCityHash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            // Joost van Dongen 3D Interior Mapping projecting 16 randomized photorealistic rooms from 4x4 _InteriorAtlas
            half3 ComputeInteriorRoom(float2 roomFrac, float3 viewTS, float cellRnd, float suiteRnd, float floorBand, float isLit, float nightGlowEnv)
            {
                float depthRnd = frac(cellRnd * 3.71 + suiteRnd * 6.13);
                float roomDepth = lerp(1.05, 2.15, depthRnd);
                float3 rayOrigin = float3(roomFrac.x * 2.0 - 1.0, roomFrac.y * 2.0 - 1.0, 0.0);
                float3 rDir = float3(viewTS.x, viewTS.y, min(-0.08, viewTS.z));

                float3 invDir = 1.0 / (abs(rDir) > 1e-4 ? rDir : sign(rDir) * 1e-4);
                float tx = (sign(rDir.x) - rayOrigin.x) * invDir.x;
                float ty = (sign(rDir.y) - rayOrigin.y) * invDir.y;
                float tz = (-roomDepth - rayOrigin.z) * invDir.z;

                float tMin = min(min(tx, ty), tz);
                float3 hit = rayOrigin + rDir * tMin;

                // Project 3D room hit onto the 4x4 one-point perspective room atlas with true parallax
                float depthScale = 1.0 / (1.0 + saturate(-hit.z / roomDepth) * 0.92);
                float2 roomUV = hit.xy * depthScale * 0.5 + 0.5;
                if (suiteRnd > 0.5) roomUV.x = 1.0 - roomUV.x; // Random horizontal flip -> 32 room variations!

                // Select one of the 16 rooms (4x4 grid) randomly per window cell
                float qIdx = floor(frac(cellRnd * 13.73 + suiteRnd * 7.19 + floorBand * 3.31) * 16.0);
                float qx = fmod(qIdx, 4.0);
                float qy = floor(qIdx * 0.25);
                float2 atlasUV = (float2(qx, qy) + clamp(roomUV, 0.02, 0.98)) * 0.25;

                half3 texRoom = SAMPLE_TEXTURE2D(_InteriorAtlas, sampler_InteriorAtlas, atlasUV).rgb;
                float depthAO = lerp(1.0, 0.68, saturate(-hit.z / roomDepth));

                // Per-room warm/cool interior lighting variation + subtle half-drawn blinds on ~28% of windows
                half3 tempTint = lerp(half3(1.07, 0.94, 0.80), half3(0.84, 0.95, 1.08), frac(cellRnd * 9.17));
                float hasBlinds = step(0.72, frac(cellRnd * 5.31 + suiteRnd * 2.17));
                float blindDrop = lerp(0.45, 0.72, suiteRnd);
                float blindMask = hasBlinds * smoothstep(blindDrop - 0.04, blindDrop + 0.04, roomFrac.y);
                texRoom = lerp(texRoom * tempTint, half3(0.24, 0.25, 0.27), (half)(blindMask * 0.78));

                float dayVis = lerp(0.36, 0.14, nightGlowEnv);
                float nightLit = isLit * lerp(0.35, _EmissivePower * 1.05, nightGlowEnv);
                return texRoom * (half)((dayVis + nightLit) * depthAO);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS  = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.normalWS    = normInputs.normalWS;
                OUT.tangentWS   = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                OUT.uv0         = IN.uv0;
                OUT.uv1         = IN.uv1;
                OUT.uv2         = IN.uv2;
                OUT.color       = IN.color;
                OUT.fogFactor   = ComputeFogFactor(posInputs.positionCS.z) * _FogFadeFactor;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                int sliceIdx    = max(0, (int)round(IN.uv1.x));
                // Snap building seed strictly to an exact integer so barycentric interpolation NEVER causes pixel hash noise!
                float bSeed     = round(IN.uv1.y * 256.0);
                float hNorm     = saturate(IN.uv2.x);
                float tierFlag  = IN.uv2.y;

                half3 albedo = SAMPLE_TEXTURE2D_ARRAY(_CityTexArray, sampler_CityTexArray, IN.uv0, sliceIdx).rgb * IN.color.rgb;
                half4 nSample = SAMPLE_TEXTURE2D_ARRAY(_CityNormArray, sampler_CityNormArray, IN.uv0, sliceIdx);
                half4 mask   = SAMPLE_TEXTURE2D_ARRAY(_CityMaskArray, sampler_CityMaskArray, IN.uv0, sliceIdx);

                float winMask    = mask.r;
                float smoothness = mask.g;
                float roomVar    = mask.b;
                float signGlow   = mask.a;

                // Unpack uncompressed RGBA32 RGB tangent-space normal map directly (not DXT5nm packed!)
                float3 tN = nSample.xyz * 2.0 - 1.0;
                tN.xy *= _BumpScale;
                tN = normalize(float3(tN.xy, max(0.05, tN.z)));

                float3 tLen2 = float3(dot(IN.tangentWS, IN.tangentWS), dot(IN.bitangentWS, IN.bitangentWS), dot(IN.normalWS, IN.normalWS));
                float3 geomN = tLen2.z > 1e-6 ? IN.normalWS * rsqrt(tLen2.z) : float3(0.0, 1.0, 0.0);
                float3 tW = tLen2.x > 1e-6 ? IN.tangentWS * rsqrt(tLen2.x) : float3(1.0, 0.0, 0.0);
                float3 bW = tLen2.y > 1e-6 ? IN.bitangentWS * rsqrt(tLen2.y) : cross(geomN, tW);
                float3 N = normalize(tN.x * tW + tN.y * bW + tN.z * geomN);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float camDist     = length(IN.positionWS - _WorldSpaceCameraPos);
                float distLod     = smoothstep(280.0, 980.0, camDist);
                float nightBoost  = smoothstep(0.24, 0.88, _EnvNightFactor);
                float isSideWall  = 1.0 - smoothstep(0.55, 0.88, abs(geomN.y));

                // UV-locked 4x4 window room grid using strictly integer-snapped hashes -> ZERO stipple noise ever!
                float2 roomCoord = IN.uv0 * 4.0;
                float2 roomCell  = floor(roomCoord + 1e-4);
                float2 roomFrac  = frac(roomCoord);

                float2 hCell1 = fmod(abs(roomCell) + float2(bSeed, floor(roomCell.y * 0.5)), 127.0);
                float2 hCell2 = fmod(abs(float2(floor(roomCell.x * 0.34), roomCell.y)) + float2(bSeed * 2.0, bSeed), 127.0);
                float2 hFloor = float2(bSeed, fmod(abs(roomCell.y), 127.0));

                float cellRnd   = RealCityHash21(hCell1);
                float suiteRnd  = RealCityHash21(hCell2);
                float floorBand = RealCityHash21(hFloor);

                // Keep glass pane neutral dark/clear (no saturated color tints!) so environment sky reflections & 3D interiors look realistic
                float glassPaneMask = smoothstep(0.65, 0.90, winMask) * isSideWall;
                albedo = lerp(albedo, half3(0.26, 0.28, 0.31), (half)(glassPaneMask * 0.85));

                // Day & Sunset directional + sky hemisphere PBR shading with beveled facade normals
                float ndotl = saturate(dot(N, L));
                half3 skyHemi   = lerp(half3(0.22, 0.25, 0.30), _EnvSkyHorizonColor.rgb * 0.42h + SampleSH(N) * 0.68h, 0.74h);
                half3 directLit = (half3)mainLight.color * (ndotl * 0.96h);
                half3 litBase   = albedo * (skyHemi + directLit) * IN.color.a;

                // Architectural glass Fresnel sky reflection & crisp specular along glossy curtain-wall glazing
                float fresnel = pow(max(1e-4, 1.0 - saturate(dot(N, V))), 3.0);
                float3 R = reflect(-V, N);
                half3 skyRefl = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 0.85 + 0.12));
                float specPow = lerp(14.0, 96.0, smoothness);
                float sunSpec = pow(max(1e-4, saturate(dot(N, H))), specPow) * lerp(0.04, 0.78, smoothness * smoothness);
                float glassWeight = saturate((smoothness - 0.35) * 1.55) * isSideWall;

                half3 surfaceCol = litBase
                    + skyRefl * (half)((0.16 + 0.86 * fresnel) * _GlassReflect * glassWeight * (1.0 - distLod * 0.50))
                    + (half3)mainLight.color * (half)(sunSpec * glassWeight);

                // Night obsidian darkening: turns concrete & unlit glass deep charcoal-obsidian like downtown midnight
                float silhouetteScale = lerp(1.0, lerp(0.14, 0.08, step(0.85, tierFlag)), nightBoost);
                surfaceCol *= (half)silhouetteScale;

                // Keep mechanical floor gap clean near 88%..93% height
                float mechBand = 1.0 - smoothstep(0.88, 0.90, hNorm) * (1.0 - smoothstep(0.93, 0.95, hNorm));

                // Smooth analytical slot + low-threshold mask so distant/grazing mipmaps NEVER speckle into moiré!
                float slotMaskX = smoothstep(0.08, 0.15, roomFrac.x) * (1.0 - smoothstep(0.85, 0.92, roomFrac.x));
                float slotMaskY = smoothstep(0.15, 0.22, roomFrac.y) * (1.0 - smoothstep(0.78, 0.85, roomFrac.y));
                float analyticalPane = slotMaskX * slotMaskY;
                float cleanPane = lerp(smoothstep(0.24, 0.52, winMask), analyticalPane * step(0.15, winMask), saturate(distLod * 1.4));
                float verticalRoomGlow = lerp(0.72, 1.12, roomFrac.y);

                float nightGlowEnv = smoothstep(0.36, 0.92, _EnvNightFactor);
                float occ = saturate(_WindowFill * (0.74 + 0.52 * floorBand));
                float roomRoll = cellRnd * 0.65 + suiteRnd * 0.35;
                float isLitRoom = step(1.0 - occ, roomRoll) * cleanPane * isSideWall * mechBand;

                half3 roomTint = half3(1.0, 0.96, 0.88);
                float farBoost = lerp(1.0, 0.86, distLod);

                // 3D Ray-Box Interior Mapping behind near/mid-range glass panes (0 extra geometry!)
                half3 windowEmissive = roomTint * (half)(isLitRoom * verticalRoomGlow * lerp(0.78, 1.24, cellRnd) * nightGlowEnv * _EmissivePower * farBoost);
                if (camDist < 135.0 && cleanPane > 0.05 && isSideWall > 0.2)
                {
                    float3 viewTS = float3(dot(-V, tW), dot(-V, bW), dot(-V, geomN));
                    half3 interior3D = ComputeInteriorRoom(roomFrac, viewTS, cellRnd, suiteRnd, floorBand, isLitRoom, nightGlowEnv);
                    float interiorBlend = cleanPane * isSideWall * mechBand * (1.0 - smoothstep(95.0, 135.0, camDist));
                    // Neutral reflective glass + environment sky reflection on top of 3D interior room
                    half3 neutralGlassRefl = skyRefl * (half)((0.20 + 0.78 * fresnel) * _GlassReflect * glassWeight) + (half3)mainLight.color * (half)(sunSpec * glassWeight);
                    surfaceCol = lerp(surfaceCol, interior3D * 0.72h + neutralGlassRefl, (half)interiorBlend);
                    windowEmissive *= (half)(1.0 - interiorBlend);
                }

                // Clean Ground-Floor Storefront Marquee Fascia (subtle architectural accent)
                float isPodium = (1.0 - smoothstep(0.08, 0.16, hNorm)) * (1.0 - step(0.85, tierFlag));
                half3 signTint = lerp(half3(0.24, 0.82, 0.98), albedo * 1.35h, 0.45h);
                half3 signEmissive = signTint * (half)(signGlow * isPodium * isSideWall * nightGlowEnv * _EmissivePower * 0.65);

                // Street-level electric cyan & warm amber urban canyon light wash climbing lower podiums
                float streetH = exp(-hNorm * 7.2) * isSideWall * (1.0 - step(0.85, tierFlag));
                float streetTile = RealCityHash21(float2(floor(IN.positionWS.x * 0.035), floor(IN.positionWS.z * 0.028)));
                half3 streetTint = lerp(half3(0.06, 0.68, 0.96), half3(0.98, 0.54, 0.16), step(0.62, streetTile));
                half3 streetWash = streetTint * (half)(streetH * nightBoost * _StreetWashPower * (0.42 + 0.58 * (1.0 - glassWeight)));

                // Hero skyscraper glowing top crown band (tall corridor landmarks & far harbor skyline towers)
                float isHeroSkyline = step(0.42, tierFlag);
                float crownMask = smoothstep(0.968, 0.984, hNorm) * (1.0 - smoothstep(0.994, 1.003, hNorm)) * isSideWall * isHeroSkyline;
                float hasCrown = step(0.24, frac(bSeed * 0.37));
                half3 crownTint = lerp(half3(0.56, 0.92, 1.0), half3(0.94, 0.98, 1.0), step(0.45, frac(bSeed * 0.71)));
                half3 crownEmissive = crownTint * (half)(crownMask * hasCrown * nightBoost * _CrownGlowPower);

                half3 finalCol = surfaceCol + windowEmissive + signEmissive + streetWash + crownEmissive;
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
