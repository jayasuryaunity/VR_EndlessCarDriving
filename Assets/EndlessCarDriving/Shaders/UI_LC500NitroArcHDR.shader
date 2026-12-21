Shader "UI/LC500NitroArcHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        _NitroNorm ("Nitro Normalized", Range(0.0, 1.0)) = 0.88
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _FlowDir ("Flow Direction (-1 Drain, +1 Recharge)", Range(-1.0, 1.0)) = 0.0
        _GlowIntensity ("Outer Rim Glow Intensity", Range(0.2, 2.0)) = 1.08

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "RenderPipeline"="UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            Name "LC500NitroArc"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color        : COLOR;
                float2 uv          : TEXCOORD0;
                float3 localPos    : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _NitroNorm;
                float _BoostActive;
                float _FlowDir;
                float _GlowIntensity;
                float4 _ClipRect;
            CBUFFER_END

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float arcParticles(float tArc, float rArc, float vel, float scaleT, float scaleR)
            {
                float2 g = float2(tArc * scaleT - _Time.y * vel, rArc * scaleR);
                float2 id = floor(g);
                float2 f = frac(g) - 0.5;
                float rnd = hash21(id);
                float hasDrop = step(0.55, rnd);
                float2 jitter = float2(rnd - 0.5, frac(rnd * 17.3) - 0.5) * 0.42;
                float rad = lerp(0.14, 0.28, frac(rnd * 29.1));
                float d = length((f - jitter) * float2(lerp(1.0, 0.58, _BoostActive), 1.0));
                return (1.0 - smoothstep(rad - 0.06, rad + 0.05, d)) * hasDrop;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.localPos = IN.positionOS.xyz;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                // Overlay quad spans 680 x 512 in cluster pixel units centered on gauge (0, 0)
                // Map UV [0..1] to cluster pixel space p in [-340..340, -256..256]
                float2 p = float2((IN.uv.x - 0.5) * 680.0, (IN.uv.y - 0.5) * 512.0);
                float r = length(p);

                // Clockwise angle from 12 o'clock (+Y): left side spans roughly -140 deg (bottom-left) to -40 deg (top-left)
                // Use standard polar around 9 o'clock (-X): theta = atan2(p.y, -p.x) in radians [-pi..pi]
                // 9 o'clock = 0 rad; top-left 10:30 = +44.5 deg; bottom-left 7:30 = -44.5 deg (mirror-matched to Right Temp/Fuel Arc!)
                float theta = atan2(p.y, -p.x);
                float maxSpan = 0.7766715; // 44.5 degrees each side -> 89 degree sleek symmetric arc
                float tNorm = (theta + maxSpan) / (2.0 * maxSpan); // 0 at bottom -> 1 at top

                float aaR = max(fwidth(r), 0.75);
                float aaT = max(fwidth(theta), 0.004);

                // Angular gate mask (0 outside -44.5..+44.5 deg, only draw on left hemisphere)
                float onLeftSide = step(0.0, -p.x);
                float arcAngMask = onLeftSide * smoothstep(-maxSpan - aaT, -maxSpan + aaT, theta) * (1.0 - smoothstep(maxSpan - aaT, maxSpan + aaT, theta));

                // 1) Smooth clean inner cyan bezel halo strictly OUTSIDE the r=234 bezel ring (keeps center dial deep obsidian OLED black!)
                float innerBezelDist = abs(r - 234.0);
                float innerBezelLine = exp(-pow(innerBezelDist / 1.6, 2.0)) * 0.44 * smoothstep(230.0, 233.0, r);
                float innerBezelHalo = exp(-pow(max(r - 234.0, 0.0) / 11.0, 2.0)) * 0.09 * smoothstep(232.0, 235.0, r);

                // 2) Sleek Inner track arc rail (r = 239.0) & Outer frame rail (r = 268.0) matching Pic 2 proportion
                float railInner = exp(-pow(abs(r - 239.0) / 1.4, 2.0)) * arcAngMask;
                float railOuter = exp(-pow(abs(r - 268.0) / 1.5, 2.0)) * arcAngMask;

                // End-cap horizontal/angled cyan ticks at top (+maxSpan) and bottom (-maxSpan)
                float dEndTop = abs(theta - maxSpan);
                float dEndBot = abs(theta + maxSpan);
                float radialBand = smoothstep(235.5, 238.5, r) * (1.0 - smoothstep(271.5, 275.0, r));
                float endCaps = onLeftSide * radialBand * (exp(-pow(dEndTop / 0.011, 2.0)) + exp(-pow(dEndBot / 0.011, 2.0)));

                // Smooth non-patchy outer halo extending gently outside outer cyan frame rail
                float dOutside = r - 268.0;
                float softOuterMist = exp(-pow(dOutside / 10.0, 2.0)) * step(-2.0, dOutside) * arcAngMask * 0.22;
                float activeZoneGlow = exp(-pow(abs(r - 253.5) / 15.0, 2.0)) * arcAngMask * step(tNorm, _NitroNorm) * (0.18 + 0.16 * _BoostActive);

                // 3) Concentric segmented N2O fill blocks (r = 243.0..263.5, 20 smooth crisp arc cells) with live Liquid Wave & Particles!
                float barBand = smoothstep(243.0 - aaR, 243.0 + aaR, r) * (1.0 - smoothstep(263.5 - aaR, 263.5 + aaR, r));
                float segCount = 20.0;
                float segPhase = frac(saturate(tNorm) * segCount);
                float segIdx = floor(saturate(tNorm) * segCount);
                float segCenterNorm = (segIdx + 0.5) / segCount;
                float segGap = smoothstep(0.08, 0.16, segPhase) * (1.0 - smoothstep(0.84, 0.92, segPhase));
                float cellMask = barBand * segGap * arcAngMask;

                float rFrac = saturate((r - 243.0) / 20.5);
                // Rippling liquid level along meniscus
                float wave = sin(rFrac * 8.0 + _Time.y * (4.0 + 7.5 * _BoostActive)) * lerp(0.006, 0.018, max(abs(_FlowDir), _BoostActive));
                float cellLit = smoothstep(segCenterNorm - 0.025, segCenterNorm, saturate(_NitroNorm + wave));
                float cellBevel = 0.80 + 0.20 * sin(rFrac * 3.14159265);

                // Flowing liquid micro-particles inside arc: rise upward (+vel) when recharging, surge downward (-vel) when boosting!
                float flowVel = _BoostActive > 0.1 ? -3.2 : (_FlowDir > 0.05 ? 1.55 : (_FlowDir < -0.05 ? -1.8 : 0.35));
                float pA = arcParticles(tNorm, rFrac, flowVel, 28.0, 3.2);
                float pB = arcParticles(tNorm + 0.41, rFrac + 0.23, flowVel * 1.35, 38.0, 4.5);
                float bubbleGlow = (pA * 0.72 + pB * 0.52) * cellLit * cellMask;

                half3 cyanCore = lerp(half3(0.14, 0.78, 1.00), half3(0.18, 0.92, 0.88), saturate((half)_FlowDir));
                cyanCore = lerp(cyanCore, half3(0.55, 0.95, 1.00), (half)_BoostActive);
                half3 cyanBright = half3(0.80, 0.98, 1.00);
                half3 dimTrack = half3(0.05, 0.13, 0.21);

                half3 rgb = half3(0, 0, 0);
                half alpha = 0;

                // Accumulate bezel ring & rails cleanly (premultiplied-friendly)
                half rimGlow = (half)((innerBezelLine + innerBezelHalo) + (railInner * 0.85 + railOuter * 0.92 + endCaps * 0.95 + softOuterMist + activeZoneGlow)) * (half)_GlowIntensity;
                rgb += cyanCore * rimGlow;
                alpha = max(alpha, saturate(rimGlow * 0.85h));

                // Segmented N2O cells + sparkling liquid micro-bubbles
                half3 litCol = lerp(cyanCore, cyanBright, (half)(0.32 + 0.35 * _BoostActive)) * (half)(cellBevel * (1.06 + 0.22 * _BoostActive))
                             + cyanBright * (half)(bubbleGlow * (0.65 + 0.35 * max(abs(_FlowDir), _BoostActive)));
                half3 unlitCol = dimTrack * (half)cellBevel;
                half3 segRgb = lerp(unlitCol, litCol, (half)cellLit);
                half segAlpha = (half)(cellMask * lerp(0.55, 0.97, cellLit));

                rgb = rgb * (1.0h - segAlpha) + segRgb * segAlpha;
                alpha = saturate(alpha * (1.0h - segAlpha) + segAlpha);

                half4 outCol = half4(rgb * IN.color.rgb, alpha * IN.color.a);
                return outCol;
            }
            ENDHLSL
        }
    }
}
