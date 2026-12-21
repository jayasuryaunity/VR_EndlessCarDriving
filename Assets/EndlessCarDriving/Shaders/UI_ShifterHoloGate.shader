Shader "EndlessCarDriving/UI_ShifterHoloGate"
{
    Properties
    {
        _BaseHoloColor ("Idle Holo Cyan", Color) = (0.28, 0.86, 1.0, 0.92)
        _ActiveColor ("Active Mode Color", Color) = (0.35, 0.96, 1.0, 1.0)
        _ActiveMode ("Active Mode (0=P,1=R,2=N,3=D,4=M)", Float) = 2.0
        _HighlightBoost ("Hover/Grab Boost", Range(0.5, 2.2)) = 1.25
        _GlowIntensity ("Optical Glow Strength", Range(0.2, 2.5)) = 1.28
        _Pulse ("Time Pulse", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+15"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "ShifterHoloGate"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseHoloColor;
                half4 _ActiveColor;
                float _ActiveMode;
                half _HighlightBoost;
                half _GlowIntensity;
                float _Pulse;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            float sdSegment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a, ba = b - a;
                float h = clamp(dot(pa, ba) / max(1e-5, dot(ba, ba)), 0.0, 1.0);
                return length(pa - ba * h);
            }

            float sdQuarterArc(float2 p, float2 center, float r, float2 quadSign)
            {
                float2 rel = p - center;
                bool inQuad = (rel.x * quadSign.x >= 0.0) && (rel.y * quadSign.y >= 0.0);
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

            // Two-lobe Gaussian glow with smooth fwidth anti-aliasing (zero blotchy blur)
            void EvalCleanGateGlow(float d, out half core, out half aura)
            {
                half aa = max((half)fwidth(d) * 1.15h, 0.0022h);
                core = (half)(1.0 - smoothstep(-aa, aa, d));
                float posD = max(0.0, d);
                float g1 = exp(-(posD * posD) / (0.014 * 0.014));
                float g2 = exp(-(posD * posD) / (0.032 * 0.032));
                aura = (half)(g1 * 0.38 + g2 * 0.14);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv - 0.5;
                float phaseTime = (_Pulse > 0.001) ? _Pulse : _Time.y;

                // Keep all glow safely inside silver bezel margins
                half borderFade = (half)(
                    (1.0 - smoothstep(0.41, 0.48, abs(p.x))) *
                    (1.0 - smoothstep(0.41, 0.48, abs(p.y))));
                half centerCollarFade = (half)smoothstep(0.025, 0.075, length(p));

                float w = 0.0095;
                float rad = 0.068;
                float lx = -0.23;
                float rx = 0.23;

                // R: top-left C1 elbow + arrow
                float dRPath = min(
                    sdSegment(p, float2(-0.070, 0.032), float2(lx + rad, 0.032)),
                    min(sdQuarterArc(p, float2(lx + rad, 0.032 + rad), rad, float2(-1.0, -1.0)),
                        sdSegment(p, float2(lx, 0.032 + rad), float2(lx, 0.245)))) - w;
                float dR = min(dRPath, sdFilledArrow(p, float2(lx, 0.305), float2(0.0, 1.0), 0.064, 0.038));

                // N: center-left crisp arrow
                float dN = min(
                    sdSegment(p, float2(-0.070, 0.0), float2(-0.275, 0.0)) - w,
                    sdFilledArrow(p, float2(-0.335, 0.0), float2(-1.0, 0.0), 0.064, 0.038));

                // D: bottom-left C1 elbow + arrow
                float dDPath = min(
                    sdSegment(p, float2(-0.070, -0.032), float2(lx + rad, -0.032)),
                    min(sdQuarterArc(p, float2(lx + rad, -0.032 - rad), rad, float2(-1.0, 1.0)),
                        sdSegment(p, float2(lx, -0.032 - rad), float2(lx, -0.245)))) - w;
                float dD = min(dDPath, sdFilledArrow(p, float2(lx, -0.305), float2(0.0, -1.0), 0.064, 0.038));

                // M: center-right + sequential (+) / (-) arrows
                float dMCenter = min(
                    sdSegment(p, float2(0.070, 0.0), float2(0.275, 0.0)) - w,
                    sdFilledArrow(p, float2(0.335, 0.0), float2(1.0, 0.0), 0.064, 0.038));
                float dMUp = min(
                    sdSegment(p, float2(rx, 0.080), float2(rx, 0.245)) - w,
                    sdFilledArrow(p, float2(rx, 0.305), float2(0.0, 1.0), 0.064, 0.038));
                float dMDn = min(
                    sdSegment(p, float2(rx, -0.080), float2(rx, -0.245)) - w,
                    sdFilledArrow(p, float2(rx, -0.305), float2(0.0, -1.0), 0.064, 0.038));
                float dM = min(dMCenter, min(dMUp, dMDn));

                // Evaluate unified idle SDF first so idle intersections never double-brighten
                int mode = (int)round(_ActiveMode);
                float dIdle = 99.0;
                if (mode != 1) dIdle = min(dIdle, dR);
                if (mode != 2 && mode != 0) dIdle = min(dIdle, dN);
                if (mode != 3) dIdle = min(dIdle, dD);
                if (mode != 4) dIdle = min(dIdle, dM);

                float dActive = (mode == 1) ? dR : ((mode == 3) ? dD : ((mode == 4) ? dM : dN));

                half idleCore, idleAura;
                EvalCleanGateGlow(dIdle, idleCore, idleAura);

                half actCore, actAura;
                EvalCleanGateGlow(dActive, actCore, actAura);

                // Subtle gentle radial outward pulse on the active gate arrow
                half actPulse = (half)(0.94 + 0.08 * sin(phaseTime * 2.6 - length(p) * 8.0));
                half boost = clamp(_HighlightBoost, 0.90h, 1.38h) * _GlowIntensity;

                half3 idleRgb = _BaseHoloColor.rgb * (idleCore * 0.48h + idleAura * 0.32h);
                half idleAlpha = (idleCore * 0.45h + idleAura * 0.30h);

                half3 activeCoreTint = lerp(_ActiveColor.rgb, half3(0.92h, 0.99h, 1.0h), 0.38h);
                half3 actRgb = (activeCoreTint * actCore * 1.15h + _ActiveColor.rgb * actAura * 0.92h) * boost * actPulse;
                half actAlpha = saturate(actCore * 0.98h + actAura * 0.90h);

                // Cleanly composite active glowing path over unified idle paths without muddy additive blotches
                half3 outRgb = lerp(idleRgb, actRgb, saturate(actCore + actAura * 0.95h));
                half outAlpha = saturate(max(idleAlpha, actAlpha) * _BaseHoloColor.a * borderFade * centerCollarFade);

                return half4(outRgb, outAlpha);
            }
            ENDHLSL
        }
    }
}
