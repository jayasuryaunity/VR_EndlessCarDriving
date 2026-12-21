Shader "UI/HUDLiquidNitroBarHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        _NitroNorm ("Nitro Normalized", Range(0.0, 1.0)) = 0.88
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _FlowDir ("Flow Direction (-1 Drain, +1 Recharge)", Range(-1.0, 1.0)) = 0.0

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
            Name "HUDLiquidNitroBar"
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
            CBUFFER_END

            float roundedBoxSDF(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // Razor-sharp procedural liquid bubble/particle layers (zero noise patchiness!)
            float liquidParticles(float2 uv, float speedDir, float timeVal, float scaleX, float scaleY)
            {
                float2 g = float2(uv.x * scaleX - timeVal * speedDir, uv.y * scaleY);
                float2 id = floor(g);
                float2 f = frac(g) - 0.5;
                float rnd = hash21(id);
                // Only ~40% of cells host a crisp glowing micro-bubble
                float hasDrop = step(0.58, rnd);
                float2 jitter = float2(rnd - 0.5, frac(rnd * 17.3) - 0.5) * 0.45;
                float radius = lerp(0.11, 0.24, frac(rnd * 31.7));
                // Gently elongate horizontally when surging quickly
                float2 df = (f - jitter) * float2(lerp(1.0, 0.55, _BoostActive), 1.0);
                float d = length(df);
                float dotMask = 1.0 - smoothstep(radius - 0.05, radius + 0.04, d);
                return dotMask * hasDrop;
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

                // Capsule dimensions inside UV [0..1]
                float2 centered = IN.uv - 0.5;
                // Aspect ratio ~ 4:1 (220x54)
                float2 p = centered * float2(4.0, 1.0);
                float sdf = roundedBoxSDF(p, float2(1.88, 0.36), 0.18);
                float aa = max(fwidth(sdf), 0.012);

                float insideOuter = 1.0 - smoothstep(-aa, aa, sdf);
                float insideLiquid = 1.0 - smoothstep(-0.04 - aa, -0.04 + aa, sdf);

                // Dark sapphire glass vessel & crisp rim outline + gentle smooth outer glow
                float rimLine = exp(-pow(abs(sdf) / 0.018, 2.0));
                float outerGlow = exp(-pow(max(sdf, 0.0) / 0.075, 2.0)) * (0.35 + 0.25 * _BoostActive);

                // Live liquid fill level along X (0..1) with animated vertical wave meniscus!
                float pad = 0.055;
                float uFill = saturate((IN.uv.x - pad) / (1.0 - 2.0 * pad));
                float waveAmp = lerp(0.008, 0.022, max(abs(_FlowDir), _BoostActive));
                float waveFreq = lerp(10.0, 18.0, _BoostActive);
                float wave = sin(IN.uv.y * waveFreq + _Time.y * (3.5 + 8.0 * _BoostActive)) * waveAmp;
                float fillEdge = _NitroNorm + wave * step(0.02, _NitroNorm) * step(_NitroNorm, 0.985);
                float liquidFill = (1.0 - smoothstep(fillEdge - 0.016, fillEdge + 0.012, uFill)) * insideLiquid * step(0.005, _NitroNorm);
                float meniscusLine = exp(-pow((uFill - fillEdge) / 0.016, 2.0)) * insideLiquid * step(0.015, _NitroNorm) * step(_NitroNorm, 0.985);

                // Liquid flow velocity for particles:
                // Boosting (_FlowDir < 0 / _BoostActive > 0): fast surging cyan-ice particles draining left (-3.2x speed)!
                // Recharging (_FlowDir > 0): bright sparkling bubbles flowing right (+1.4x speed) refilling the capsule!
                float flowVel = _BoostActive > 0.1 ? -3.4 : (_FlowDir > 0.05 ? 1.45 : (_FlowDir < -0.05 ? -1.8 : 0.35));
                float p1 = liquidParticles(IN.uv, flowVel, _Time.y, 18.0, 4.5);
                float p2 = liquidParticles(IN.uv + float2(0.37, 0.19), flowVel * 1.35, _Time.y, 26.0, 6.2);
                float particleGlow = (p1 * 0.75 + p2 * 0.55) * liquidFill;

                // Subtle fluid highlight & depth gradient across tube height (specular glass tube feel)
                float tubeShade = 0.72 + 0.28 * sin(IN.uv.y * 3.14159265);
                float topGlassSheen = exp(-pow((IN.uv.y - 0.76) / 0.055, 2.0)) * insideOuter * 0.22;

                half3 vesselRgb = half3(0.03, 0.09, 0.16) * (half)insideOuter;
                half vesselAlpha = (half)(insideOuter * 0.68);

                // Liquid hue shifts slightly emerald-cyan when recharging & vibrant electric cyan when boosting so bright bubbles pop!
                half3 rechargeTint = half3(0.10, 0.78, 0.82);
                half3 normalLiquid = half3(0.05, 0.56, 0.94);
                half3 boostLiquid  = half3(0.14, 0.78, 1.00);
                half3 liqBase = lerp(normalLiquid, rechargeTint, saturate((half)_FlowDir));
                liqBase = lerp(liqBase, boostLiquid, (half)_BoostActive);

                half3 liqCol = liqBase * (half)tubeShade * (1.0h + (half)(_BoostActive * 0.14))
                             + half3(0.88, 0.99, 1.00) * (half)(particleGlow * (0.85 + 0.35 * max(abs(_FlowDir), _BoostActive)) + meniscusLine * 0.75);

                half3 rimCol = lerp(half3(0.30, 0.86, 1.00), half3(0.70, 0.97, 1.00), (half)_BoostActive);

                // Premultiplied compositing
                half3 rgb = vesselRgb * vesselAlpha;
                half alpha = vesselAlpha;

                half la = (half)(liquidFill * 0.92);
                rgb = rgb * (1.0h - la) + liqCol * la;
                alpha = saturate(alpha * (1.0h - la) + la);

                half rimPower = (half)(rimLine * 0.88 + outerGlow + topGlassSheen);
                rgb += rimCol * rimPower;
                alpha = saturate(alpha + rimPower * 0.75h);

                return half4(rgb * IN.color.rgb, alpha * IN.color.a);
            }
            ENDHLSL
        }
    }
}
