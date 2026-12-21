Shader "EndlessCarDriving/UI_ShifterHoloBracket"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _HoloColor ("Primary Holo Cyan", Color) = (0.30, 0.90, 1.0, 1.0)
        _Aspect ("Rect Aspect (W/H)", Float) = 1.643
        _GlowIntensity ("Optical Glow Strength", Range(0.2, 2.5)) = 1.32
        _FlowSpeed ("Light Flow Speed", Range(0.1, 2.5)) = 0.68
        _Pulse ("Pulse Phase", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+20"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "ShifterHoloBracket"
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
                half4 _HoloColor;
                float _Aspect;
                half _GlowIntensity;
                float _FlowSpeed;
                float _Pulse;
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

            float sdSegmentParam(float2 p, float2 a, float2 b, out float t)
            {
                float2 pa = p - a, ba = b - a;
                t = clamp(dot(pa, ba) / max(1e-5, dot(ba, ba)), 0.0, 1.0);
                return length(pa - ba * t);
            }

            float sdSegment(float2 p, float2 a, float2 b)
            {
                float dummy;
                return sdSegmentParam(p, a, b, dummy);
            }

            float sdQuarterArcParam(float2 p, float2 center, float r, float2 quadSign, out float angle01, bool clockwiseToStart)
            {
                float2 rel = p - center;
                bool inQuad = (rel.x * quadSign.x >= 0.0) && (rel.y * quadSign.y >= 0.0);
                float a = atan2(abs(rel.y), max(1e-5, abs(rel.x))); // 0 at horizontal axis -> PI/2 at vertical axis
                float frac01 = saturate(a / 1.5707963);
                angle01 = clockwiseToStart ? (1.0 - frac01) : frac01;
                return inQuad ? abs(length(rel) - r) : 99.0;
            }

            float sdFilledArrow(float2 p, float2 tip, float2 dir, float len, float halfW)
            {
                float2 q = p - tip;
                float2 perp = float2(-dir.y, dir.x);
                float x = -dot(q, dir);
                float y = abs(dot(q, perp));
                float dBase = max(x - len, -x);
                float slope = (y * len - x * halfW) / sqrt(len * len + halfW * halfW);
                return max(dBase, slope);
            }

            // Smooth, non-patchy two-lobe Gaussian optical glow (zero sharp cusps or blotches)
            void EvalCleanGlow(float d, float sigmaInner, float sigmaOuter, out half core, out half aura)
            {
                half aa = max((half)fwidth(d) * 1.15h, 0.0020h);
                core = (half)(1.0 - smoothstep(-aa, aa, d));
                float posD = max(0.0, d);
                float g1 = exp(-(posD * posD) / (sigmaInner * sigmaInner));
                float g2 = exp(-(posD * posD) / (sigmaOuter * sigmaOuter));
                aura = (half)(g1 * 0.42 + g2 * 0.16);
            }

            float CircularPulseDist(float s, float center)
            {
                float diff = abs(s - center);
                return min(diff, 1.0 - diff);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = float2((IN.uv.x - 0.5) * _Aspect, IN.uv.y - 0.5);
                float phaseTime = (_Pulse > 0.001) ? _Pulse : _Time.y;

                // Smoothly keep all glow well inside canvas quad perimeter
                half canvasBoundsFade = (half)(
                    smoothstep(0.0, 0.055, IN.uv.x) * smoothstep(0.0, 0.055, 1.0 - IN.uv.x) *
                    smoothstep(0.0, 0.055, IN.uv.y) * smoothstep(0.0, 0.055, 1.0 - IN.uv.y));

                // 1. Crisp Glowing Brackets [   ]
                float bx = 0.225;
                float byTop = 0.365;
                float byBot = 0.145;
                float bArm = 0.046;

                float dBrk = sdSegment(p, float2(-bx, byBot), float2(-bx, byTop));
                dBrk = min(dBrk, sdSegment(p, float2(-bx, byTop), float2(-bx + bArm, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(-bx, byBot), float2(-bx + bArm, byBot)));
                dBrk = min(dBrk, sdSegment(p, float2(bx, byBot), float2(bx, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(bx, byTop), float2(bx - bArm, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(bx, byBot), float2(bx - bArm, byBot)));

                half brkCore, brkAura;
                EvalCleanGlow(dBrk - 0.0055, 0.011, 0.026, brkCore, brkAura);

                // 2. Seamless C1-continuous S-curve ribbon + true arc-length coordinate s in [0..1]
                float r = 0.058;
                float xLeft = -0.205;
                float xRight = 0.015;
                float yMid = -0.225;

                float t1, t2, t3, t4, t5;
                // Seg 1: Vertical rise (-0.205, -0.395) -> (-0.205, yMid - r) [len ~ 0.112]
                float d1 = sdSegmentParam(p, float2(xLeft, -0.395), float2(xLeft, yMid - r), t1);
                // Seg 2: Elbow 1 center (-0.205 + r, yMid - r), quad (-1, +1), goes from a=0 (left) -> a=pi/2 (up) [len ~ 0.091]
                float d2 = sdQuarterArcParam(p, float2(xLeft + r, yMid - r), r, float2(-1.0, 1.0), t2, false);
                // Seg 3: Horiz bridge (xLeft + r, yMid) -> (xRight - r, yMid) [len ~ 0.104]
                float d3 = sdSegmentParam(p, float2(xLeft + r, yMid), float2(xRight - r, yMid), t3);
                // Seg 4: Elbow 2 center (xRight - r, yMid + r), quad (+1, -1), goes from a=pi/2 (down) -> a=0 (right) [len ~ 0.091]
                float d4 = sdQuarterArcParam(p, float2(xRight - r, yMid + r), r, float2(1.0, -1.0), t4, true);
                // Seg 5: Upper stem + arrowhead base -> tip [len ~ 0.147]
                float d5 = sdSegmentParam(p, float2(xRight, yMid + r), float2(xRight, -0.020), t5);

                float dStemSeg = sdSegment(p, float2(xRight, yMid + r), float2(xRight, -0.072));
                float dStem = min(min(d1, d2), min(d3, min(d4, dStemSeg))) - 0.0112;
                float dHead = sdFilledArrow(p, float2(xRight, -0.020), float2(0.0, 1.0), 0.058, 0.042);
                float dArr = min(dStem, dHead);

                // Pick arc-length s from nearest centerline piece for seamless directional flow around curves
                float L1 = 0.112, L2 = 0.091, L3 = 0.104, L4 = 0.091, L5 = 0.147;
                float LTotal = L1 + L2 + L3 + L4 + L5;
                float bestD = d1;
                float sLen = t1 * L1;
                if (d2 < bestD) { bestD = d2; sLen = L1 + t2 * L2; }
                if (d3 < bestD) { bestD = d3; sLen = L1 + L2 + t3 * L3; }
                if (d4 < bestD) { bestD = d4; sLen = L1 + L2 + L3 + t4 * L4; }
                if (d5 < bestD) { bestD = d5; sLen = L1 + L2 + L3 + L4 + t5 * L5; }
                float s = saturate(sLen / LTotal);

                half arrCore, arrAura;
                EvalCleanGlow(dArr, 0.014, 0.032, arrCore, arrAura);

                // Smooth unidirectional traveling photon wave along arc-length s (tail -> curve -> arrowhead)
                float headPos = frac(phaseTime * _FlowSpeed);
                float dPulse = CircularPulseDist(s, headPos);
                half flowWave = (half)exp(-(dPulse * dPulse) / (0.14 * 0.14));
                half headBoost = smoothstep(0.76h, 1.0h, (half)s) * flowWave * 0.35h;

                half tailFade = smoothstep(-0.405h, -0.295h, (half)p.y);
                half baseLift = lerp(0.78h, 1.0h, (half)s);

                // Smooth inner core + white-hot flowing photon crest without patchy mid-bands
                half3 coreColor = lerp(_HoloColor.rgb, half3(0.92h, 0.99h, 1.0h), saturate(0.28h + flowWave * 0.65h));
                half3 haloColor = lerp(_HoloColor.rgb, half3(0.70h, 0.95h, 1.0h), flowWave * 0.40h);

                half coreLum = (1.10h + flowWave * 0.58h + headBoost) * _GlowIntensity;
                half auraLum = (0.72h + flowWave * 0.55h) * _GlowIntensity;

                half3 arrRgb = (coreColor * arrCore * coreLum + haloColor * arrAura * auraLum) * baseLift;
                half arrAlpha = saturate(arrCore * 0.96h + arrAura * (0.85h + flowWave * 0.35h)) * tailFade;

                // 3. Clean Glowing Callout Leader Line
                float2 c0 = float2(0.095, -0.285);
                float2 c1 = float2(0.225, -0.172);
                float2 c2 = float2(0.730, -0.172);
                float dCall = min(sdSegment(p, c0, c1), sdSegment(p, c1, c2)) - 0.0036;
                float dDot = length(p - c0) - 0.011;
                half callCore, callAura;
                EvalCleanGlow(min(dCall, dDot), 0.009, 0.022, callCore, callAura);

                // Subtle idle shimmer across bracket & callout matching S-arrow glass quality
                half brkLum = _GlowIntensity * (1.02h);
                half3 brkCol = lerp(_HoloColor.rgb, half3(0.84h, 0.98h, 1.0h), 0.18h);
                half3 uiRgb = brkCol * (brkCore * 1.08h + brkAura * 0.85h) * brkLum
                            + _HoloColor.rgb * (callCore * 1.04h + callAura * 0.80h) * _GlowIntensity;

                half3 rgb = uiRgb + arrRgb;
                half alpha = saturate((brkCore + brkAura + arrAlpha + callCore + callAura) * canvasBoundsFade) * IN.color.a;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
