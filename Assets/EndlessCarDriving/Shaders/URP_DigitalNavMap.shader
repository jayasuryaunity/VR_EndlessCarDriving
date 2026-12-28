Shader "EndlessCarDriving/URP_DigitalNavMap"
{
    Properties
    {
        _DockTex ("Bottom Navigation Dock (Material_8)", 2D) = "black" {}
        _Brightness ("Display Brightness", Range(0.5, 2.5)) = 1.05
        _DockHeight ("Bottom Dock Height", Range(0.08, 0.35)) = 0.27
        _ScreenAspect ("Physical Screen Width / Height", Float) = 2.48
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
                float  _ScreenAspect;
                float  _RouteGlow;
                float  _GlassSheen;
            CBUFFER_END

            // Live runtime telemetry globals driven cleanly without allocations by CockpitDigitalNavController
            float  _NavScrollZ;
            float  _NavCarLaneX;
            float  _NavSteerYaw;
            float  _NavCongestion;
            float  _NavBiomeKind;      // 0=City, 1=Mountain, 2=Desert, 3=Forest, 4=Coast, 5=Redwood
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

            // Ground metres across the full screen width, per metre of view depth. A constant ratio is a true
            // perspective camera, so the road narrows with distance instead of looking pulled sideways.
            #define NAV_VIEW_WIDTH 1.30

            // Ground point -> (uv.x, map-space y), the inverse of the projection in RenderNavViewport
            float2 GroundToScreen(float gx, float gz)
            {
                float depth = gz + 17.8;
                return float2(0.5 + gx / (NAV_VIEW_WIDTH * depth), 0.805 - 14.5 / depth);
            }

            half3 RenderNavViewport(float2 uv)
            {
                float dockH = max(0.05, _DockHeight);
                float my = (uv.y - dockH) / (1.0 - dockH);
                // Scales (uv.x, my) offsets to equal physical units (screen heights) so markers keep their shape
                float2 toPhysical = float2(_ScreenAspect, 1.0 - dockH);

                // Deep OLED dark-mode twilight sky & tight crisp horizon glow (linear-calibrated!)
                half3 zenithCol  = half3(0.004h, 0.007h, 0.014h);
                half3 horizonCol = half3(0.048h, 0.095h, 0.165h);
                if (my > 0.78)
                {
                    float st = saturate((my - 0.78) / 0.22);
                    half3 sky = lerp(horizonCol, zenithCol, (half)pow(st, 0.55));

                    // Soft distant highway gantry / skyline beacon cluster near curved vanishing point
                    float endX = clamp(0.5 + HighwayCurveX(360.0) * 0.0020, 0.25, 0.75);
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
                float gx = (uv.x - 0.5) * NAV_VIEW_WIDTH * (gz + 17.8);

                float worldZ = gz + _NavScrollZ;
                float2 groundPx = fwidth(float2(gx, gz)); // ground metres covered by one pixel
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
                else if (_NavBiomeKind >= 3.5 && _NavBiomeKind < 4.5) groundCol = half3(0.018h, 0.020h, 0.017h);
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
                    // Each direction fades out before its spacing gets close to a pixel, so the horizon does not shimmer
                    float2 gridPx = groundPx * float2(0.038, 0.032);
                    float2 streets = 1.0 - smoothstep(0.010, 0.010 + max(0.007, gridPx) * 1.3, abs(blockF - 0.5));
                    streets *= 1.0 - smoothstep(0.06, 0.28, gridPx);
                    float localStreet = max(streets.x, streets.y);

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
                dashMask = lerp(dashMask, 0.55, smoothstep(0.08, 0.35, groundPx.y * 0.055));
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

                float screenPx = fwidth(uv.x) * _ScreenAspect; // one pixel in screen heights
                int tc = (int)min(12.0, max(0.0, _NavTrafficCount));
                for (int i = 0; i < tc; i++)
                {
                    float4 tv = _NavTraffic[i];
                    float tz = tv.y;
                    if (tz > 4.0 && tz < 360.0)
                    {
                        // Screen-facing round pip, shrinking with distance
                        float2 pipPos = GroundToScreen(HighwayCurveX(tz) + tv.x, tz);
                        float pipSize = clamp(2.9 / (tz + 17.8), 0.013, 0.055);
                        float dCar = length((float2(uv.x, my) - pipPos) * toPhysical) / pipSize;
                        float aaPip = clamp(screenPx / pipSize, 0.12, 0.6);
                        float pipCore = 1.0 - smoothstep(0.62 - aaPip, 0.62 + aaPip, dCar);
                        float pipAura = exp(-dCar * dCar * 0.55);
                        float pipFade = 1.0 - smoothstep(140.0, 360.0, tz);
                        half3 pipCol = tv.w > 0.5 ? half3(1.00h, 0.12h, 0.10h) : lerp(half3(0.95h, 0.45h, 0.08h), half3(0.22h, 0.78h, 1.00h), (half)tv.z);
                        groundCol += pipCol * (half)(pipAura * 0.55 * pipFade);
                        groundCol = lerp(groundCol, half3(0.85h, 0.92h, 1.00h) * pipCol, (half)(pipCore * 0.95 * pipFade));
                    }
                }

                // Glowing 3D Cyan Player Navigation Chevron + Bloom
                {
                    // Drawn in physical screen space: projected onto the ground it squashes into a wide sliver
                    float2 arrowPos = GroundToScreen(HighwayCurveX(9.0) + baseRouteLane, 9.0);
                    float2 r = (float2(uv.x, my) - arrowPos) * toPhysical / float2(0.085, 0.074);
                    float ca = cos(_NavSteerYaw * 0.28);
                    float sa = sin(_NavSteerYaw * 0.28);
                    float2 q = float2(r.x * ca - r.y * sa, r.x * sa + r.y * ca);

                    groundCol += half3(0.06h, 0.52h, 0.85h) * (half)(exp(-dot(q, q) * 0.85) * 0.55);

                    // Tip at (0,1), wings at (+-0.78,-0.85), rear notch at (0,-0.42)
                    float side = abs(q.x);
                    float inside = min((0.78 - side - (q.y + 0.85) * 0.4216) * 0.921, (q.y + 0.42 + side * 0.551) * 0.876);
                    float aaArrow = max(0.03, fwidth(inside));
                    float inArrow = smoothstep(-aaArrow, aaArrow, inside);
                    float outline = smoothstep(-0.13 - aaArrow, -0.13 + aaArrow, inside);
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

                        // The atlas strip holds 8 icon + label cells. Each is drawn at one uniform scale in its own
                        // slot; stretching the whole strip across the screen made it about 2x too wide.
                        const float labelV0 = 0.0190, labelV1 = 0.0445; // label row in the atlas
                        const float iconV0 = 0.0830, iconV1 = 0.1265;   // icon row in the atlas
                        const float rowGap = 0.0080;
                        float atlasPerUvY = ((labelV1 - labelV0) + rowGap + (iconV1 - iconV0)) / ((_DockHeight - visStart) * 0.84);
                        float2 atlasScale = float2(atlasPerUvY * _ScreenAspect, atlasPerUvY);

                        float cell = min(7.0, floor(uv.x * 8.0));
                        float du = (uv.x - (cell + 0.5) * 0.125) * atlasScale.x;
                        float dv = (dockV - 0.08) * (_DockHeight - visStart) * atlasPerUvY;
                        float labelH = labelV1 - labelV0;
                        bool isLabel = dv < labelH + rowGap * 0.5;
                        float atlasV = isLabel ? labelV0 + dv : iconV0 + dv - labelH - rowGap;
                        bool inRow = isLabel ? (dv > 0.0 && atlasV < labelV1) : (atlasV > iconV0 && atlasV < iconV1);

                        half3 dockBg = half3(0.014h, 0.018h, 0.032h);
                        // Explicit gradients: atlas UVs jump between cells, which would pick a blurry mip at the seams
                        half3 dockSample = SAMPLE_TEXTURE2D_GRAD(_DockTex, sampler_DockTex,
                            float2(0.06836 + cell * 0.10986 + du, atlasV), ddx(uv) * atlasScale, ddy(uv) * atlasScale).rgb;
                        dockSample *= (inRow && abs(du) < 0.0535) ? 1.0h : 0.0h;
                        col = max(dockBg, dockSample * (half)(_Brightness * 1.15));

                        float destDist = abs(uv.x - 0.0625);
                        float activeUnder = exp(-destDist * destDist * 420.0) * smoothstep(0.28, 0.0, dockV);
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
