Shader "EndlessCarDriving/URP_HighwayAsphalt"
{
    Properties
    {
        _BaseMap ("Bare Asphalt Albedo (A = polish), 24 x 40 m", 2D) = "gray" {}
        _BumpMap ("Macro Road Normal Map", 2D) = "bump" {}
        [NoScaleOffset] _DetailMap ("Stones Up Close, 2.2 m (RG normal, B tone, A light stones)", 2D) = "gray" {}
        [NoScaleOffset] _MarksMap ("Cracks, Seals, Patches, Stains, 4 x 2 (R tone, G polish)", 2D) = "gray" {}
        _BumpScale ("Macro Normal Strength", Range(0.0, 2.5)) = 0.85
        _DetailBumpScale ("Stone Normal Strength", Range(0.0, 2.5)) = 0.9
        _DetailTone ("Stone Tone Strength", Range(0.0, 1.0)) = 0.55
        _MarkStrength ("Crack and Patch Strength", Range(0.0, 1.0)) = 0.85
        _DirtColor ("Dust Beside The Barrier", Color) = (0.20, 0.175, 0.14, 1.0)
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_DetailMap); SAMPLER(sampler_DetailMap);
            TEXTURE2D(_MarksMap); SAMPLER(sampler_MarksMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _BumpScale;
                float _DetailBumpScale;
                float _DetailTone;
                float _MarkStrength;
                half4 _DirtColor;
                float _Smoothness;
                float _WetNightSmoothness;
                half4 _ReflectTint;
                half4 _CatEyeColor;
                float _CatEyeIntensity;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            float4 _EnvTunnelBounds; // x = minZ, y = maxZ, z = fadeMeters, w = active(0/1)
            float _VRRenderMipBoost;
            float _VRIsMirrorPass;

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
                return OUT;
            }

            // The asphalt repeats every 40 m. Each 30 m stretch of road reads it from another place, every other time
            // mirrored (the wheel tracks are symmetric), so no feature ever returns at a fixed spacing.
            float3 StretchUV(float index, float3 pos)
            {
                float flip = frac(index * 0.7548777) > 0.5 ? -1.0 : 1.0;
                return float3((pos.x * flip + 12.0) * (1.0 / 24.0), pos.z * 0.025 + frac(index * 0.6180340), flip);
            }

            // Cracks, tar seals, patches and stains. One lane by 9 m is a cell; it is empty or holds one of eight marks, picked,
            // shifted, turned and faded by the cell's own number, so nothing comes back at a fixed spacing. Returns tone and polish.
            half2 RoadMark(float2 wp, float2 dx, float2 dy)
            {
                float lane = floor((wp.x + 10.55) * (1.0 / 5.28));
                if (lane < 0.0 || lane > 3.0) return half2(1.0h, 0.0h);
                float along = wp.y * (1.0 / 9.0) + lane * 0.37;
                float row = floor(along);
                float3 h = frac(sin(float3(dot(float2(lane, fmod(row, 1024.0)), float2(12.9898, 78.233)), dot(float2(lane, fmod(row, 1024.0)), float2(39.346, 11.135)), dot(float2(lane, fmod(row, 1024.0)), float2(73.156, 52.235)))) * 43758.5453);
                if (h.x > 0.52) return half2(1.0h, 0.0h);
                float2 turn = float2(h.y > 0.5 ? 1.0 : -1.0, frac(h.y * 7.0) > 0.5 ? 1.0 : -1.0) * (1.0 / 5.2);
                float2 q = float2(wp.x + 10.55 - (lane + 0.5) * 5.28, (along - row - 0.5) * 9.0 - (h.z - 0.5) * 3.6) * turn;
                if (max(abs(q.x), abs(q.y)) > 0.5) return half2(1.0h, 0.0h);
                float pick = floor(frac(h.z * 13.0 + h.x * 5.0) * 8.0);
                float2 uv = (q + 0.5 + float2(fmod(pick, 4.0), floor(pick * 0.25))) * float2(0.25, 0.5);
                float2 scale = turn * float2(0.25, 0.5);
                half2 m = SAMPLE_TEXTURE2D_GRAD(_MarksMap, sampler_MarksMap, uv, dx * scale, dy * scale).rg;
                half strength = (half)(_MarkStrength * (0.55 + 0.45 * frac(h.x * 31.0)));
                return half2(1.0h + (m.r * 2.0h - 1.0h) * strength, m.g * strength);
            }

            // Part of a pixel of width w that a line of the given half width covers. Exact at any distance, so lines never shimmer.
            float LineCover(float d, float halfWidth, float w)
            {
                return saturate((min(d + w * 0.5, halfWidth) - max(d - w * 0.5, -halfWidth)) / w);
            }

            // Dashes of 4.6 m every 10 m, summed up to z
            float DashSum(float z)
            {
                return floor(z * 0.1) * 4.6 + clamp(frac(z * 0.1) * 10.0 - 1.0, 0.0, 4.6);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                // 24 m across, 40 m along. Alpha holds how polished the surface is: tyre tracks and tar seams
                float2 wp = IN.positionWS.xz;
                float camDist = distance(IN.positionWS, _WorldSpaceCameraPos);
                float bump = _BumpScale * saturate(1.25 - camDist * 0.012) * (1.0 - _VRIsMirrorPass * 0.65);
                float2 gradScale = lerp(1.0, 1.85, _VRIsMirrorPass);
                float2 roadDx = ddx(wp) * gradScale, roadDy = ddy(wp) * gradScale;
                float2 uvDx = roadDx * float2(1.0 / 24.0, 0.025), uvDy = roadDy * float2(1.0 / 24.0, 0.025);

                float stretch = wp.y * (1.0 / 30.0) + 0.05 * sin(wp.x * 1.1) + 0.03 * sin(wp.x * 2.7 + 1.0);
                float index = floor(stretch);
                float3 uvA = StretchUV(index, IN.positionWS);
                half4 road = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uvA.xy, uvDx, uvDy);
                float3 tCombined = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uvA.xy, uvDx, uvDy), bump);
                tCombined.x *= uvA.z;
                float next = smoothstep(0.75, 1.0, stretch - index);
                if (next > 0.0)
                {
                    float3 uvB = StretchUV(index + 1.0, IN.positionWS);
                    road = lerp(road, SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, uvB.xy, uvDx, uvDy), (half)next);
                    float3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uvB.xy, uvDx, uvDy), bump);
                    nB.x *= uvB.z;
                    tCombined = lerp(tCombined, nB, next);
                }
                half polish = road.a;

                float tone = sin(wp.y * 0.137 + sin(wp.x * 0.27 + wp.y * 0.031) * 1.9) * 0.5 + sin(wp.y * 0.083 - wp.x * 0.21 + sin(wp.y * 0.0191) * 2.0) * 0.5;
                half3 albedo = road.rgb * _BaseColor.rgb * (half)(1.0 + 0.045 * tone);

                half2 mark = RoadMark(wp, roadDx, roadDy);
                albedo *= mark.x;
                polish = saturate(polish + mark.y);

                // Real stones close to the eye. The sampling grid is turned off the driving direction; 11 m along the road is a
                // whole number of tiles, which keeps the coordinates small after hours of driving.
                float near = (1.0 - smoothstep(10.0, 34.0, camDist)) * (1.0 - _VRIsMirrorPass);
                half stoneTone = 1.0h;
                if (near > 0.0)
                {
                    float2 dw = float2(wp.x, wp.y - floor(wp.y * (1.0 / 11.0)) * 11.0);
                    #define TURNED(p) (float2((p).x * 0.80 - (p).y * 0.60, (p).x * 0.60 + (p).y * 0.80) * (1.0 / 2.2))
                    half4 stones = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, TURNED(dw), TURNED(roadDx), TURNED(roadDy));
                    stoneTone = (half)(1.0 + (stones.b * 2.0 - 1.0) * _DetailTone * near * (1.0 - 0.45 * polish));
                    albedo = albedo * stoneTone + stones.a * (half)(near * 0.035 * (1.0 - polish));
                    float2 g = stones.rg * 2.0 - 1.0;
                    tCombined.xy += float2(g.x * 0.80 + g.y * 0.60, g.y * 0.80 - g.x * 0.60) * (_DetailBumpScale * near * (1.0 - polish * 0.7));
                }

                // Dust and grit collect beside the barriers, where no tyre rolls
                float edge = smoothstep(10.75, 11.95, abs(wp.x) + 0.22 * tone + 0.30 * (lerp(1.0, stoneTone, 0.7) - 1.0));
                albedo = lerp(albedo, _DirtColor.rgb * stoneTone, (half)(edge * 0.55));
                polish *= (half)(1.0 - edge);

                // Paint: worn off the highest stones and gone in the cracks
                float pxX = max(length(float2(roadDx.x, roadDy.x)), 0.001), pxZ = max(length(float2(roadDx.y, roadDy.y)), 0.001);
                float dashZ = frac(wp.y * 0.1) * 10.0;
                float dash = saturate((DashSum(dashZ + pxZ * 0.5) - DashSum(dashZ - pxZ * 0.5)) / pxZ);
                float white = (LineCover(wp.x + 5.25, 0.075, pxX) + LineCover(wp.x - 0.0235, 0.075, pxX) + LineCover(wp.x - 5.2965, 0.075, pxX)) * dash
                            + LineCover(wp.x - 10.58, 0.085, pxX);
                float yellow = LineCover(wp.x + 10.70, 0.065, pxX) + LineCover(wp.x + 10.44, 0.065, pxX);
                half lum = dot(road.rgb, half3(0.33h, 0.34h, 0.33h));
                lum *= mark.x * lerp(1.0h, stoneTone, 0.6h);
                half worn = (half)(smoothstep(0.018, 0.045, lum) * (1.0 - 0.75 * smoothstep(0.115, 0.19, lum)) * (0.90 + 0.08 * tone));
                half paint = (half)saturate(white + yellow) * worn;
                half3 paintCol = lerp(half3(0.56h, 0.545h, 0.49h), half3(0.52h, 0.25h, 0.025h), (half)step(wp.x, -8.0));
                albedo = lerp(albedo, paintCol, paint);
                polish = lerp(polish, 0.55h, paint);

                tCombined = normalize(tCombined);

                float3x3 tbn = float3x3(normalize(IN.tangentWS), normalize(IN.bitangentWS), normalize(IN.normalWS));
                float3 N = normalize(mul(tCombined, tbn));
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(N, L));
                half3 ambient = lerp(half3(0.31, 0.30, 0.29), SampleSH(N) * 0.55h + _EnvSkyHorizonColor.rgb * 0.18h, 0.45h);
                // Rough stone takes on little of the sky's blue
                ambient = lerp(ambient, dot(ambient, half3(0.35h, 0.45h, 0.20h)) * half3(1.04h, 1.0h, 0.95h), 0.75h);
                half3 diffuse = albedo * (ambient + (half3)mainLight.color * (ndotl * 0.78h * mainLight.shadowAttenuation));

                // Tracks and tar catch the light, bare stone stays dull; clamp normal variance so aggregate never shimmers in VR
                float3 dndx = ddx(N);
                float3 dndy = ddy(N);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.75);
                float smooth = saturate(_Smoothness * (0.35 + 1.5 * polish) + _WetNightSmoothness * _EnvNightFactor * (0.6 + polish)) * (1.0 - nVar * 0.85);
                float specPow = lerp(28.0, 128.0, smooth);
                float spec = pow(saturate(dot(N, H)), specPow) * (0.012 + 0.62 * smooth * smooth) * (1.0 - nVar * 0.5) * mainLight.shadowAttenuation;

                float fresnel = pow(1.0 - saturate(dot(N, V)), 4.6);
                half3 envReflectCol = lerp(_ReflectTint.rgb, _EnvSkyHorizonColor.rgb, 0.55h);
                half3 specCol = (half3)mainLight.color * spec + envReflectCol * (fresnel * lerp(0.015h, 0.30h, (half)smooth));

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

                // Zero-cost cinematic night streetlight pools (skipped during daytime or inside mirrors)
                half3 streetPools = 0.0h;
                float nightPoolMask = smoothstep(0.35, 0.95, _EnvNightFactor) * (1.0 - tunnelMask) * (1.0 - _VRIsMirrorPass);
                if (nightPoolMask > 0.01)
                {
                    float lampPeriod = 30.0;
                    float lampSlot = floor(IN.positionWS.z / lampPeriod);
                    float lampZ = (frac(IN.positionWS.z / lampPeriod) - 0.5) * lampPeriod;
                    float sideMask = exp(-pow(abs(wx) - 8.5, 2.0) * 0.032) + exp(-wx * wx * 0.015) * 0.55;
                    float poolFalloff = exp(-(lampZ * lampZ) * 0.020) * saturate(sideMask);
                    float isAmberPool = step(0.55, frac(sin(lampSlot * 12.9898) * 43758.5453));
                    half3 poolTint = lerp(half3(0.14, 0.68, 0.94), half3(1.0, 0.62, 0.22), (half)isAmberPool);
                    streetPools = poolTint * (half)(poolFalloff * nightPoolMask * 0.42) * (albedo * 1.4h + (half3)fresnel * 0.55h);
                }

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
                // Per pixel: the deck is one long mesh, and fog from its vertices behind the camera hazed the road right at the car
                float fogFactor = ComputeFogFactorZ0ToFar(max(0.0, -TransformWorldToView(IN.positionWS).z));
                color = MixFogColor(color, tunFogCol, fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
