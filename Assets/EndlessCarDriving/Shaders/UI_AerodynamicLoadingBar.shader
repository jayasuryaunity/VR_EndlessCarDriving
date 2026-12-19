Shader "EndlessCarDriving/UI_AerodynamicLoadingBar"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Progress ("Load Progress", Range(0.0, 1.0)) = 0.85
        _Aspect ("Rect Aspect (W/H)", Float) = 5.75
        _CyanColor ("Electric Cyan", Color) = (0.16, 0.88, 1.0, 1)
        _AmberColor ("Hot Amber", Color) = (1.0, 0.62, 0.14, 1)
        _CarbonColor ("Carbon Channel", Color) = (0.048, 0.064, 0.086, 0.98)
        _ChromeLight ("Chrome Specular", Color) = (0.82, 0.90, 0.98, 1)
        _ChromeDark ("Chrome Shadow", Color) = (0.24, 0.32, 0.42, 1)
        _GlowIntensity ("Glow Intensity", Range(0.5, 3.5)) = 1.65
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "AerodynamicLoadingBar"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Progress;
                float _Aspect;
                half4 _CyanColor;
                half4 _AmberColor;
                half4 _CarbonColor;
                half4 _ChromeLight;
                half4 _ChromeDark;
                half _GlowIntensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.texcoord;
                OUT.color = (half4)IN.color * _Color;
                return OUT;
            }

            float sdSkewedBox(float2 p, float2 halfSize, float skew, float radius)
            {
                float2 q = float2(p.x - p.y * skew, p.y);
                float2 d = abs(q) - halfSize + radius;
                return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0) - radius;
            }

            float hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;
                // y in [-0.5, 0.5], x in [-0.5*Aspect, 0.5*Aspect]
                float2 p = float2((uv.x - 0.5) * _Aspect, uv.y - 0.5);

                // Bar occupies inner portion so streaks & glow fit cleanly inside the same quad without clipping
                float barHalfW = _Aspect * 0.36;
                float skew = 0.52;

                // Iconic stepped top-left aerodynamic shoulder (smooth angled step-down around x = -0.35 * barHalfW)
                float stepProfile = 1.0 - smoothstep(-barHalfW * 0.52, -barHalfW * 0.18, p.x - p.y * skew);
                float topExtend = stepProfile * 0.068;

                // Outer silhouette SDF (with top-left raised shoulder)
                float2 outerCenter = float2(p.x, p.y - topExtend * 0.5);
                float2 outerHalf = float2(barHalfW, 0.195 + topExtend * 0.5);
                float dOuter = sdSkewedBox(outerCenter, outerHalf, skew, 0.036);

                // Recessed carbon-fiber inset (inside the brushed metal rim)
                float2 carbonCenter = float2(p.x, p.y - topExtend * 0.45);
                float2 carbonHalf = float2(barHalfW - 0.026, 0.168 + topExtend * 0.42);
                float dCarbon = sdSkewedBox(carbonCenter, carbonHalf, skew, 0.028);

                // Inner glowing cyan capsule around the progress fill
                float2 innerHalf = float2(barHalfW - 0.085, 0.108);
                float dInner = sdSkewedBox(p, innerHalf, skew, 0.022);

                float aa = 0.008;
                half outerMask = (half)(1.0 - smoothstep(-aa, aa, dOuter));
                half carbonMask = (half)(1.0 - smoothstep(-aa, aa, dCarbon));
                half innerMask = (half)(1.0 - smoothstep(-aa, aa, dInner));

                // 1. Brushed aluminum/chrome outer metallic bezel
                float brushed = 0.88 + 0.12 * sin(p.x * 16.0 + p.y * 80.0);
                half chromeGrad = smoothstep(-0.22h, 0.24h, (half)p.y);
                half3 metalCol = lerp(_ChromeDark.rgb, _ChromeLight.rgb, chromeGrad) * (half)brushed;
                // Crisp outer specular rim highlight
                half outerSpec = (half)exp(-pow(dOuter / 0.009, 2.0));
                metalCol += _ChromeLight.rgb * outerSpec * 0.55h;

                // 2. Dark diagonal carbon-fiber channel between outer metal & inner cyan capsule
                float2 weaveUv = float2(p.x * 38.0 + p.y * 38.0, p.x * 38.0 - p.y * 38.0);
                float weave = sin(weaveUv.x) * sin(weaveUv.y);
                half3 carbonCol = _CarbonColor.rgb * (0.72h + 0.34h * (half)weave);
                // Inner carbon shadow edge
                half carbonRim = (half)exp(-pow(dCarbon / 0.008, 2.0));
                carbonCol += _ChromeDark.rgb * carbonRim * 0.45h;

                // 3. Electric cyan glowing inner outline around progress capsule
                half cyanFrame = (half)exp(-pow(dInner / 0.011, 2.0));
                half3 frameRgb = lerp(metalCol, carbonCol, carbonMask) + _CyanColor.rgb * cyanFrame * 0.95h;

                // 4. Progress track [0..1]
                float skewedX = (p.x - p.y * skew) / ((barHalfW - 0.085) * 2.0) + 0.5;
                float trackU = saturate(skewedX);

                // Distinct chevrons (>>>) across the track
                float chevronCount = 16.0;
                float chevCoord = trackU * chevronCount - abs(p.y) * 2.2;
                float chevCell = frac(chevCoord);
                half chevGap = (half)(smoothstep(0.06, 0.15, chevCell) * (1.0 - smoothstep(0.84, 0.93, chevCell)));
                half chevBevel = (half)(0.74 + 0.26 * smoothstep(0.20, 0.80, chevCell));

                half prog = clamp(_Progress, 0.001h, 1.0h);
                half fillMask = (half)(1.0 - smoothstep(prog - 0.009, prog + 0.009, (half)trackU));

                // Left ~55% smooth glowing cyan glass core -> ~25% cyan chevrons -> ~18% amber chevrons
                half chevStart = max(0.0h, prog - 0.42h);
                half chevFade = smoothstep(chevStart, chevStart + 0.10h, (half)trackU);
                half amberZone = smoothstep(max(0.0h, prog - 0.19h), max(0.01h, prog - 0.08h), (half)trackU);

                // Fine diagonal aerodynamic scanlines inside the smooth cyan tube
                float diagLines = 0.90 + 0.10 * sin((trackU * 110.0 - p.y * 22.0) - _Time.y * 3.5);
                half tubeEdgeGlow = (half)exp(-pow((abs(p.y) - 0.088) / 0.018, 2.0));
                half3 smoothCyan = (_CyanColor.rgb * 0.68h + half3(0.55h, 0.96h, 1.0h) * tubeEdgeGlow * 0.55h)
                                 * (half)diagLines * _GlowIntensity;

                half3 cyanChevs = (_CyanColor.rgb * 0.95h + half3(0.35h, 0.75h, 0.95h) * 0.25h) * chevBevel * _GlowIntensity;
                half3 amberChevs = _AmberColor.rgb * chevBevel * (_GlowIntensity * 1.15h);

                half3 filledCol = lerp(smoothCyan, cyanChevs, chevFade);
                filledCol = lerp(filledCol, amberChevs, amberZone);
                filledCol *= lerp(1.0h, chevGap, chevFade * 0.94h);

                // Bright energy hotspot right at leading progress edge
                half headGlow = (half)exp(-pow((trackU - (float)prog) / 0.024, 2.0)) * step(0.02h, prog) * step(prog, 0.99h);
                filledCol += half3(1.0h, 0.94h, 0.78h) * headGlow * 1.10h;

                // Dark recessed unfilled chevrons
                half3 emptyChevs = half3(0.042h, 0.062h, 0.092h) * chevBevel * lerp(0.30h, 1.0h, chevGap);
                half3 trackRgb = lerp(emptyChevs, filledCol, fillMask);

                // Combine housing + inner progress track
                half3 barRgb = lerp(frameRgb, trackRgb, innerMask);
                half barAlpha = outerMask * _CarbonColor.a;

                // 5. Tight razor-sharp horizontal speed streaks & subtle dust sparks hugging the bar (exact Image 2 look!)
                float pulseT = _Time.y * 2.4;
                // Left horizontal cyan jet flare
                float leftFlare = exp(-pow((p.y + 0.01) / 0.024, 2.0)) * smoothstep(-barHalfW * 1.42, -barHalfW * 0.72, p.x) * (1.0 - smoothstep(-barHalfW * 0.72, 0.0, p.x));
                // Left top orange thin speed streak
                float leftAmber = exp(-pow((p.y - 0.115) / 0.008, 2.0)) * smoothstep(-barHalfW * 1.35, -barHalfW * 0.65, p.x) * (1.0 - smoothstep(-barHalfW * 0.55, 0.1, p.x));

                // Top & bottom rail thin flying streaks
                float streakTopR = exp(-pow((p.y - 0.255) / 0.007, 2.0)) * smoothstep(-0.3, 0.85, p.x) * (1.0 - smoothstep(0.85, barHalfW * 0.95, p.x));
                float dotTopR = exp(-pow(length(float2(p.x - barHalfW * 0.72, p.y - 0.255)) / 0.022, 2.0));

                float streakBotL = exp(-pow((p.y + 0.255) / 0.007, 2.0)) * smoothstep(-barHalfW * 1.25, -barHalfW * 0.82, p.x) * (1.0 - smoothstep(-barHalfW * 0.75, -barHalfW * 0.45, p.x));
                float streakBotR = exp(-pow((p.y + 0.255) / 0.007, 2.0)) * smoothstep(0.15, barHalfW * 0.78, p.x) * (1.0 - smoothstep(barHalfW * 0.78, barHalfW * 0.92, p.x));
                float dotBotR = exp(-pow(length(float2(p.x - barHalfW * 0.75, p.y + 0.255)) / 0.022, 2.0));

                // Subtle soft cyan outer aura behind the housing
                half outerAura = (half)exp(-max(0.0, dOuter) * 14.0) * (1.0h - outerMask) * 0.28h;

                // Soft pinpoint micro-sparks near the bottom/left edges
                float2 grid = floor(float2(p.x * 14.0, p.y * 14.0));
                float2 fpos = frac(float2(p.x * 14.0, p.y * 14.0)) - 0.5;
                float rnd = hash12(grid);
                float spark = step(0.91, rnd) * exp(-dot(fpos, fpos) * 55.0) * (0.55 + 0.45 * sin(pulseT * 1.8 + rnd * 20.0));
                float sparkZone = smoothstep(0.45, 0.15, abs(p.y)) * (1.0 - outerMask);

                half3 streakRgb = _CyanColor.rgb * (half)(leftFlare * 1.35 + streakBotL * 1.2 + outerAura)
                                + _AmberColor.rgb * (half)(leftAmber * 1.25 + streakTopR * 1.15 + dotTopR * 1.4 + streakBotR * 1.15 + dotBotR * 1.4)
                                + lerp(_CyanColor.rgb, _AmberColor.rgb, (half)frac(rnd * 7.3)) * (half)(spark * sparkZone * 1.2);

                half streakAlpha = saturate((half)(leftFlare * 0.85 + leftAmber * 0.8 + streakTopR + dotTopR + streakBotL + streakBotR + dotBotR + outerAura + spark * sparkZone));

                half3 finalRgb = barRgb * barAlpha + streakRgb * (1.0h - barAlpha * 0.85h);
                half finalAlpha = saturate(barAlpha + streakAlpha) * IN.color.a;

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
