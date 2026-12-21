Shader "UI/LC500NitroBarHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        _NitroNorm ("Nitro Normalized", Range(0.0, 1.0)) = 0.88
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _FlowDir ("Flow Direction (-1 Drain, +1 Recharge)", Range(-1.0, 1.0)) = 0.0
        _GlowIntensity ("Glow Intensity", Range(0.2, 2.0)) = 1.05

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
            Name "LC500NitroBar"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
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
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _NitroNorm;
                float _BoostActive;
                float _FlowDir;
                float _GlowIntensity;
            CBUFFER_END

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float barParticles(float2 uv, float vel, float sxScale, float syScale)
            {
                float2 g = float2(uv.x * sxScale - _Time.y * vel, uv.y * syScale);
                float2 id = floor(g);
                float2 f = frac(g) - 0.5;
                float rnd = hash21(id);
                float hasDrop = step(0.56, rnd);
                float2 jitter = float2(rnd - 0.5, frac(rnd * 19.7) - 0.5) * 0.42;
                float rad = lerp(0.14, 0.26, frac(rnd * 27.3));
                float d = length((f - jitter) * float2(lerp(1.0, 0.55, _BoostActive), 1.0));
                return (1.0 - smoothstep(rad - 0.05, rad + 0.05, d)) * hasDrop;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                // Slanted forward parallelogram chevron capacitor bar (10 razor-sharp cells)
                float2 uv = IN.uv;
                float aaX = max(fwidth(uv.x), 0.003);
                float aaY = max(fwidth(uv.y), 0.015);

                // Vertical bounds with subtle outer glow margin
                float yIn = smoothstep(0.18 - aaY, 0.18 + aaY, uv.y) * (1.0 - smoothstep(0.82 - aaY, 0.82 + aaY, uv.y));
                float yGlow = exp(-pow(max(abs(uv.y - 0.5) - 0.30, 0.0) / 0.14, 2.0));

                // Slant X proportionally with (uv.y - 0.5) for crisp angled telemetry cells (////)
                float sx = uv.x - (uv.y - 0.5) * 0.085;
                float numCells = 10.0;
                float margin = 0.05;
                float spanX = (sx - margin) / (1.0 - 2.0 * margin);

                float xRange = smoothstep(0.0 - aaX, 0.0 + aaX, spanX) * (1.0 - smoothstep(1.0 - aaX, 1.0 + aaX, spanX));
                float cellSpace = spanX * numCells;
                float cellIdx = floor(clamp(cellSpace, 0.0, numCells - 0.001));
                float cellF = frac(cellSpace);
                float cellGap = smoothstep(0.11, 0.17, cellF) * (1.0 - smoothstep(0.83, 0.89, cellF));

                float cellMask = yIn * xRange * cellGap;
                float cellNorm = (cellIdx + 0.5) / numCells;
                float lit = smoothstep(cellNorm - 0.03, cellNorm, _NitroNorm);

                // Subtle smooth top highlight & cyan mist + liquid flow particles inside cells!
                float sheen = 0.84 + 0.16 * uv.y;
                float activeGlow = yGlow * smoothstep(-0.02, 0.04, spanX) * (1.0 - smoothstep(_NitroNorm - 0.02, _NitroNorm + 0.04, spanX)) * 0.32;

                float flowVel = _BoostActive > 0.1 ? -3.4 : (_FlowDir > 0.05 ? 1.45 : (_FlowDir < -0.05 ? -1.8 : 0.35));
                float bp1 = barParticles(uv, flowVel, 16.0, 3.2);
                float bp2 = barParticles(uv + float2(0.31, 0.17), flowVel * 1.4, 24.0, 4.4);
                float bubbleGlow = (bp1 * 0.72 + bp2 * 0.52) * lit * cellMask;

                half3 cyanCol = lerp(half3(0.20, 0.80, 1.00), half3(0.20, 0.95, 0.88), saturate((half)_FlowDir));
                cyanCol = lerp(cyanCol, half3(0.68, 0.96, 1.00), (half)_BoostActive);
                half3 dimCol = half3(0.08, 0.17, 0.27);
                half3 cellCol = lerp(dimCol, cyanCol * (half)(1.08 + 0.20 * _BoostActive), (half)lit) * (half)sheen
                              + half3(0.84, 0.98, 1.00) * (half)(bubbleGlow * (0.60 + 0.40 * max(abs(_FlowDir), _BoostActive)));

                half3 finalRgb = cyanCol * (half)(activeGlow * _GlowIntensity) * (1.0h - (half)cellMask) + cellCol * (half)cellMask;
                half finalAlpha = saturate((half)activeGlow * 0.65h * (1.0h - (half)cellMask) + (half)(cellMask * lerp(0.58, 0.98, lit)));

                return half4(finalRgb * IN.color.rgb, finalAlpha * IN.color.a);
            }
            ENDHLSL
        }
    }
}
