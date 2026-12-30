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

        [Header(Set from script)]
        [NoScaleOffset] _DesertFlatAlbedo  ("Blend: Desert Flat Albedo", 2D) = "white" {}
        [NoScaleOffset] _DesertSteepAlbedo ("Blend: Desert Steep Albedo", 2D) = "white" {}
        _DesertFlatScale  ("Blend: Desert Flat Scale", Float) = 0.145
        _DesertSteepScale ("Blend: Desert Steep Scale", Float) = 0.055
        _DistantTerrain   ("Distant Mountain Mesh", Float) = 0.0
        _UseRelief        ("Use Mountain Relief Map", Float) = 0.0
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
            // Alpine/desert cross-fade. The material that enables it is created at runtime, so shader_feature would strip it.
            #pragma multi_compile_local_fragment _ _BIOME_BLEND

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR; // r = steepRockBias, g = gravel, b = snow, a = AO
                float3 biome      : TEXCOORD0; // x = desert weight, y = conifer canopy, z = metres tucked under the roadside chunks
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : COLOR;
                float2 fogHeight  : TEXCOORD2; // y = height before the horizon sink
                half3  biome      : TEXCOORD3; // z = 1 palm coast, -1 redwoods
                nointerpolation float2 relief : TEXCOORD4; // x = array slice, or -1 without a map; y = world z where that tile starts
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_PrimaryAlbedo); SAMPLER(sampler_PrimaryAlbedo);
            TEXTURE2D(_PrimaryNormal); SAMPLER(sampler_PrimaryNormal);
            TEXTURE2D(_SteepAlbedo);   SAMPLER(sampler_SteepAlbedo);
            TEXTURE2D(_SteepNormal);   SAMPLER(sampler_SteepNormal);
            TEXTURE2D(_DesertFlatAlbedo);
            TEXTURE2D(_DesertSteepAlbedo);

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
                float _DesertFlatScale;
                float _DesertSteepScale;
                float _DistantTerrain;
                float _UseRelief;
            CBUFFER_END

            // Normals and shade of the eroded slopes, finer than the meshes. Filled by HorizonTerrainRelief, one slice per 960 m.
            TEXTURE2D_ARRAY(_TerrainRelief); SAMPLER(sampler_TerrainRelief);
            float4 _TerrainReliefMap;      // x = first metre from the road, y = curve length, z = curve power, w = texel inset along the road
            float  _TerrainReliefTile[5];  // world tile held by each slice

            float _EnvNightFactor;
            float _EnvCarZ;
            half4 _EnvSkyHorizonColor;

            // Whole numbers, because the two cells that share a corner must get exactly the same value. A sine or fraction hash
            // rounds differently far down the road, and the terrain then shows as a patchwork of squares.
            float TerrainHash21(float2 cell)
            {
                uint2 q = (uint2)(int2)cell * uint2(1597334673u, 3812015801u);
                uint n = (q.x ^ q.y) * 1597334673u;
                return (float)(n >> 8) * (1.0 / 16777215.0);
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

            // Projections that would add under 3% get weight 0, and the samplers below skip their texture reads. Weights
            // reach 0 exactly where a read is skipped, so no edge shows.
            float3 TriplanarWeights(float3 absN)
            {
                float3 w = pow(absN, 3.5);
                w /= max(0.0001, w.x + w.y + w.z);
                w = max(w - 0.03, 0.0);
                return w / max(0.0001, w.x + w.y + w.z);
            }

            // Fine layer up close, multiplied by a rotated large layer to hide tiling. Past 180 m only the large layer is
            // sampled: the fine one would have mipped to a flat colour and left distant slopes looking like plastic.
            half3 SampleTriplanarDetailAlbedo(TEXTURE2D_PARAM(tex, samp), float3 posWS, float3 absN, float scale, float camDist)
            {
                float3 w = TriplanarWeights(absN);

                float2 rotXZ = float2(posWS.x * 0.866 - posWS.z * 0.5, posWS.x * 0.5 + posWS.z * 0.866);
                float farScale = scale * 0.27;
                float bias = 0.25;
                half3 macroCol = 0.0h;
                if (w.x > 0.0) macroCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, posWS.zy * farScale + float2(0.37, 0.19), bias).rgb * (half)w.x;
                if (w.y > 0.0) macroCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, rotXZ * farScale + float2(0.13, 0.61), bias).rgb * (half)w.y;
                if (w.z > 0.0) macroCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, posWS.xy * farScale + float2(0.53, 0.29), bias).rgb * (half)w.z;

                // The large layer repeats every 80 m or so, which showed as rows of waves on a whole mountain side. A much
                // larger copy of it breaks the rows up.
                if (camDist > 180.0)
                {
                    half3 hugeCol = SAMPLE_TEXTURE2D(tex, samp, rotXZ * farScale * 0.19).rgb;
                    half hugeLum = dot(hugeCol, half3(0.3, 0.59, 0.11)) / max(0.02h, dot(macroCol, half3(0.3, 0.59, 0.11)));
                    return macroCol * 1.05h * lerp(1.0h, clamp(hugeLum, 0.5h, 1.7h), 0.55h * (half)smoothstep(180.0, 420.0, camDist));
                }

                half3 nearCol = 0.0h;
                if (w.x > 0.0) nearCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, posWS.zy * scale, 0.18).rgb * (half)w.x;
                if (w.y > 0.0) nearCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, posWS.xz * scale, 0.18).rgb * (half)w.y;
                if (w.z > 0.0) nearCol += SAMPLE_TEXTURE2D_BIAS(tex, samp, posWS.xy * scale, 0.18).rgb * (half)w.z;

                half3 detailed = lerp(nearCol, nearCol * macroCol * 1.45h, 0.48h);
                return lerp(detailed, macroCol * 1.05h, (half)smoothstep(70.0, 180.0, camDist));
            }
            float3 SampleTriplanarNormalWS(TEXTURE2D_PARAM(tex, samp), float3 posWS, float3 N, float3 absN, float scale, float bumpStr)
            {
                float3 w = TriplanarWeights(absN);
                float3 sum = N;
                if (w.x > 0.0) sum.zy += UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.zy * scale), bumpStr).xy * w.x;
                if (w.y > 0.0) sum.xz += UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.xz * scale), bumpStr).xy * w.y;
                if (w.z > 0.0) sum.xy += UnpackNormalScale(SAMPLE_TEXTURE2D(tex, samp, posWS.xy * scale), bumpStr).xy * w.z;
                return normalize(sum);
            }

            half3 AlpineSurface(float3 posWS, float3 N, float3 absN, float camDist, float cliffBlend, float macroNoise, float fineNoise, float gully, float snow, float canopy, float region,
                TEXTURE2D_PARAM(flatTex, flatSamp), TEXTURE2D_PARAM(steepTex, steepSamp), float flatScale, float steepScale)
            {
                half3 albFlat  = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(flatTex, flatSamp), posWS, absN, flatScale, camDist) * _FlatTint.rgb;
                half3 albSteep = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(steepTex, steepSamp), posWS, absN, steepScale, camDist) * _SteepTint.rgb;

                // Alpine forest floor pine loam + rocky talus scree + lichen mineral variation
                float screeMask = smoothstep(0.22, 0.58, 1.0 - saturate(N.y)) * 0.55 + macroNoise * 0.25;
                albFlat = lerp(albFlat * half3(0.84, 0.94, 0.78), albSteep * 0.92h, (half)saturate(screeMask * 0.45));

                // Coast: dry golden grass on the hill side, sand on the sea side, dark where the waves reach it.
                // Redwoods: a floor of brown needles.
                half coast = (half)saturate(region), litter = (half)saturate(-region);
                half turf = dot(albFlat, half3(0.3, 0.59, 0.11));
                half3 dryGrass = turf * half3(2.65, 1.95, 0.92) + half3(0.055, 0.037, 0.010);
                half3 sand = half3(0.56, 0.455, 0.325) * (0.72h + turf * 1.5h) * (half)lerp(0.92, 1.06, fineNoise);
                sand *= (half)lerp(0.55, 1.0, smoothstep(-2.2, -1.2, posWS.y));
                half onBeach = (half)smoothstep(17.0, 31.0, posWS.x + (macroNoise + fineNoise - 1.0) * 14.0);
                albFlat = lerp(albFlat, lerp(dryGrass, sand, onBeach), coast * (half)lerp(0.80, 1.0, max(onBeach, macroNoise)));
                albFlat = lerp(albFlat, turf * half3(1.55, 1.02, 0.66), litter * (half)smoothstep(0.25, 0.65, fineNoise * 0.6 + macroNoise * 0.5) * 0.8h);

                // Granite in warm and cold beds that follow the height, with darker wet rock down the gullies
                float bed = TerrainValueNoise(float2(posWS.y * 0.045 + macroNoise * 2.6, dot(posWS.xz, float2(0.0021, 0.0017))));
                albSteep *= lerp(half3(1.10, 1.02, 0.92), half3(0.80, 0.84, 0.92), (half)smoothstep(0.25, 0.75, bed));
                albSteep *= (half)lerp(0.74, 1.14, smoothstep(0.15, 0.85, gully));

                // Conifer cover on slopes beyond the instanced trees, thinning out over rock and in clearings
                float crowns = TerrainValueNoise(posWS.xz * 0.21) * 0.6 + TerrainValueNoise(posWS.xz * 0.055 + 9.7) * 0.7;
                // Denser, and from closer up, behind the redwoods
                float forest = canopy * smoothstep(0.42 - 0.26 * litter, 0.72 - 0.24 * litter, crowns) * smoothstep(110.0 - 45.0 * litter, 240.0 - 100.0 * litter, camDist);
                half3 crownCol = lerp(half3(0.014, 0.030, 0.018), half3(0.055, 0.082, 0.040), (half)(fineNoise * fineNoise));
                albFlat = lerp(albFlat, crownCol, (half)(forest * 0.94));

                half3 albedo = lerp(albFlat, albSteep, (half)(cliffBlend * (1.0 - forest * 0.55)));

                // Snow lies on ledges and gentle faces and stays longest in the gullies; steep ribs shed it
                float hold = smoothstep(0.60, 0.80, saturate(N.y) + (fineNoise - 0.5) * 0.10 + (0.5 - gully) * 0.30);
                float cover = snow * 1.2 + (0.5 - gully) * 0.35;
                float snowMask = smoothstep(0.38, 0.62, cover) * hold * step(0.004, snow);
                return lerp(albedo, half3(0.86, 0.90, 0.96), (half)(snowMask * 0.94));
            }

            half3 DesertSurface(float3 posWS, float3 N, float3 absN, float camDist, float cliffBlend, float slopeSteep, float macroNoise, float fineNoise,
                TEXTURE2D_PARAM(flatTex, flatSamp), TEXTURE2D_PARAM(steepTex, steepSamp), float flatScale, float steepScale)
            {
                half3 albFlat  = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(flatTex, flatSamp), posWS, absN, flatScale, camDist) * _FlatTint.rgb;
                half3 albSteep = 0.0h;
                if (cliffBlend > 0.0) albSteep = SampleTriplanarDetailAlbedo(TEXTURE2D_ARGS(steepTex, steepSamp), posWS, absN, steepScale, camDist) * _SteepTint.rgb;

                // Sandstone beds of uneven thickness, a little warped, with fine laminae inside them
                float bedY = posWS.y + (macroNoise - 0.5) * 5.0 + (fineNoise - 0.5) * 0.7;
                float beds = TerrainValueNoise(float2(bedY * 0.21, 7.3)) * 0.7 + TerrainValueNoise(float2(bedY * 0.53, 3.7)) * 0.3;
                float laminae = TerrainValueNoise(float2(bedY * 1.9, 11.9));
                half3 strataCol = lerp(half3(0.47, 0.165, 0.085), half3(0.66, 0.270, 0.130), (half)smoothstep(0.22, 0.60, beds));
                strataCol = lerp(strataCol, half3(0.80, 0.470, 0.255), (half)smoothstep(0.62, 0.80, beds) * 0.60h);
                strataCol *= (half)lerp(0.90, 1.07, laminae);
                // Dark desert varnish runs down the walls in streaks
                float streaks = TerrainValueNoise(float2(posWS.x * 0.31 + posWS.z * 0.27, posWS.y * 0.035)) * 0.65
                              + TerrainValueNoise(float2(posWS.x * 0.93 - posWS.z * 0.81, posWS.y * 0.07)) * 0.35;
                strataCol *= lerp(1.0h, 0.66h, (half)(smoothstep(0.52, 0.80, streaks) * slopeSteep));
                // The rock texture brings its own even stripes; mostly its light and dark is used, so the beds above decide the layers
                half rockLum = dot(albSteep, half3(0.3, 0.59, 0.11));
                albSteep = strataCol * lerp(1.0h, rockLum / 0.194h, 0.42h) * 1.12h;

                // Dry sun-baked red-ochre gravel/hardpan near highway shoulder vs golden dunes further out
                float roadGravel = 1.0 - smoothstep(14.0, 26.0, abs(posWS.x));
                half3 gravelCol = half3(0.52, 0.38, 0.28) * (half)lerp(0.85, 1.15, fineNoise);
                albFlat = lerp(albFlat, gravelCol, (half)(roadGravel * 0.55));

                return lerp(albFlat, albSteep, (half)cliffBlend);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.fogHeight.y = posWS.y;
                if (_DistantTerrain > 0.5)
                {
                    // Duck under the detailed roadside chunks wherever they exist, and rise as they run out ahead
                    float ahead = posWS.z - _EnvCarZ;
                    posWS.y -= IN.biome.z * smoothstep(-300.0, -230.0, ahead) * (1.0 - smoothstep(960.0, 1060.0, ahead));
                    // Sink below the horizon before the last tile ends, so new tiles never pop in on a clear night
                    posWS.y = lerp(posWS.y, -12.0, smoothstep(2450.0, 3000.0, length(posWS.xz - float2(0.0, _EnvCarZ))));
                }

                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.positionWS = posWS;
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.color      = IN.color;
                float reliefTile = floor((TransformObjectToWorld(float3(0.0, 0.0, 0.0)).z + 1.0) / 960.0);
                float reliefSlice = reliefTile - 5.0 * floor(reliefTile / 5.0);
                bool hasRelief = _UseRelief > 0.5 && abs(_TerrainReliefTile[(int)(reliefSlice + 0.5)] - reliefTile) < 0.5;
                OUT.relief     = float2(hasRelief ? reliefSlice : -1.0, reliefTile * 960.0);
                float loopM = frac(posWS.z / 9120.0) * 9120.0;
                float region = smoothstep(5880.0, 6120.0, loopM) - 2.0 * smoothstep(7320.0, 7560.0, loopM) + smoothstep(8760.0, 8900.0, loopM);
                OUT.biome      = half3(IN.biome.xy, region);
                OUT.fogHeight.x = ComputeFogFactor(OUT.positionCS.z) * _FogFadeFactor;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float shade = IN.color.a;
                float shadeW = 0.0;
                float gully = 0.5; // 0 in the channels, 1 on the ribs
                float roadDist = abs(IN.positionWS.x);
                if (IN.relief.x > -0.5 && roadDist > _TerrainReliefMap.x)
                {
                    float2 uv;
                    uv.x = 0.5 + 0.5 * sign(IN.positionWS.x) * log(1.0 + (roadDist - _TerrainReliefMap.x) / _TerrainReliefMap.y) / _TerrainReliefMap.z;
                    uv.y = lerp(_TerrainReliefMap.w, 1.0 - _TerrainReliefMap.w, (IN.positionWS.z - IN.relief.y) / 960.0);
                    float4 relief = SAMPLE_TEXTURE2D_ARRAY(_TerrainRelief, sampler_TerrainRelief, uv, IN.relief.x);
                    float3 reliefN;
                    reliefN.xz = relief.xy * 2.0 - 1.0;
                    reliefN.y = sqrt(saturate(1.0 - dot(reliefN.xz, reliefN.xz)));
                    float reliefW = smoothstep(_TerrainReliefMap.x, _TerrainReliefMap.x + 45.0, roadDist);
                    N = normalize(lerp(N, reliefN, reliefW));
                    shadeW = reliefW * (1.0 - IN.biome.x);
                    gully = lerp(0.5, relief.z, reliefW);
                    shade = lerp(shade, relief.w * 1.2, reliefW);
                }
                float3 absN = abs(N);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);

                // World-space procedural macro patch variation (breaks uniformity across kilometers of terrain)
                float macroNoise = TerrainValueNoise(IN.positionWS.xz * 0.014);
                float fineNoise  = TerrainValueNoise(IN.positionWS.xz * 0.16);

                // Slope-driven transition: rock/cliff faces take steep texture, gentle slopes take turf/sand.
                // Noise on the mask breaks the per-vertex gradient into ragged outcrops.
                float slopeSteep = smoothstep(0.32, 0.72, 1.0 - saturate(N.y));
                float rockMask   = saturate(IN.color.r + (macroNoise * 0.6 + fineNoise * 0.4 - 0.5) * 0.5 * saturate(IN.color.r * 4.0) * saturate((1.0 - IN.color.r) * 4.0));
                float cliffBlend = saturate(max(slopeSteep, rockMask));

                // Snow line and tree line, ragged and lower in the gullies
                float lineNoise = (macroNoise - 0.5) * 70.0 + (fineNoise - 0.5) * 14.0 + (0.5 - gully) * 80.0;
                float snow = IN.color.b * smoothstep(170.0, 320.0, IN.fogHeight.y + lineNoise);
                float canopy = IN.biome.y * (1.0 - 0.85 * slopeSteep);

                half3 albedo;
                #if defined(_BIOME_BLEND)
                    float desertW = saturate(IN.biome.x + (macroNoise - 0.5) * 0.9 * IN.biome.x * (1.0 - IN.biome.x) * 4.0);
                    half3 alpineCol = AlpineSurface(IN.positionWS, N, absN, camDist, cliffBlend, macroNoise, fineNoise, gully, snow, canopy, IN.biome.z,
                        TEXTURE2D_ARGS(_PrimaryAlbedo, sampler_PrimaryAlbedo), TEXTURE2D_ARGS(_SteepAlbedo, sampler_SteepAlbedo), _FlatScale, _SteepScale);
                    half3 desertCol = DesertSurface(IN.positionWS, N, absN, camDist, cliffBlend, slopeSteep, macroNoise, fineNoise,
                        TEXTURE2D_ARGS(_DesertFlatAlbedo, sampler_PrimaryAlbedo), TEXTURE2D_ARGS(_DesertSteepAlbedo, sampler_SteepAlbedo), _DesertFlatScale, _DesertSteepScale);
                    albedo = lerp(alpineCol, desertCol, (half)smoothstep(0.0, 1.0, desertW));
                #else
                    if (_IsDesertMode > 0.5)
                        albedo = DesertSurface(IN.positionWS, N, absN, camDist, cliffBlend, slopeSteep, macroNoise, fineNoise,
                            TEXTURE2D_ARGS(_PrimaryAlbedo, sampler_PrimaryAlbedo), TEXTURE2D_ARGS(_SteepAlbedo, sampler_SteepAlbedo), _FlatScale, _SteepScale);
                    else
                        albedo = AlpineSurface(IN.positionWS, N, absN, camDist, cliffBlend, macroNoise, fineNoise, gully, snow, canopy, IN.biome.z,
                            TEXTURE2D_ARGS(_PrimaryAlbedo, sampler_PrimaryAlbedo), TEXTURE2D_ARGS(_SteepAlbedo, sampler_SteepAlbedo), _FlatScale, _SteepScale);
                #endif
                albedo *= (half)lerp(0.84, 1.16, macroNoise);

                float3 finalN = N;
                if (camDist < 85.0)
                {
                    float nStr = (_IsDesertMode > 0.5 ? _BumpStrength * 0.70 : _BumpStrength) * (1.0 - smoothstep(45.0, 85.0, camDist));
                    float3 nFlat = N, nSteep = N;
                    if (cliffBlend < 1.0) nFlat  = SampleTriplanarNormalWS(TEXTURE2D_ARGS(_PrimaryNormal, sampler_PrimaryNormal), IN.positionWS, N, absN, _FlatScale, nStr);
                    if (cliffBlend > 0.0) nSteep = SampleTriplanarNormalWS(TEXTURE2D_ARGS(_SteepNormal, sampler_SteepNormal), IN.positionWS, N, absN, _SteepScale, nStr * 1.15);
                    finalN = normalize(lerp(nFlat, nSteep, cliffBlend));
                }
                else if (camDist < 145.0)
                {
                    // Single mid-distance buttress relief sample cuts distant mountain GPU fetch load cleanly for 72 FPS
                    float farStr = smoothstep(85.0, 115.0, camDist) * (1.0 - smoothstep(120.0, 145.0, camDist)) * lerp(0.45, 1.0, cliffBlend) * (1.0 - 0.55 * smoothstep(0.35, 0.7, IN.color.b));
                    float3 nBig = SampleTriplanarNormalWS(TEXTURE2D_ARGS(_SteepNormal, sampler_SteepNormal), IN.positionWS, N, absN, _SteepScale * 0.08, farStr);
                    finalN = normalize(nBig);
                }
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(finalN, L));
                float wrap = saturate(dot(finalN, L) * 0.52 + 0.48);
                half3 skyFill = lerp(half3(0.18, 0.22, 0.26), _EnvSkyHorizonColor.rgb * 0.48h + SampleSH(finalN) * 0.65h, 0.74h);
                // The side turned away from the sun is lit by the open sky: ledges stay lighter than walls, so its relief still reads
                skyFill *= (half)lerp(1.0, lerp(0.62, 1.22, saturate(finalN.y)) + 0.22 * dot(finalN.xz, L.xz), saturate(shadeW));
                half3 directLit = (half3)mainLight.color * (ndotl * 0.96h + wrap * 0.14h);

                float smoothVal = lerp(_SmoothFlat, _SmoothSteep, cliffBlend);
                // Specular Anti-Aliasing via screen-space normal variance to suppress sub-pixel edge flicker
                float3 dndx = ddx(finalN);
                float3 dndy = ddy(finalN);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.6);
                smoothVal *= (1.0 - nVar);
                float specPow = lerp(12.0, 54.0, smoothVal);
                float spec = pow(max(1e-4, saturate(dot(finalN, H))), specPow) * smoothVal * 0.34;

                half3 litCol = albedo * (skyFill + directLit) * shade + (half3)mainLight.color * (half)spec;

                // Nighttime moonlit alpine & desert canyon atmosphere (skip transcendental work during Day)
                float nightBoost = smoothstep(0.25, 0.90, _EnvNightFactor);
                if (nightBoost > 0.01)
                {
                    float moonRim = pow(max(1e-4, 1.0 - saturate(dot(finalN, V))), 2.6) * saturate(finalN.y * 0.6 + 0.4);
                    half3 nightMoonTint = lerp(half3(0.30, 0.44, 0.66), half3(0.38, 0.34, 0.48), (half)_IsDesertMode);
                    litCol *= lerp(1.0h, 0.68h, (half)nightBoost);
                    // Scaled by the surface colour: a flat add made grass and rock look snow-covered at grazing angles
                    litCol += nightMoonTint * (albedo * 1.5h + 0.03h) * (half)(moonRim * nightBoost * 0.6);

                    // Subtle highway verge streetlight spill onto nearest low shoulders
                    float nearRoad = (1.0 - smoothstep(13.0, 25.0, abs(IN.positionWS.x))) * (1.0 - smoothstep(2.5, 8.0, IN.positionWS.y));
                    float poolCycle = 0.5 + 0.5 * cos((IN.positionWS.z - 20.0) * (6.2831853 / 40.0));
                    float pool = pow(max(1e-4, poolCycle), 2.6) * nearRoad * nightBoost;
                    half3 lampCol = lerp(half3(0.66, 0.82, 0.95), half3(1.0, 0.72, 0.42), step(0.0, sin(IN.positionWS.z * 0.0523599)));
                    litCol += albedo * lampCol * (half)(pool * 0.70); // light on the ground, not paint: a flat add looked like water
                }

                litCol = MixFog(litCol, IN.fogHeight.x);
                return half4(litCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
