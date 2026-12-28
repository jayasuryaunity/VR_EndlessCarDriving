Shader "EndlessCarDriving/URP_CityRealDayNight"
{
    Properties
    {
        _CityTexArray ("City Albedo Texture Array", 2DArray) = "" {}
        _CityNormArray ("City Normal Texture Array", 2DArray) = "" {}
        _CityMaskArray ("City Night/Glass Mask Array (R:Win,G:Smooth,B:Temp,A:Sign)", 2DArray) = "" {}
        _InteriorAtlas ("Interior Mapping Room Atlas (4x4)", 2D) = "white" {}
        _SignAtlas ("Shop Sign Atlas (4x4)", 2D) = "grey" {}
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

            // Street level of every building keeps its real height; only the floors above it are stretched.
            // Must match CityBlockBuilder.GroundFloor.
            #define GROUND_FLOOR 5.2

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv0        : TEXCOORD0; // facades: 1 unit = 4 bays x 4 floors. Surfaces 8+: see DetailSurface
                float2 uv1        : TEXCOORD1; // x = surface (0-7 facade texture, 8+ street-level surface), y = building seed
                float2 uv2        : TEXCOORD2; // x = heightNorm (0..1), y = tierFlag, or the room number on shop glass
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
            TEXTURE2D(_SignAtlas); SAMPLER(sampler_SignAtlas);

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
            float _VRRenderMipBoost;
            float _VRIsMirrorPass;

            float RealCityHash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            // Ray-box room behind a pane. f = position across the room front (0..1), dir = view ray in metres (z < 0 goes in),
            // halfSize = half width, half height and full depth in metres. Returns the room photo with true parallax; w = depth 0..1.
            half4 RoomBox(float2 f, float3 dir, float3 halfSize, float roomIndex, float mirror, float lod)
            {
                float3 d = dir / halfSize;
                d = abs(d) > 1e-4 ? d : (d >= 0.0 ? 1e-4 : -1e-4);
                d.z = min(d.z, -1e-3);
                float3 p = float3(f * 2.0 - 1.0, 0.0);
                float3 inv = 1.0 / d;
                float t = min(min((sign(d.x) - p.x) * inv.x, (sign(d.y) - p.y) * inv.y), -inv.z);
                float3 hit = p + d * t;
                float depth = saturate(-hit.z);

                // The photos are one-point perspective with the back wall at half size
                float2 uv = hit.xy / (1.0 + depth) * 0.5 + 0.5;
                uv.x = mirror > 0.5 ? 1.0 - uv.x : uv.x;
                float2 cell = float2(fmod(roomIndex, 4.0), floor(roomIndex * 0.25));
                half3 c = SAMPLE_TEXTURE2D_LOD(_InteriorAtlas, sampler_InteriorAtlas, (cell + clamp(uv, 0.015, 0.985)) * 0.25, lod).rgb;
                return half4(c, depth);
            }

            // Room photo resolution level from how fast the room coordinate moves across the screen
            float RoomLod(float2 roomCoord)
            {
                float2 dx = ddx(roomCoord), dy = ddy(roomCoord);
                return max(0.0, 0.5 * log2(max(1e-8, max(dot(dx, dx), dot(dy, dy)))) + 7.9);
            }

            // What the glass mirrors: smooth horizon skyline ribbon without step jumps so glass never blinks in VR
            half3 GlassReflection(float3 R)
            {
                half3 sky = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 0.85 + 0.12));
                float az = atan2(R.x, R.z) * 5.0;
                float azCell = floor(az);
                float h0 = RealCityHash21(float2(azCell, 3.7));
                float h1 = RealCityHash21(float2(azCell + 1.0, 3.7));
                float block = lerp(h0, h1, smoothstep(0.15, 0.85, frac(az)));
                float roof = 0.05 + 0.28 * block;
                float inBuilding = 1.0 - smoothstep(roof - 0.06, roof + 0.06, R.y);
                half3 opposite = _EnvSkyHorizonColor.rgb * (half)(0.30 + 0.14 * block);
                return lerp(sky, opposite, (half)(inBuilding * 0.82));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float4x4 m = GetObjectToWorldMatrix();
                float stretch = max(0.01, length(float3(m._m01, m._m11, m._m21)));
                float3 posOS = IN.positionOS.xyz;
                float metres = posOS.y <= GROUND_FLOOR ? posOS.y : GROUND_FLOOR + (posOS.y - GROUND_FLOOR) * stretch;
                posOS.y = metres / stretch;

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                // Every copy of a building gets its own rooms, lights and shade
                float copyRnd = RealCityHash21(floor(float2(m._m03, m._m23) * 0.5) * 0.0173 + 0.31);
                bool facade = IN.uv1.x < 7.5;

                OUT.positionCS  = posInputs.positionCS;
                OUT.positionWS  = posInputs.positionWS;
                OUT.normalWS    = normInputs.normalWS;
                OUT.tangentWS   = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                // Taller copies get more floors, not taller windows
                OUT.uv0         = float2(IN.uv0.x, IN.uv0.y * (facade && abs(IN.normalOS.y) < 0.5 ? stretch : 1.0));
                OUT.uv1         = float2(IN.uv1.x, IN.uv1.y + floor(copyRnd * 251.0) / 256.0);
                OUT.uv2         = IN.uv2;
                OUT.color       = IN.color;
                if (IN.uv1.x < 9.5)
                    OUT.color.rgb *= lerp(half3(0.84, 0.86, 0.90), half3(1.08, 1.04, 0.97), (half)frac(copyRnd * 13.1));
                OUT.fogFactor   = ComputeFogFactor(posInputs.positionCS.z) * _FogFadeFactor;
                return OUT;
            }

            // Street-level surfaces: 8 painted metal/solid (uv0.x = smoothness), 9 stone cladding (uv0 in metres),
            // 10 shop glass (uv0 0..1 over the pane), 11 lit sign (uv0 = atlas), 12 roof gravel, 13 lit soffit
            half3 DetailSurface(int kind, Varyings IN, float3 N, float3 tW, float3 bW, float3 V, Light sun, float3 L, float camDist, float bSeed, float night)
            {
                half3 albedo = IN.color.rgb;
                float smoothness = 0.18;
                half3 emissive = 0.0h;

                if (kind == 8)
                {
                    smoothness = IN.uv0.x;
                }
                else if (kind == 9)
                {
                    // Coursed stone slabs with thin joints
                    float2 slab = IN.uv0 / float2(1.30, 0.65);
                    slab.x += 0.5 * fmod(abs(floor(slab.y)), 2.0);
                    float2 id = floor(slab), f = frac(slab);
                    float2 fw = max(fwidth(IN.uv0 / float2(1.30, 0.65)), 1e-4);
                    float2 joint = smoothstep(0.0, 1.0, min(f, 1.0 - f) / (float2(0.008, 0.016) + fw));
                    float fade = saturate(1.5 - 3.0 * max(fw.x, fw.y)) * (1.0 - _VRIsMirrorPass);
                    float nearToneFade = saturate(1.0 - camDist / 22.0) * (1.0 - _VRIsMirrorPass);
                    float grain = RealCityHash21(floor(IN.uv0 * 24.0));
                    float tone = 0.90 + 0.16 * RealCityHash21(id + 0.37) + 0.04 * (grain - 0.5) * nearToneFade;
                    albedo *= (half)(tone * lerp(1.0, lerp(0.58, 1.0, joint.x * joint.y), fade));
                    smoothness = 0.30;
                }
                else if (kind == 12)
                {
                    albedo *= (half)lerp(0.95, 0.86 + 0.22 * RealCityHash21(fmod(abs(floor(IN.positionWS.xz * 2.0)), 311.0) + 0.21), saturate(1.0 - camDist / 45.0) * (1.0 - _VRIsMirrorPass));
                    smoothness = 0.05;
                }

                if (kind == 10)
                {
                    float room = IN.uv2.y;
                    float rnd = RealCityHash21(float2(fmod(room * 3.0 + bSeed, 127.0), 5.3));
                    float pick = floor(rnd * 6.0);
                    // Lobby for entrances, otherwise the shop-like photos of the atlas
                    float index = room > 50.0 ? 0.0 : (pick < 1.0 ? 5.0 : pick < 2.0 ? 3.0 : pick < 3.0 ? 6.0 : pick < 4.0 ? 2.0 : pick < 5.0 ? 11.0 : 0.0);
                    float3 dir = float3(dot(-V, tW), dot(-V, bW), dot(-V, N));
                    half4 r = RoomBox(IN.uv0, dir, float3(2.0, 1.55, 6.5), index, step(0.5, frac(rnd * 11.0)), RoomLod(IN.uv0));
                    half light = (half)(lerp(0.46, 1.25, night) * lerp(1.0, 0.66, r.w));
                    float3 R = reflect(-V, N);
                    float fresnel = lerp(0.15, 0.07, night) + 0.80 * pow(max(1e-4, 1.0 - saturate(dot(N, V))), 4.0);
                    return r.rgb * light * (half)(1.0 - fresnel) + GlassReflection(R) * (half)(fresnel * _GlassReflect);
                }
                if (kind == 11)
                {
                    albedo = SAMPLE_TEXTURE2D(_SignAtlas, sampler_SignAtlas, IN.uv0).rgb;
                    emissive = albedo * (half)(night * 1.15);
                    smoothness = 0.35;
                }
                if (kind == 13)
                    emissive = _WarmWindowColor.rgb * (half)(night * 1.5) + 0.05h;

                float ndotl = saturate(dot(N, L));
                half3 sky = lerp(half3(0.22, 0.25, 0.30), _EnvSkyHorizonColor.rgb * 0.42h + SampleSH(N) * 0.68h, 0.74h);
                sky = lerp(sky, dot(sky, half3(0.3, 0.5, 0.2)), 0.35h); // light bounced off pale pavements
                half3 lit = albedo * (sky + (half3)sun.color * (half)(ndotl * 0.96)) * IN.color.a;
                float3 dNdx = ddx(N), dNdy = ddy(N);
                float dVar = saturate((dot(dNdx, dNdx) + dot(dNdy, dNdy)) * 1.15);
                float dSmooth = smoothness * (1.0 - dVar * 0.85);
                float3 H = normalize(L + V);
                lit += (half3)sun.color * (half)(pow(max(1e-4, saturate(dot(N, H))), lerp(10.0, 70.0, dSmooth)) * dSmooth * dSmooth * 0.7 * (1.0 - dVar * 0.65));
                float fres = pow(max(1e-4, 1.0 - saturate(dot(N, V))), 4.0) * dSmooth;
                lit += _EnvSkyHorizonColor.rgb * (half)(fres * 0.35);
                lit *= (half)lerp(1.0, 0.42, night);

                // Warm spill from the shop windows and lamps after dark
                float wash = exp(-max(0.0, IN.positionWS.y) * 0.30) * night * _StreetWashPower * step(abs(N.y), 0.9);
                return lit + albedo * _WarmWindowColor.rgb * (half)wash + emissive;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                int sliceIdx    = max(0, (int)round(IN.uv1.x));
                // Snap building seed strictly to an exact integer so barycentric interpolation NEVER causes pixel hash noise!
                float bSeed     = round(IN.uv1.y * 256.0);
                float hNorm     = saturate(IN.uv2.x);
                float tierFlag  = IN.uv2.y;

                float camDist     = length(IN.positionWS - _WorldSpaceCameraPos);
                float nightGlowEnv = smoothstep(0.36, 0.92, _EnvNightFactor);
                float mipBias = lerp(0.28, 0.85, saturate(camDist / 160.0)) + _VRRenderMipBoost;

                int texSlice = min(sliceIdx, 7);
                half3 albedo = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityTexArray, sampler_CityTexArray, IN.uv0, texSlice, mipBias).rgb * IN.color.rgb;
                half4 nSample = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityNormArray, sampler_CityNormArray, IN.uv0, texSlice, mipBias + 0.15);
                half4 mask   = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityMaskArray, sampler_CityMaskArray, IN.uv0, texSlice, mipBias);

                float3 tLen2 = float3(dot(IN.tangentWS, IN.tangentWS), dot(IN.bitangentWS, IN.bitangentWS), dot(IN.normalWS, IN.normalWS));
                float3 geomN = tLen2.z > 1e-6 ? IN.normalWS * rsqrt(tLen2.z) : float3(0.0, 1.0, 0.0);
                float3 tW = tLen2.x > 1e-6 ? IN.tangentWS * rsqrt(tLen2.x) : float3(1.0, 0.0, 0.0);
                float3 bW = tLen2.y > 1e-6 ? IN.bitangentWS * rsqrt(tLen2.y) : cross(geomN, tW);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);

                if (sliceIdx >= 8)
                {
                    half3 detail = DetailSurface(sliceIdx, IN, geomN, tW, bW, V, mainLight, L, camDist, bSeed, nightGlowEnv);
                    return half4(MixFog(detail, IN.fogFactor), 1.0);
                }

                float winMask    = mask.r;
                float smoothness = mask.g;
                float signGlow   = mask.a;

                // Fade building normal-map bump cleanly with pixel footprint & distance so bricks/mullions never sparkle
                float2 uvFoot = max(fwidth(IN.uv0), 1e-4);
                float bumpFade = saturate(1.15 - max(uvFoot.x, uvFoot.y) * 28.0) * (1.0 - smoothstep(25.0, 95.0, camDist)) * (1.0 - _VRIsMirrorPass);
                float3 tN = nSample.xyz * 2.0 - 1.0;
                tN.xy *= (_BumpScale * bumpFade);
                tN = normalize(float3(tN.xy, max(0.05, tN.z)));
                float3 N = normalize(tN.x * tW + tN.y * bW + tN.z * geomN);
                float3 H = normalize(L + V);

                float distLod     = smoothstep(280.0, 980.0, camDist);
                float nightBoost  = smoothstep(0.24, 0.88, _EnvNightFactor);
                float isSideWall  = 1.0 - smoothstep(0.55, 0.88, abs(geomN.y));

                // One room is two window bays wide (5.2 m) and one floor (3.4 m) high
                float2 bayCoord  = IN.uv0 * 4.0;
                float2 bayFrac   = frac(bayCoord);
                float2 roomCoord = float2(IN.uv0.x * 2.0, IN.uv0.y * 4.0);
                float2 roomCell  = floor(roomCoord + 1e-4);
                float2 roomFrac  = frac(roomCoord);

                float2 hCell1 = fmod(abs(roomCell) + float2(bSeed, floor(roomCell.y * 0.5)), 127.0);
                float2 hCell2 = fmod(abs(float2(floor(roomCell.x * 0.5), roomCell.y)) + float2(bSeed * 2.0, bSeed), 127.0);
                float2 hFloor = float2(fmod(bSeed, 127.0), fmod(abs(roomCell.y), 127.0));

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

                // Distance-faded pane wobble & strong derivative variance clamp prevents distant window sparkle in VR
                float2 paneRnd = float2(RealCityHash21(fmod(abs(floor(bayCoord)), 127.0) + 0.17), RealCityHash21(fmod(abs(floor(bayCoord)), 127.0) + 7.31)) - 0.5;
                float paneWobbleFade = 1.0 - smoothstep(35.0, 110.0, camDist);
                float3 glassN = normalize(geomN + (tW * paneRnd.x + bW * paneRnd.y) * (0.045 * glassPaneMask * paneWobbleFade) + (N - geomN) * (1.0 - glassPaneMask));
                float3 gDdx = ddx(glassN), gDdy = ddy(glassN);
                float glassVar = saturate((dot(gDdx, gDdx) + dot(gDdy, gDdy)) * 1.35);
                float fresnel = pow(max(1e-4, 1.0 - saturate(dot(glassN, V))), 4.0) * (1.0 - glassVar * 0.65);
                half3 skyRefl = GlassReflection(reflect(-V, glassN));
                float aaSmooth = smoothness * (1.0 - glassVar * 0.90);
                float specPow = lerp(14.0, 96.0, aaSmooth);
                float sunSpec = pow(max(1e-4, saturate(dot(N, H))), specPow) * lerp(0.04, 0.78, aaSmooth * aaSmooth) * (1.0 - glassVar * 0.72);
                float glassWeight = saturate((smoothness - 0.35) * 1.55) * isSideWall;

                half3 surfaceCol = litBase
                    + skyRefl * (half)((0.16 + 0.80 * fresnel) * _GlassReflect * glassWeight * (1.0 - distLod * 0.50))
                    + (half3)mainLight.color * (half)(sunSpec * glassWeight);

                // Night obsidian darkening: turns concrete & unlit glass deep charcoal-obsidian like downtown midnight
                float silhouetteScale = lerp(1.0, lerp(0.14, 0.08, step(0.85, tierFlag)), nightBoost);
                surfaceCol *= (half)silhouetteScale;

                // Analytical pixel-footprint window slot AA stops vertical & horizontal building mullions from aliasing into moire
                float2 bayPx = max(fwidth(bayCoord) * (1.0 + _VRIsMirrorPass), 0.012);
                float slotMaskX = smoothstep(0.08 - bayPx.x, 0.15 + bayPx.x, bayFrac.x) * (1.0 - smoothstep(0.85 - bayPx.x, 0.92 + bayPx.x, bayFrac.x));
                float slotMaskY = smoothstep(0.15 - bayPx.y, 0.22 + bayPx.y, bayFrac.y) * (1.0 - smoothstep(0.78 - bayPx.y, 0.85 + bayPx.y, bayFrac.y));
                float slotDensity = saturate(1.25 - max(bayPx.x, bayPx.y) * 1.45);
                float analyticalPane = lerp(0.55, slotMaskX * slotMaskY, slotDensity);
                float cleanPane = lerp(smoothstep(0.24, 0.52, winMask), analyticalPane * smoothstep(0.08, 0.32, winMask), saturate(distLod * 1.4 + _VRIsMirrorPass));
                float verticalRoomGlow = lerp(0.72, 1.12, roomFrac.y);

                float occ = saturate(_WindowFill * (0.74 + 0.52 * floorBand));
                float roomRoll = cellRnd * 0.65 + suiteRnd * 0.35;
                float isLitRoom = smoothstep(1.0 - occ - 0.04, 1.0 - occ + 0.04, roomRoll) * cleanPane * isSideWall;

                half3 roomTint = half3(1.0, 0.96, 0.88);
                float farBoost = lerp(1.0, 0.86, distLod);

                // Rooms behind the glass (rendered within 90m on eye cameras only; saves GPU and eliminates mirror shimmer)
                half3 windowEmissive = roomTint * (half)(isLitRoom * verticalRoomGlow * lerp(0.78, 1.24, cellRnd) * nightGlowEnv * _EmissivePower * farBoost);
                if (_VRIsMirrorPass < 0.5 && camDist < 90.0 && cleanPane > 0.06 && isSideWall > 0.25 && slotDensity > 0.15)
                {
                    float roomLod = RoomLod(roomCoord);
                    float3 dir = float3(dot(-V, tW), dot(-V, bW), dot(-V, geomN));
                    float index = floor(frac(cellRnd * 13.73 + suiteRnd * 7.19 + floorBand * 3.31) * 16.0);
                    half4 r = RoomBox(roomFrac, dir, float3(2.6, 1.7, lerp(4.5, 7.5, suiteRnd)), index, step(0.5, frac(suiteRnd * 5.7)), roomLod);
                    half3 room = r.rgb * lerp(half3(1.07, 0.96, 0.84), half3(0.88, 0.96, 1.06), (half)frac(cellRnd * 9.17));
                    // By day a room is far darker than the street outside; daylight only reaches its front
                    float daylight = lerp(0.42, 0.17, r.w) * lerp(1.0, 0.28, nightGlowEnv);
                    float lamps = smoothstep(1.0 - occ - 0.04, 1.0 - occ + 0.04, roomRoll) * lerp(0.13, _EmissivePower * 1.05, nightGlowEnv);
                    room *= (half)(daylight + lamps);

                    // Curtains in flats and lofts, roller blinds in offices, hanging just behind the glass
                    float2 behind = roomFrac + dir.xy / max(0.05, -dir.z) * float2(0.03, 0.045);
                    float home = (sliceIdx == 4 || sliceIdx == 5) ? 1.0 : 0.0;
                    float drape = home * lerp(0.06, 0.34, frac(cellRnd * 6.1)) * step(0.22, frac(suiteRnd * 3.9));
                    float edge = min(behind.x, 1.0 - behind.x);
                    float curtain = (1.0 - smoothstep(drape - 0.015, drape + 0.015, edge)) * step(0.001, drape);
                    float blindRnd = frac(cellRnd * 5.31 + floor(bayCoord.x) * 0.37);
                    float blind = (1.0 - home) * step(0.70, blindRnd) * smoothstep(-0.015, 0.015, behind.y - lerp(0.40, 0.75, frac(blindRnd * 17.0)));
                    float folds = 0.86 + 0.14 * sin(behind.x * 130.0) * saturate(1.0 - camDist / 45.0);
                    half3 cloth = lerp(half3(0.74, 0.70, 0.63), half3(0.50, 0.53, 0.58), (half)frac(cellRnd * 3.3)) * (half)folds;
                    half clothLight = (half)(lerp(0.46, 0.10, nightGlowEnv) + lamps * 0.45);
                    room = lerp(room, cloth * clothLight, (half)max(curtain, blind * 0.92));

                    float reflectance = saturate((lerp(0.17, 0.10, nightGlowEnv) + 0.80 * fresnel) * _GlassReflect);
                    half3 glassCol = room * half3(0.93, 0.97, 0.96) * (half)(1.0 - reflectance) + skyRefl * (half)reflectance
                                   + (half3)mainLight.color * (half)(sunSpec * glassWeight * 0.8);
                    float interiorBlend = cleanPane * isSideWall * (1.0 - smoothstep(55.0, 90.0, camDist)) * slotDensity;
                    surfaceCol = lerp(surfaceCol, glassCol, (half)interiorBlend);
                    windowEmissive *= (half)(1.0 - interiorBlend);
                }

                // Clean Ground-Floor Storefront Marquee Fascia (subtle architectural accent)
                float isPodium = (1.0 - smoothstep(0.08, 0.16, hNorm)) * (1.0 - step(0.85, tierFlag));
                half3 signTint = lerp(half3(0.24, 0.82, 0.98), albedo * 1.35h, 0.45h);
                half3 signEmissive = signTint * (half)(signGlow * isPodium * isSideWall * nightGlowEnv * _EmissivePower * 0.65);

                // Street-level warm light climbing the lowest floors
                float streetH = exp(-max(0.0, IN.positionWS.y) * 0.13) * isSideWall * (1.0 - step(0.85, tierFlag));
                half3 streetWash = half3(0.98, 0.62, 0.28) * (half)(streetH * nightBoost * _StreetWashPower * 0.45 * (1.0 - glassWeight));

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
