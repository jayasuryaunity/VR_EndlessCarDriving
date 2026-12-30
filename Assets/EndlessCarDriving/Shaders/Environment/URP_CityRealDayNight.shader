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
        _WindowFill ("Night Window Occupancy (0.36 lights about one in five)", Range(0.1, 0.95)) = 0.36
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

                // The photos are one-point perspective with the back wall at half size; mip-aware edge padding stops adjacent atlas rooms bleeding in VR
                float2 uv = hit.xy / (1.0 + depth) * 0.5 + 0.5;
                uv.x = mirror > 0.5 ? 1.0 - uv.x : uv.x;
                float2 cell = float2(fmod(roomIndex, 4.0), floor(roomIndex * 0.25));
                float safeLod = clamp(lod, 0.0, 6.0);
                float edgePad = clamp(0.02 + 0.012 * exp2(min(safeLod, 3.0) - 1.0), 0.02, 0.14);
                half3 c = SAMPLE_TEXTURE2D_LOD(_InteriorAtlas, sampler_InteriorAtlas, (cell + clamp(uv, edgePad, 1.0 - edgePad)) * 0.25, safeLod).rgb;
                return half4(c, depth);
            }

            // Room photo resolution level from how fast the room coordinate moves across the screen
            float RoomLod(float2 roomCoord)
            {
                float2 dx = ddx(roomCoord), dy = ddy(roomCoord);
                return max(0.0, 0.5 * log2(max(1e-8, max(dot(dx, dx), dot(dy, dy)))) + 7.9);
            }

            // What the glass mirrors: smooth horizon skyline ribbon widened by reflection footprint so glass never shimmers in VR
            half3 GlassReflection(float3 R, float derivBlur)
            {
                half3 sky = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 0.85 + 0.12));
                float az = atan2(R.x, R.z) * 5.0;
                float azCell = floor(az);
                float h0 = RealCityHash21(float2(azCell, 3.7));
                float h1 = RealCityHash21(float2(azCell + 1.0, 3.7));
                float block = lerp(h0, h1, smoothstep(0.15, 0.85, frac(az)));
                float roof = 0.05 + 0.28 * block;
                float reflBand = clamp(0.06 + derivBlur * 2.5, 0.06, 0.28);
                float inBuilding = 1.0 - smoothstep(roof - reflBand, roof + reflBand, R.y);
                half3 opposite = _EnvSkyHorizonColor.rgb * (half)(0.30 + 0.14 * block);
                return lerp(sky, opposite, (half)(inBuilding * 0.82 * (1.0 - saturate(derivBlur * 3.5) * 0.45)));
            }

            // Glass opening of one bay, as xMin, yMin, xMax, yMax. Must match HorizonCity1Builder.SynthesizeSlice.
            float4 PaneRect(int slice)
            {
                return slice == 2 ? float4(0.16, 0.18, 0.84, 0.82)
                     : slice == 4 ? float4(0.16, 0.20, 0.84, 0.78)
                     : slice == 5 ? float4(0.18, 0.20, 0.82, 0.82)
                                  : float4(0.08, 0.16, 0.92, 0.84);
            }

            // Lamp light of one room: rgb = colour, a = strength, 0 when nobody is in.
            // Flats light up here and there in lamp yellow; offices keep whole floors on in whiter light.
            half4 RoomLamp(float home, float cellRnd, float suiteRnd, float floorRnd, float bldRnd)
            {
                float fill = _WindowFill / 0.36;
                float litFloor = step(0.84, floorRnd);
                float occ = home > 0.5 ? lerp(0.17, 0.36, bldRnd) : lerp(lerp(0.05, 0.13, bldRnd), 0.80, litFloor);
                float roll = home > 0.5 ? cellRnd : lerp(suiteRnd, cellRnd, 0.35);
                float on = step(roll, saturate(occ * fill));

                float pick = frac(cellRnd * 37.31 + suiteRnd * 3.17);
                half3 flatLamp = pick < 0.62 ? _WarmWindowColor.rgb * half3(1.0, 0.86, 0.80)
                           : pick < 0.93 ? lerp(_WarmWindowColor.rgb, half3(1.0, 0.86, 0.68), 0.6h)
                                         : _CoolWindowColor.rgb * half3(0.62, 0.66, 1.0);
                float isTv = home * step(0.93, pick);
                half3 office = lerp(half3(1.0, 0.70, 0.42), half3(1.0, 0.89, 0.73), (half)frac(floorRnd * 17.3 + bldRnd * 5.1));

                float dim = frac(cellRnd * 91.7 + floorRnd * 7.7);
                float power = home > 0.5 ? lerp(0.40, 1.0, dim * dim) * lerp(1.0, 0.45, isTv) : lerp(0.60, 0.95, dim);
                return half4(home > 0.5 ? flatLamp : office, (half)(on * power));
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

                float rawShopLod = RoomLod(IN.uv0);
                float shopFw = max(max(fwidth(IN.uv0.x), fwidth(IN.uv0.y)), 1e-4);
                float3 R = reflect(-V, N);
                float rDeriv = length(fwidth(R));
                float3 dNdx = ddx(N), dNdy = ddy(N);
                float3 vDdx = ddx(V), vDdy = ddy(V);
                float surfVar = dot(dNdx, dNdx) + dot(dNdy, dNdy);

                half3 shopCol = 0.0h;
                if (kind == 10)
                {
                    float room = IN.uv2.y;
                    float rnd = RealCityHash21(float2(fmod(room * 3.0 + bSeed, 127.0), 5.3));
                    float pick = floor(rnd * 6.0);
                    // Lobby for entrances, otherwise the shop-like photos of the atlas
                    float index = room > 50.0 ? 0.0 : (pick < 1.0 ? 5.0 : pick < 2.0 ? 3.0 : pick < 3.0 ? 6.0 : pick < 4.0 ? 2.0 : pick < 5.0 ? 11.0 : 0.0);
                    float3 dir = float3(dot(-V, tW), dot(-V, bW), dot(-V, N));
                    float shopDistT = saturate((camDist - 10.0) / 70.0);
                    float shopLod = rawShopLod + lerp(0.42, 1.45, shopDistT) + _VRRenderMipBoost * 1.15;
                    half4 r = RoomBox(IN.uv0, dir, float3(2.0, 1.55, 6.5), index, step(0.5, frac(rnd * 11.0)), shopLod);
                    half light = (half)(lerp(0.46, 1.20, night) * lerp(1.0, 0.66, r.w));
                    float shopVar = saturate((surfVar + (dot(vDdx, vDdx) + dot(vDdy, vDdy)) * 0.45) * 1.65);
                    float shopEdge = smoothstep(0.0, clamp(shopFw * 1.5 + 0.015, 0.015, 0.08), min(min(IN.uv0.x, 1.0 - IN.uv0.x), min(IN.uv0.y, 1.0 - IN.uv0.y)));
                    float fresnel = (lerp(0.15, 0.07, night) + 0.72 * pow(max(1e-4, 1.0 - saturate(dot(N, V))), 4.0))
                                  * (1.0 - shopVar * 0.75) * (1.0 - shopDistT * 0.48) * lerp(0.40, 1.0, shopEdge);
                    half3 skyRefl = GlassReflection(R, rDeriv);
                    shopCol = r.rgb * light * (half)(1.0 - fresnel) + skyRefl * (half)(fresnel * _GlassReflect);
                    half3 mirrorShopCol = lerp(_EnvSkyHorizonColor.rgb * 0.28h, skyRefl, (half)saturate(fresnel * _GlassReflect + 0.25));
                    shopCol = lerp(shopCol, mirrorShopCol, (half)(_VRIsMirrorPass * 0.85));
                    shopCol /= (1.0h + max(shopCol.r, max(shopCol.g, shopCol.b)) * 0.16h);
                }
                else
                {
                    if (kind == 11)
                    {
                        albedo = SAMPLE_TEXTURE2D_BIAS(_SignAtlas, sampler_SignAtlas, IN.uv0, 0.25 + _VRRenderMipBoost).rgb;
                        emissive = albedo * (half)(night * 1.15);
                        smoothness = 0.35;
                    }
                    if (kind == 13)
                        emissive = _WarmWindowColor.rgb * (half)(night * 1.5) + 0.05h;

                    float ndotl = saturate(dot(N, L));
                    half3 sky = lerp(half3(0.22, 0.25, 0.30), _EnvSkyHorizonColor.rgb * 0.42h + SampleSH(N) * 0.68h, 0.74h);
                    sky = lerp(sky, dot(sky, half3(0.3, 0.5, 0.2)), 0.35h); // light bounced off pale pavements
                    half3 lit = albedo * (sky + (half3)sun.color * (half)(ndotl * 0.96)) * IN.color.a;
                    float dVar = saturate(surfVar * 1.15);
                    float dSmooth = smoothness * (1.0 - dVar * 0.85);
                    float3 H = normalize(L + V);
                    lit += (half3)sun.color * (half)(pow(max(1e-4, saturate(dot(N, H))), lerp(10.0, 70.0, dSmooth)) * dSmooth * dSmooth * 0.7 * (1.0 - dVar * 0.65));
                    float fres = pow(max(1e-4, 1.0 - saturate(dot(N, V))), 4.0) * dSmooth;
                    lit += _EnvSkyHorizonColor.rgb * (half)(fres * 0.35);
                    lit *= (half)lerp(1.0, 0.42, night);

                    // Warm spill from the shop windows and lamps after dark
                    float wash = exp(-max(0.0, IN.positionWS.y) * 0.30) * night * _StreetWashPower * step(abs(N.y), 0.9);
                    shopCol = lit + albedo * _WarmWindowColor.rgb * (half)wash + emissive;
                }
                return shopCol;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                int sliceIdx    = max(0, (int)round(IN.uv1.x));
                // Snap building seed strictly to an exact integer so barycentric interpolation NEVER causes pixel hash noise!
                float bSeed     = round(IN.uv1.y * 256.0);
                float hNorm     = saturate(IN.uv2.x);
                float tierFlag  = IN.uv2.y;

                float camDist      = length(IN.positionWS - _WorldSpaceCameraPos);
                float nightGlowEnv = smoothstep(0.36, 0.92, _EnvNightFactor);
                // Keep facade albedo/normal filtered smoothly, while keeping window mask sharp at 90-degree corners
                float glassDistT   = saturate((camDist - 10.0) / 70.0);
                float mipBias      = lerp(0.28, 0.95, glassDistT) + _VRRenderMipBoost;
                float maskBias     = lerp(0.0, 0.36, glassDistT) + _VRRenderMipBoost * 0.50;

                int texSlice = min(sliceIdx, 7);
                half3 albedo = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityTexArray, sampler_CityTexArray, IN.uv0, texSlice, mipBias).rgb * IN.color.rgb;
                half4 nSample = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityNormArray, sampler_CityNormArray, IN.uv0, texSlice, mipBias + 0.15);
                half4 mask   = SAMPLE_TEXTURE2D_ARRAY_BIAS(_CityMaskArray, sampler_CityMaskArray, IN.uv0, texSlice, maskBias);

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

                // Fade normal-map bump cleanly with pixel footprint & suppress heavy shadow grooves around smooth window borders/frames
                float2 uvFoot = max(fwidth(IN.uv0), 1e-4);
                float rimBumpDamp = 1.0 - max(smoothstep(0.05, 0.45, winMask), smoothstep(0.24, 0.38, smoothness)) * 0.85;
                float bumpFade = saturate(1.15 - max(uvFoot.x, uvFoot.y) * 28.0) * (1.0 - smoothstep(20.0, 80.0, camDist)) * (1.0 - _VRIsMirrorPass) * rimBumpDamp;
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

                // Taken here because screen derivatives are undefined inside a branch
                float roomLod = RoomLod(roomCoord) + lerp(0.42, 1.0, glassDistT);

                // Tight 1-px screen-space AA keeps 90-degree rectangular window corners crisp & eliminates dark rim gaps between frame & glass
                float winFw = clamp(fwidth(winMask) * 0.80 + glassDistT * 0.025, 0.01, 0.11);
                float glassPaneMask = smoothstep(0.50 - winFw, 0.50 + winFw, winMask) * isSideWall;
                // Window frames on stone and brick facades: bronze-brown metal, neither black nor paler than the glass
                float isDarkStoneTrim = (1.0 - glassPaneMask) * smoothstep(0.28, 0.42, smoothness) * isSideWall * (sliceIdx == 2 || sliceIdx == 4 || sliceIdx == 5 ? 1.0 : 0.0);
                albedo = lerp(albedo, half3(0.21, 0.185, 0.16), (half)(isDarkStoneTrim * 0.90));
                albedo = lerp(albedo, half3(0.26, 0.28, 0.31), (half)(glassPaneMask * 0.96));

                // Day & Sunset directional + sky hemisphere PBR shading with beveled facade normals
                float ndotl = saturate(dot(N, L));
                half3 skyHemi   = lerp(half3(0.22, 0.25, 0.30), _EnvSkyHorizonColor.rgb * 0.42h + SampleSH(N) * 0.68h, 0.74h);
                half3 directLit = (half3)mainLight.color * (ndotl * 0.96h);
                half3 litBase   = albedo * (skyHemi + directLit) * IN.color.a;

                // Macro normal smoothing (foliage crown-blend equivalent for glass): fades pane tilt cleanly before mullions & clamps derivative Specular AA
                float2 paneRnd = float2(RealCityHash21(fmod(abs(floor(bayCoord)), 127.0) + 0.17), RealCityHash21(fmod(abs(floor(bayCoord)), 127.0) + 7.31)) - 0.5;
                float paneInner = smoothstep(0.0, 0.22, min(bayFrac.x, 1.0 - bayFrac.x)) * smoothstep(0.0, 0.22, min(bayFrac.y, 1.0 - bayFrac.y));
                float paneWobbleFade = (1.0 - smoothstep(18.0, 62.0, camDist)) * (1.0 - _VRIsMirrorPass) * paneInner;
                float3 glassMacroN = normalize(geomN + (tW * paneRnd.x + bW * paneRnd.y) * (0.032 * glassPaneMask * paneWobbleFade));
                float3 glassN = normalize(lerp(N, glassMacroN, saturate(glassPaneMask * lerp(0.80, 0.98, glassDistT))));
                float3 gDdx = ddx(glassN), gDdy = ddy(glassN);
                float3 vDdx = ddx(V), vDdy = ddy(V);
                float glassVar = saturate((dot(gDdx, gDdx) + dot(gDdy, gDdy) + (dot(vDdx, vDdx) + dot(vDdy, vDdy)) * 0.45) * 1.65);
                float fresnel = pow(max(1e-4, 1.0 - saturate(dot(glassN, V))), 4.0) * (1.0 - glassVar * 0.78) * (1.0 - glassDistT * 0.45);
                float3 reflR = reflect(-V, glassN);
                half3 skyRefl = GlassReflection(reflR, length(fwidth(reflR)));
                float aaSmooth = smoothness * (1.0 - glassVar * 0.92) * (1.0 - glassDistT * 0.65);
                float specPow = lerp(12.0, 42.0, aaSmooth);
                float sunSpec = pow(max(1e-4, saturate(dot(glassN, H))), specPow) * lerp(0.03, 0.56, aaSmooth * aaSmooth) * (1.0 - glassVar * 0.78) * (1.0 - glassDistT * 0.65);
                float glassWeight = saturate((smoothness - 0.35) * 1.55) * isSideWall;

                half3 surfaceCol = litBase
                    + skyRefl * (half)((0.16 + 0.76 * fresnel) * _GlassReflect * glassWeight * 0.35 * (1.0 - distLod * 0.45))
                    + (half3)mainLight.color * (half)(sunSpec * glassWeight);

                // Night darkening of the walls; the glass gets its own light below
                float silhouetteScale = lerp(1.0, lerp(0.14, 0.08, step(0.85, tierFlag)), nightBoost);
                surfaceCol *= (half)silhouetteScale;

                // Analytical pixel-footprint window slot AA uses min() intersection so distant windows stay crisp rectangles instead of ovals
                float4 pane = PaneRect(sliceIdx);
                float2 bayPx = max(fwidth(bayCoord) * (1.0 + _VRIsMirrorPass), 0.014);
                float2 slotSoft = 0.02 + bayPx + 0.02 * glassDistT;
                float2 slotLo = smoothstep(pane.xy - slotSoft, pane.xy + slotSoft, bayFrac);
                float2 slotHi = 1.0 - smoothstep(pane.zw - slotSoft, pane.zw + slotSoft, bayFrac);
                float slotDensity = saturate(1.32 - max(bayPx.x, bayPx.y) * 3.60);
                float paneArea = (pane.z - pane.x) * (pane.w - pane.y);
                float analyticalPane = lerp(paneArea, min(slotLo.x * slotHi.x, slotLo.y * slotHi.y), slotDensity);
                float analyticalMix = saturate((camDist - 40.0) / 140.0 + distLod * 0.4 + _VRIsMirrorPass);
                float cleanPane = lerp(smoothstep(0.44 - winFw, 0.56 + winFw, winMask), analyticalPane * smoothstep(0.18, 0.44, winMask), analyticalMix) * isSideWall;

                // One window model for every distance, so nothing changes style as the car drives up to it
                if (cleanPane > 0.01)
                {
                    float home = (sliceIdx == 4 || sliceIdx == 5) ? 1.0 : 0.0;
                    float bldRnd = RealCityHash21(float2(fmod(bSeed, 127.0) + 0.5, 11.3));
                    half4 lamp = RoomLamp(home, cellRnd, suiteRnd, floorBand, bldRnd);
                    float3 dir = float3(dot(-V, tW), dot(-V, bW), min(-0.05, dot(-V, geomN)));

                    // The room photo is needed near the car, and at any distance where a lamp shows it. Its mean colour does for the rest.
                    float nearRoom = 1.0 - smoothstep(55.0, 90.0, camDist);
                    float showRoom = max(nearRoom, (lamp.a > 0.0 ? 1.0 : 0.0) * nightGlowEnv) * saturate(slotDensity * 2.0 - 0.3) * (1.0 - _VRIsMirrorPass);
                    half3 room = half3(0.291, 0.220, 0.163);
                    float depth = 0.6;
                    if (showRoom > 0.02)
                    {
                        float index = floor(frac(cellRnd * 13.73 + suiteRnd * 7.19 + floorBand * 3.31) * 16.0);
                        half4 r = RoomBox(roomFrac, dir, float3(2.6, 1.7, lerp(4.5, 7.5, suiteRnd)), index, step(0.5, frac(suiteRnd * 5.7)), roomLod);
                        room = lerp(room, r.rgb, (half)showRoom);
                        depth = lerp(depth, r.w, showRoom);
                    }

                    // By day a room is far darker than the street outside; daylight only reaches its front
                    float dayRoom = lerp(0.30, 0.07, depth) * lerp(1.0, 0.10, nightGlowEnv);
                    half3 lampLight = lamp.rgb * (half)(lamp.a * lerp(0.10, _EmissivePower * 2.0, nightGlowEnv));
                    room = room * (half)dayRoom + lerp(room, dot(room, half3(0.3, 0.5, 0.2)), 0.55h) * lampLight * (half)lerp(1.0, 0.72, depth);

                    // Curtains in flats, roller blinds in offices, hanging just behind the glass. A lamp behind them shines through.
                    float2 behind = roomFrac + dir.xy / -dir.z * float2(0.03, 0.045);
                    float2 clothSoft = max(0.018, float2(bayPx.x * 0.7, bayPx.y * 1.4));
                    float drapeRnd = frac(suiteRnd * 3.9 + cellRnd * 2.3);
                    float drape = drapeRnd < 0.24 ? 0.0 : drapeRnd < 0.46 ? 0.6 : lerp(0.08, 0.32, frac(cellRnd * 6.1));
                    float curtain = (1.0 - smoothstep(drape - clothSoft.x, drape + clothSoft.x, min(behind.x, 1.0 - behind.x))) * step(0.001, drape);
                    float blindRnd = frac(cellRnd * 5.31 + suiteRnd * 0.37);
                    float blind = step(0.62, blindRnd) * smoothstep(-clothSoft.y, clothSoft.y, behind.y - lerp(0.30, 0.78, frac(blindRnd * 17.0)));
                    float cover = (home > 0.5 ? curtain : blind * 0.94) * lerp(0.5, 1.0, slotDensity);
                    float foldFade = saturate(1.0 - bayPx.x * 55.0) * (1.0 - smoothstep(8.0, 22.0, camDist));
                    float folds = home > 0.5 ? 0.90 + 0.10 * sin(behind.x * 130.0) * foldFade : 0.94 + 0.06 * sin(behind.y * 150.0) * foldFade;
                    half3 clothCol = home > 0.5 ? lerp(half3(0.62, 0.55, 0.45), half3(0.40, 0.42, 0.47), (half)frac(cellRnd * 3.3)) : half3(0.46, 0.46, 0.44);
                    // Lamp glow through cloth is soft: strongest near the lamp at the top of the room, gone near the floor
                    half through = (half)(lerp(0.16, 0.36, saturate(roomFrac.y)) * lerp(0.75, 1.1, frac(cellRnd * 3.3)));
                    half3 cloth = clothCol * (half)folds * ((half)(lerp(0.24, 0.025, nightGlowEnv)) + lampLight * through);
                    room = lerp(room, cloth, (half)cover);

                    // The glass sits back from the wall, so the head and the jambs of the opening shade it
                    float2 openM = float2(2.6, 3.4);
                    float headM = max(0.0, pane.w - bayFrac.y) * openM.y;
                    float jambM = max(0.0, min(bayFrac.x - pane.x, pane.z - bayFrac.x)) * openM.x;
                    float sunIn = max(0.05, dot(L, geomN));
                    float headDrop = 0.16 + 0.16 * clamp(dot(L, bW) / sunIn, 0.0, 3.0) * step(0.06, sunIn);
                    float reveal = lerp(0.42, 1.0, smoothstep(0.0, headDrop + bayPx.y * openM.y, headM)) * lerp(0.72, 1.0, smoothstep(0.0, 0.16 + bayPx.x * openM.x, jambM));
                    reveal = lerp(0.86, reveal, slotDensity);

                    // Coated office glass mirrors the sky by day; plain window glass much less
                    half3 coat = sliceIdx == 1 ? half3(0.72, 0.88, 1.0) : sliceIdx == 3 ? half3(1.0, 0.90, 0.76) : sliceIdx == 2 ? half3(0.97, 0.92, 0.84) : half3(0.88, 0.95, 1.0);
                    // Panes never sit perfectly flat, so each one catches the sky a little differently
                    float paneTone = 0.80 + 0.40 * frac(paneRnd.x * 3.0 + paneRnd.y + 2.0) * saturate(slotDensity * 1.5 - 0.3);
                    float mirror = lerp(lerp(0.21, 0.10, home) * paneTone, 0.08, nightGlowEnv);
                    float reflectance = saturate((mirror + 0.70 * fresnel) * _GlassReflect);
                    half3 glassCol = room * half3(0.93, 0.97, 0.96) * (half)((1.0 - reflectance) * lerp(reveal, 1.0, nightGlowEnv * 0.7))
                                   + skyRefl * coat * (half)(reflectance * reveal)
                                   + (half3)mainLight.color * (half)(sunSpec * glassWeight * 0.75 * reveal);

                    // Slim window bars, which the facade texture marks as less smooth than the glass around them
                    float bar = (1.0 - smoothstep(0.54, 0.76, smoothness)) * (1.0 - _VRIsMirrorPass);
                    half3 barCol = half3(0.085, 0.085, 0.09) * (skyHemi + directLit) * (half)silhouetteScale;
                    glassCol = lerp(glassCol, barCol, (half)bar);

                    glassCol /= (1.0h + max(glassCol.r, max(glassCol.g, glassCol.b)) * 0.14h);
                    surfaceCol = lerp(surfaceCol, glassCol, (half)cleanPane);
                }

                // Clean Ground-Floor Storefront Marquee Fascia (subtle architectural accent)
                float isPodium = (1.0 - smoothstep(0.08, 0.16, hNorm)) * (1.0 - step(0.85, tierFlag));
                half3 signTint = lerp(half3(0.24, 0.82, 0.98), albedo * 1.35h, 0.45h);
                half3 signEmissive = signTint * (half)(signGlow * isPodium * isSideWall * nightGlowEnv * _EmissivePower * 0.65);

                // Street-level warm light climbing the lowest floors
                float streetH = exp(-max(0.0, IN.positionWS.y) * 0.13) * isSideWall * (1.0 - step(0.85, tierFlag));
                half3 streetWash = half3(0.98, 0.62, 0.28) * (half)(streetH * nightBoost * _StreetWashPower * 0.45 * (1.0 - glassWeight));

                // Hero skyscraper glowing top crown band (guard with fwidth so thin neon bands never blink in distance VR)
                float isHeroSkyline = step(0.42, tierFlag);
                float crownFw = max(0.014, fwidth(hNorm) * 1.45);
                float crownMask = smoothstep(0.968 - crownFw, 0.984, hNorm) * (1.0 - smoothstep(0.992, 1.003 + crownFw, hNorm)) * isSideWall * isHeroSkyline;
                float hasCrown = step(0.62, frac(bSeed * 0.37)); // only some towers light their roof line
                half3 crownTint = lerp(half3(0.34, 0.52, 0.62), half3(0.62, 0.45, 0.27), step(0.45, frac(bSeed * 0.71))) * 0.62h;
                half3 crownEmissive = crownTint * (half)(crownMask * hasCrown * nightBoost * _CrownGlowPower);

                half3 finalCol = surfaceCol + signEmissive + streetWash + crownEmissive;
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
