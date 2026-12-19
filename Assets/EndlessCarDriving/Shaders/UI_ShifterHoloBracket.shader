Shader "EndlessCarDriving/UI_ShifterHoloBracket"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _HoloColor ("Primary Holo Cyan", Color) = (0.30, 0.90, 1.0, 1.0)
        _Aspect ("Rect Aspect (W/H)", Float) = 1.45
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

            float sdSegment(float2 p, float2 a, float2 b)
            {
                float2 pa = p - a, ba = b - a;
                float h = clamp(dot(pa, ba) / max(1e-5, dot(ba, ba)), 0.0, 1.0);
                return length(pa - ba * h);
            }

            float sdRoundedElbow(float2 p, float2 startPt, float2 cornerPt, float2 endPt, float r)
            {
                float2 d1 = normalize(cornerPt - startPt);
                float2 d2 = normalize(endPt - cornerPt);
                float2 p1 = cornerPt - d1 * r;
                float2 p2 = cornerPt + d2 * r;
                float2 center = p1 + d2 * r;

                float ds = min(sdSegment(p, startPt, p1), sdSegment(p, p2, endPt));
                float2 rel = p - center;
                bool inArc = (dot(rel, -d2) >= 0.0) && (dot(rel, d1) >= 0.0);
                float da = inArc ? abs(length(rel) - r) : 99.0;
                return min(ds, da);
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

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = float2((IN.uv.x - 0.5) * _Aspect, IN.uv.y - 0.5);

                // 1. Sleek glowing cyan corner brackets [   ] around [ M4 ]
                float bx = 0.24;
                float byTop = 0.37;
                float byBot = 0.14;
                float bArm = 0.048;

                float dBrk = sdSegment(p, float2(-bx, byBot), float2(-bx, byTop));
                dBrk = min(dBrk, sdSegment(p, float2(-bx, byTop), float2(-bx + bArm, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(-bx, byBot), float2(-bx + bArm, byBot)));

                dBrk = min(dBrk, sdSegment(p, float2(bx, byBot), float2(bx, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(bx, byTop), float2(bx - bArm, byTop)));
                dBrk = min(dBrk, sdSegment(p, float2(bx, byBot), float2(bx - bArm, byBot)));

                half brkCore = (half)(1.0 - smoothstep(0.0035, 0.0075, dBrk));
                half brkGlow = (half)exp(-max(0.0, dBrk) * 52.0) * 0.72h;

                // 2. Smooth 3D volumetric rounded-S ribbon arrow rising from shifter gate
                float r = 0.065;
                float dS1 = sdRoundedElbow(p, float2(-0.22, -0.45), float2(-0.22, -0.23), float2(0.02, -0.23), r);
                float dS2 = sdRoundedElbow(p, float2(-0.10, -0.23), float2(0.02, -0.23), float2(0.02, -0.055), r);
                float dStem = min(dS1, dS2);
                float dHead = sdFilledArrow(p, float2(0.02, 0.015), float2(0.0, 1.0), 0.080, 0.065);
                float dArr = min(dStem - 0.016, dHead);

                // Volumetric 3D ribbon shading: bright cyan-white core + translucent body + soft glow halo
                half arrBody = (half)(1.0 - smoothstep(-0.004, 0.006, dArr));
                half arrCore = (half)(1.0 - smoothstep(-0.008, 0.002, min(dStem - 0.005, dHead + 0.012)));
                half arrGlow = (half)exp(-max(0.0, dArr) * 28.0) * 0.80h;

                // Smooth fade upward from the bottom gate tail + animated energy sheen
                half tailFade = smoothstep(-0.48h, -0.26h, (half)p.y);
                half verticalGradient = lerp(0.45h, 1.0h, smoothstep(-0.42h, 0.0h, (half)p.y));
                half flow = (half)(0.85 + 0.22 * sin(p.y * 16.0 - _Pulse * 4.5));

                half3 arrRgb = lerp(_HoloColor.rgb, half3(0.88h, 0.98h, 1.0h), arrCore * 0.72h)
                             * (arrBody * 1.15h + arrGlow) * verticalGradient * flow;
                half arrAlpha = (arrBody * 0.85h + arrGlow * 0.75h) * tailFade;

                // 3. Clean angled callout leader line completely clear of text
                float2 c0 = float2(0.09, -0.35);
                float2 c1 = float2(0.24, -0.18);
                float2 c2 = float2(0.64, -0.18);
                float dCall = min(sdSegment(p, c0, c1), sdSegment(p, c1, c2));
                float dDot = length(p - c0) - 0.013;
                half callMask = max((half)(1.0 - smoothstep(0.0025, 0.006, dCall)), (half)(1.0 - smoothstep(0.0, 0.005, dDot)));
                half callGlow = (half)exp(-max(0.0, dCall) * 65.0) * 0.40h;

                half3 rgb = _HoloColor.rgb * (brkCore * 1.40h + brkGlow + callMask * 1.10h + callGlow) + arrRgb;
                half alpha = saturate(brkCore + brkGlow + arrAlpha + callMask + callGlow) * IN.color.a;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
