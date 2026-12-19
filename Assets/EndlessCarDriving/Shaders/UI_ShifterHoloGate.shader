Shader "EndlessCarDriving/UI_ShifterHoloGate"
{
    Properties
    {
        _BaseHoloColor ("Idle Holo Cyan", Color) = (0.20, 0.82, 1.0, 0.85)
        _ActiveColor ("Active Mode Color", Color) = (0.35, 0.95, 1.0, 1.0)
        _ActiveMode ("Active Mode (0=P,1=R,2=N,3=D,4=M)", Float) = 2.0
        _HighlightBoost ("Hover/Grab Boost", Range(0.5, 3.0)) = 1.25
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

            // Solid filled triangle arrowhead SDF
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

            // Rounded 90-degree corner path from (0,0) -> (corner.x, 0) -> (corner.x, endY)
            float sdRoundedElbow(float2 p, float2 startPt, float2 cornerPt, float2 endPt, float r)
            {
                float2 d1 = normalize(cornerPt - startPt);
                float2 d2 = normalize(endPt - cornerPt);
                float2 p1 = cornerPt - d1 * r;
                float2 p2 = cornerPt + d2 * r;
                float2 center = p1 + d2 * r;

                float ds = min(sdSegment(p, startPt, p1), sdSegment(p, p2, endPt));
                // Quarter-arc check
                float2 rel = p - center;
                bool inArc = (dot(rel, -d2) >= 0.0) && (dot(rel, d1) >= 0.0);
                float da = inArc ? abs(length(rel) - r) : 99.0;
                return min(ds, da);
            }

            half strokeWithGlow(float d, float w)
            {
                half core = (half)(1.0 - smoothstep(w * 0.6, w * 1.3, d));
                half glow = (half)exp(-max(0.0, d) * 32.0) * 0.65h;
                return saturate(core + glow);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv - 0.5;
                // Strictly stay inside black R-N-D-M window (margins around edge)
                float edgeMask = (1.0 - smoothstep(0.42, 0.49, abs(p.x))) * (1.0 - smoothstep(0.42, 0.49, abs(p.y)));

                float lx = -0.24;
                float rx = +0.24;
                float rad = 0.09;

                // R: curved elbow up-left
                float dR = min(sdRoundedElbow(p, float2(-0.04, 0.03), float2(lx, 0.03), float2(lx, +0.28), rad),
                               sdFilledArrow(p, float2(lx, +0.35), float2(0.0, 1.0), 0.085, 0.055));

                // N: crisp left arrow
                float dN = min(sdSegment(p, float2(-0.04, 0.0), float2(lx - 0.04, 0.0)),
                               sdFilledArrow(p, float2(lx - 0.11, 0.0), float2(-1.0, 0.0), 0.085, 0.055));

                // D: curved elbow down-left
                float dD = min(sdRoundedElbow(p, float2(-0.04, -0.03), float2(lx, -0.03), float2(lx, -0.28), rad),
                               sdFilledArrow(p, float2(lx, -0.35), float2(0.0, -1.0), 0.085, 0.055));

                // M bridge + up/down rounded elbows
                float dMBase = min(sdSegment(p, float2(0.04, 0.0), float2(rx - 0.02, 0.0)),
                                   sdFilledArrow(p, float2(rx + 0.05, 0.0), float2(1.0, 0.0), 0.080, 0.050));
                float dMUp = min(sdRoundedElbow(p, float2(0.04, 0.03), float2(rx, 0.03), float2(rx, +0.27), rad),
                                 sdFilledArrow(p, float2(rx, +0.34), float2(0.0, 1.0), 0.080, 0.050));
                float dMDn = min(sdRoundedElbow(p, float2(0.04, -0.03), float2(rx, -0.03), float2(rx, -0.27), rad),
                                 sdFilledArrow(p, float2(rx, -0.34), float2(0.0, -1.0), 0.080, 0.050));
                float dM = min(dMBase, min(dMUp, dMDn));

                float w = 0.016;
                half mR = strokeWithGlow(dR, w);
                half mN = strokeWithGlow(dN, w);
                half mD = strokeWithGlow(dD, w);
                half mM = strokeWithGlow(dM, w);

                int mode = (int)round(_ActiveMode);
                half actR = mode == 1 ? 1.0h : 0.30h;
                half actN = (mode == 2 || mode == 0) ? 0.95h : 0.30h;
                half actD = mode == 3 ? 1.0h : 0.30h;
                half actM = mode == 4 ? 1.0h : 0.30h;

                half pulse = (half)(0.85 + 0.15 * sin(_Pulse * 4.0));

                half3 cR = lerp(_BaseHoloColor.rgb, _ActiveColor.rgb, mode == 1 ? 1.0h : 0.0h) * actR;
                half3 cN = lerp(_BaseHoloColor.rgb, _ActiveColor.rgb, (mode == 2 || mode == 0) ? 1.0h : 0.0h) * actN;
                half3 cD = lerp(_BaseHoloColor.rgb, _ActiveColor.rgb, mode == 3 ? 1.0h : 0.0h) * actD;
                half3 cM = lerp(_BaseHoloColor.rgb, _ActiveColor.rgb, mode == 4 ? 1.0h : 0.0h) * actM;

                half3 rgb = (cR * mR + cN * mN + cD * mD + cM * mM) * _HighlightBoost * pulse;
                half alpha = saturate(max(max(mR * actR, mN * actN), max(mD * actD, mM * actM)) * _BaseHoloColor.a * _HighlightBoost * (half)edgeMask);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
