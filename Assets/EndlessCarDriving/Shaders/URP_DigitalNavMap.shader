Shader "EndlessCarDriving/URP_DigitalNavMap"
{
    Properties
    {
        _DockTex ("Bottom Navigation Dock (Material_8)", 2D) = "black" {}
        _Brightness ("Display Brightness", Range(0.5, 2.5)) = 1.05
        _DockHeight ("Bottom Dock Height", Range(0.08, 0.30)) = 0.235
        _RouteGlow ("Route Glow Intensity", Range(0.5, 3.0)) = 1.75
        _GlassSheen ("Glass Reflection Sheen", Range(0, 0.4)) = 0.05
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+5" }
        Cull Back
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "DigitalNavMapForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_DockTex);
            SAMPLER(sampler_DockTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _DockTex_ST;
                float  _Brightness;
                float  _DockHeight;
                float  _RouteGlow;
                float  _GlassSheen;
            CBUFFER_END

            // Live runtime telemetry globals driven cleanly without allocations by CockpitDigitalNavController
            float  _NavScrollZ;
            float  _NavCarLaneX;
            float  _NavSteerYaw;
            float  _NavCongestion;
            float  _NavBiomeKind;      // 0=City, 1=Mountain, 2=Desert, 3=Forest
            float  _NavLandmarkType;   // 0=None, 1=Bridge, 2=Tunnel, 3=CityExit
            float  _NavLandmarkDistM;  // Distance ahead in meters along road
            float  _NavTrafficCount;
            float4 _NavTraffic[12];    // (laneWorldX, relDistAheadM, speedNorm, isHazard)

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv         = IN.uv;
                return OUT;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // Smooth curve centerline ahead just like real curved 3D automotive GPS view
            float HighwayCurveX(float gz)
            {
                float farWeight = smoothstep(14.0, 210.0, gz);
                float phase = _NavScrollZ * 0.0065 + gz * 0.0085;
                return (sin(phase) * 18.0 + sin(phase * 0.45 + 1.1) * 9.0) * farWeight;
            }

            half3 RenderNavViewport(float2 uv)
            {
                float dockH = max(0.05, _DockHeight);
                float my = (uv.y - dockH) / (1.0 - dockH);

                // Deep OLED dark-mode twilight sky & tight crisp horizon glow (linear-calibrated!)
                half3 zenithCol  = half3(0.004h, 0.007h, 0.014h);
                half3 horizonCol = half3(0.048h, 0.095h, 0.165h);
                if (my > 0.78)
                {
                    float st = saturate((my - 0.78) / 0.22);
                    half3 sky = lerp(horizonCol, zenithCol, (half)pow(st, 0.55));

                    // Soft distant highway gantry / skyline beacon cluster near curved vanishing point
                    float endX = clamp(0.5 + HighwayCurveX(360.0) * 0.0022, 0.25, 0.75);
                    float hx = uv.x - endX;
                    float glowCluster = exp(-hx * hx * 110.0) * exp(-st * st * 32.0);
                    float pins = smoothstep(0.58, 0.95, sin(uv.x * 165.0) * 0.5 + 0.5) * exp(-abs(hx - 0.02) * 20.0) * exp(-st * 26.0);
                    sky += half3(0.14h, 0.62h, 0.52h) * (half)(glowCluster * 0.55 + pins * 0.75);
                    sky += half3(0.32h, 0.48h, 0.70h) * (half)(exp(-st * 20.0) * 0.10);
                    return sky;
                }

                // 3D Perspective ground projection: maps screen (uv.x, my) -> world road coords (gx, gz meters)
                float denom = max(0.024, 0.805 - my);
                float gz = 14.5 / denom - 17.8; // ~0.2m near bottom to ~580m at horizon
                float farFade = 1.0 - smoothstep(140.0, 440.0, gz);
                float horizBlend = smoothstep(155.0, 410.0, gz);
                float gx = (uv.x - 0.5) * (28.0 + gz * 0.44);

                float worldZ = gz + _NavScrollZ;
                float curveX = HighwayCurveX(gz);
                float dx = gx - curveX;
                float absDx = abs(dx);

                // Linear-calibrated deep OLED midnight map terrain
                half3 cityBg    = half3(0.010h, 0.014h, 0.022h);
                half3 forestBg  = half3(0.008h, 0.020h, 0.017h);
                half3 desertBg  = half3(0.022h, 0.015h, 0.010h);
                half3 mtnBg     = half3(0.012h, 0.015h, 0.020h);

                half3 groundCol = cityBg;
                if (_NavBiomeKind > 0.5 && _NavBiomeKind < 1.5) groundCol = mtnBg;
                else if (_NavBiomeKind >= 1.5 && _NavBiomeKind < 2.5) groundCol = desertBg;
                else if (_NavBiomeKind >= 2.5) groundCol = forestBg;

                // Subtle urban / park map blocks & secondary side-streets / curved exit ramps outside main highway
                float roadHalfW = 11.4;
                if (absDx > roadHalfW * 0.85)
                {
                    float2 blockUV = float2(gx * 0.038, worldZ * 0.032);
                    float2 blockId = floor(blockUV);
                    float2 blockF  = frac(blockUV);
                    float rnd = Hash21(blockId);

                    if (rnd > 0.62)
                        groundCol = lerp(groundCol, half3(0.015h, 0.036h, 0.032h), 0.55h);
                    else if (rnd > 0.30)
                        groundCol += half3(0.004h, 0.006h, 0.010h);

                    // Crisp vector cross-streets & local side streets (thin clean dark-mode cartography lines)
                    float lineDist = min(abs(blockF.x - 0.5), abs(blockF.y - 0.5));
                    float aaGrid = max(0.007, fwidth(blockF.x) + fwidth(blockF.y));
                    float localStreet = 1.0 - smoothstep(0.010, 0.010 + aaGrid * 1.3, lineDist);

                    // Smooth curved highway exit/on-ramp loops branching every 160m
                    float rampCycleZ = frac(worldZ * 0.00625) * 160.0 - 80.0;
                    float rampXCurve = (11.0 + pow(saturate(abs(rampCycleZ) / 72.0), 1.65) * 26.0) * (rampCycleZ >= 0.0 ? -1.0 : 1.0);
                    float distToRamp = abs(dx - rampXCurve);
                    float aaRamp = max(0.22, fwidth(dx));
                    float rampLine = (1.0 - smoothstep(0.55, 0.55 + aaRamp * 1.3, distToRamp)) * (1.0 - smoothstep(45.0, 75.0, abs(rampCycleZ)));

                    // Parallel frontage road accent
                    float distFrontage = abs(absDx - 25.5);
                    float frontageLine = 1.0 - smoothstep(0.38, 0.38 + aaRamp * 1.3, distFrontage);

                    half3 streetCol = half3(0.11h, 0.18h, 0.28h);
                    half3 rampCol   = half3(0.20h, 0.34h, 0.52h);
                    groundCol = lerp(groundCol, streetCol, (half)(localStreet * 0.72 * farFade));
                    groundCol = lerp(groundCol, rampCol,   (half)(max(frontageLine * 0.65, rampLine * 0.85) * farFade));

                    if (rnd > 0.76)
                    {
                        float dPoi = length((blockF - 0.25) * float2(26.0, 31.0));
                        groundCol += half3(0.12h, 0.45h, 0.65h) * (half)(exp(-dPoi * dPoi * 0.8) * 0.45 * farFade);
                    }
                }

                // 4-Lane Highway Corridor Deck & Crisp Borders
                float aaRoad = max(0.20, fwidth(dx));
                float onRoad = 1.0 - smoothstep(roadHalfW - 0.3, roadHalfW + aaRoad, absDx);
                half3 highwayAsphalt = half3(0.018h, 0.023h, 0.034h);

                if (_NavLandmarkType > 0.5 && gz >= _NavLandmarkDistM && gz <= _NavLandmarkDistM + 360.0)
                {
                    if (_NavLandmarkType < 1.5)
                    {
                        groundCol = lerp(groundCol, half3(0.010h, 0.045h, 0.095h), (half)(1.0 - onRoad) * 0.85h);
                        highwayAsphalt = half3(0.032h, 0.036h, 0.055h);
                    }
                    else if (_NavLandmarkType < 2.5)
                    {
                        highwayAsphalt = half3(0.018h, 0.045h, 0.085h);
                    }
                }

                groundCol = lerp(groundCol, highwayAsphalt, (half)onRoad);

                float edgeLine = 1.0 - smoothstep(0.28, 0.28 + aaRoad * 1.3, abs(absDx - roadHalfW));
                groundCol = lerp(groundCol, half3(0.24h, 0.32h, 0.46h), (half)(edgeLine * 0.85 * farFade));

                float laneSep = min(abs(dx), min(abs(dx + 5.27), abs(dx - 5.27)));
                float dashMask = smoothstep(0.18, 0.25, abs(frac(worldZ * 0.055) - 0.5));
                float laneLine = (1.0 - smoothstep(0.16, 0.16 + aaRoad * 1.2, laneSep)) * dashMask * onRoad;
                groundCol = lerp(groundCol, half3(0.11h, 0.15h, 0.24h), (half)(laneLine * 0.70 * farFade));

                // Active Navigation Route Line
                float mergeBlend = smoothstep(4.0, 26.0, gz);
                float baseRouteLane = clamp(_NavCarLaneX, -8.5, 8.5);
                float routeOffset = lerp(baseRouteLane, 2.66, mergeBlend * 0.55);
                float routeX = curveX + routeOffset;
                float dRoute = abs(gx - routeX);

                float routeHalf = 1.35 + gz * 0.008;
                float routeCore = 1.0 - smoothstep(routeHalf * 0.38, routeHalf * 0.38 + aaRoad * 1.2, dRoute);
                float routeHalo = exp(-(dRoute * dRoute) / max(0.8, routeHalf * routeHalf * 1.9));
                half3 goldCore  = half3(1.00h, 0.68h, 0.14h) * (half)_RouteGlow;
                half3 goldGlow  = half3(0.75h, 0.28h, 0.03h) * (half)(_RouteGlow * 0.65);

                float sideEdgeDist = abs(gx - (routeX + routeHalf * 0.55));
                float sideEdgeMask = (1.0 - smoothstep(0.24, 0.24 + aaRoad, sideEdgeDist)) * (1.0 - smoothstep(55.0, 140.0, gz));
                half3 flowCol = lerp(half3(0.05h, 0.75h, 0.26h), half3(0.95h, 0.12h, 0.10h), (half)saturate(_NavCongestion + smoothstep(35.0, 10.0, gz) * 0.20));

                groundCol += goldGlow * (half)(routeHalo * 0.62 * farFade);
                groundCol = lerp(groundCol, goldCore, (half)(routeCore * farFade));
                groundCol = lerp(groundCol, flowCol, (half)(sideEdgeMask * 0.90));

                int tc = (int)min(12.0, max(0.0, _NavTrafficCount));
                for (int i = 0; i < tc; i++)
                {
                    float4 tv = _NavTraffic[i];
                    float tz = tv.y;
                    if (tz > 4.0 && tz < 360.0)
                    {
                        float tx = HighwayCurveX(tz) + tv.x;
                        float dxT = (gx - tx) * 0.85;
                        float dzT = (gz - tz) * 0.32;
                        float dCar = sqrt(dxT * dxT + dzT * dzT);
                        float pipSize = 1.60 + tz * 0.008;
                        float pipCore = 1.0 - smoothstep(pipSize * 0.45, pipSize * 0.95, dCar);
                        float pipAura = exp(-(dCar * dCar) / max(1.0, pipSize * pipSize * 1.8));
                        half3 pipCol = tv.w > 0.5 ? half3(1.00h, 0.12h, 0.10h) : lerp(half3(0.95h, 0.45h, 0.08h), half3(0.22h, 0.78h, 1.00h), (half)tv.z);
                        groundCol += pipCol * (half)(pipAura * 0.55 * farFade);
                        groundCol = lerp(groundCol, half3(0.85h, 0.92h, 1.00h) * pipCol, (half)(pipCore * 0.95 * farFade));
                    }
                }

                // Glowing 3D Cyan Player Navigation Chevron + Bloom
                {
                    float px = HighwayCurveX(9.0) + baseRouteLane;
                    float pz = 9.0;
                    float rx = gx - px;
                    float rz = gz - pz;
                    float ca = cos(_NavSteerYaw * 0.28);
                    float sa = sin(_NavSteerYaw * 0.28);
                    float lx = rx * ca - rz * sa;
                    float lz = rx * sa + rz * ca;

                    float bloomD = length(float2(lx * 0.34, lz * 0.22));
                    groundCol += half3(0.06h, 0.52h, 0.85h) * (half)(exp(-bloomD * bloomD * 0.55) * 0.72);

                    float wingHalf = clamp(3.6 - (lz + 2.8) * 0.52, 0.0, 4.2);
                    float backNotch = -1.6 + abs(lx) * 0.55;
                    float inArrow = (1.0 - smoothstep(0.0, 0.45, abs(lx) - wingHalf))
                                  * smoothstep(backNotch - 0.35, backNotch + 0.15, lz)
                                  * (1.0 - smoothstep(3.4, 3.85, lz));
                    float outline = (1.0 - smoothstep(0.0, 0.85, abs(lx) - (wingHalf + 0.45)))
                                  * smoothstep(backNotch - 0.75, backNotch - 0.15, lz)
                                  * (1.0 - smoothstep(3.85, 4.3, lz));
                    groundCol = lerp(groundCol, half3(0.01h, 0.06h, 0.14h), (half)(outline * 0.90));
                    groundCol = lerp(groundCol, half3(0.16h, 0.82h, 1.00h) * 1.35h, (half)inArrow);
                }

                groundCol = lerp(groundCol, horizonCol, (half)horizBlend);
                return groundCol;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;
                half3 col;

                if (uv.y < _DockHeight)
                {
                    // Bottom Navigation Dock Bar shifted comfortably above dash lip so both icons & labels read cleanly!
                    float visStart = 0.055;
                    if (uv.y < visStart)
                    {
                        col = half3(0.012h, 0.016h, 0.028h);
                    }
                    else
                    {
                        float dockV = (uv.y - visStart) / max(0.001, _DockHeight - visStart);
                        float2 dockUV = float2(lerp(0.002, 0.924, uv.x), lerp(0.002, 0.146, dockV));
                        half3 dockSample = SAMPLE_TEXTURE2D_BIAS(_DockTex, sampler_DockTex, dockUV, -0.55).rgb;

                        half3 dockBg = half3(0.014h, 0.018h, 0.032h);
                        col = max(dockBg, dockSample * (half)(_Brightness * 1.15));

                        float destDist = abs(uv.x - 0.068);
                        float activeUnder = exp(-destDist * destDist * 320.0) * smoothstep(0.28, 0.0, dockV);
                        col += half3(0.16h, 0.72h, 1.00h) * (half)(activeUnder * 0.72);

                        float divMask = smoothstep(0.90, 0.99, dockV);
                        col = lerp(col, half3(0.22h, 0.42h, 0.68h), (half)(divMask * 0.80));
                    }
                }
                else
                {
                    col = RenderNavViewport(uv) * (half)_Brightness;
                }

                // Sleek laminated OLED glass bezel vignette & subtle reflection sheen
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float fresnel = pow(1.0 - saturate(dot(normalize(IN.normalWS), V)), 3.2);
                col += half3(0.18h, 0.25h, 0.36h) * (half)(fresnel * _GlassSheen);

                float edgeVignette = smoothstep(0.0, 0.014, uv.x) * smoothstep(1.0, 0.986, uv.x)
                                   * smoothstep(1.0, 0.982, uv.y) * smoothstep(0.0, 0.015, uv.y);
                col *= (half)lerp(0.55, 1.0, edgeVignette);

                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
