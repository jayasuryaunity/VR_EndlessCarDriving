Shader "UI/HUDCanopyNitroBarHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _NitroNorm ("Nitro Normalized", Range(0.0, 1.0)) = 0.88
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _FlowDir ("Flow Direction (-1 Drain, +1 Charge)", Range(-1.0, 1.0)) = 0.0
        _GlowIntensity ("HDR Glow", Range(0.2, 4.0)) = 1.45
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" "RenderPipeline"="UniversalPipeline" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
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
                float4 color       : COLOR;
                float2 uv          : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _NitroNorm;
                float _BoostActive;
                float _FlowDir;
                float _GlowIntensity;
            CBUFFER_END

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

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float2 uv = IN.uv;

                // Slanted coordinate space (10 crisp parallelograms with extra top/bottom padding for floating dust!)
                float skew = 0.085;
                float sx = (uv.x - (uv.y - 0.5) * skew - 0.045) / 0.90;
                float sy = (uv.y - 0.24) / 0.52;

                float4 outCol = float4(0, 0, 0, 0);

                // Delicate sparkling micro-particle dust hovering above, around, and beneath the slanted cells
                float2 dustGrid = float2(uv.x * 54.0 - _Time.y * (0.9 + _FlowDir * 2.8), uv.y * 14.0 + sin(uv.x * 16.0 + _Time.y) * 0.45);
                float2 gid = floor(dustGrid);
                float2 guv = frac(dustGrid) - 0.5;
                float rnd = hash21(gid);
                float dustOn = step(0.83 - 0.14 * _BoostActive, rnd);
                float twinkle = 0.45 + 0.55 * sin(_Time.y * (3.2 + rnd * 6.5) + rnd * 21.0);
                float dustDot = exp(-dot(guv, guv) * 28.0) * dustOn * twinkle * smoothstep(-0.08, 0.30, _NitroNorm - sx * 0.85);
                float edgeMask = smoothstep(0.0, 0.08, uv.x) * smoothstep(1.0, 0.92, uv.x) * smoothstep(0.0, 0.24, uv.y) * smoothstep(1.0, 0.76, uv.y);

                if (sx >= 0.0 && sx <= 1.0 && sy >= 0.0 && sy <= 1.0)
                {
                    float cellPos = sx * 10.0;
                    float cid = clamp(floor(cellPos), 0.0, 9.0);
                    float fx = frac(cellPos);

                    // Signed distance inside each slanted cell with aspect-matched 4-sided wireframe thickness
                    float dx = abs(fx - 0.5) - 0.37; // 0.74 cell width, 0.26 clean diagonal gap
                    float dy = (abs(sy - 0.5) - 0.45) * 1.05;
                    float cellDist = max(dx, dy);

                    float inside = 1.0 - smoothstep(-0.024, 0.014, cellDist);
                    float outline = exp(-pow(cellDist / 0.024, 2.0));

                    float cellNorm = (cid + 0.5) / 10.0;
                    float fillAmt = smoothstep(cellNorm - 0.08, cellNorm + 0.01, _NitroNorm);

                    // Radiant cyan-aqua gradient -> crisp glowing bright cyan-mint at tip (never dull grey-white)
                    float grad = saturate(cid / 9.0);
                    float3 cyanCell = lerp(float3(0.16, 0.82, 0.96), float3(0.56, 0.98, 1.00), pow(grad, 1.15));
                    float pulse = 1.0 + 0.22 * _BoostActive * sin(cid * 0.8 - _Time.y * 14.0)
                                + 0.18 * saturate(_FlowDir) * sin(cid * 0.9 + _Time.y * 10.0);

                    float3 litRgb = cyanCell * (_GlowIntensity * pulse);
                    float litAlpha = inside * 0.92;

                    // Unlit cells: clean razor-thin hollow cyan wireframe outline (matching cells 9 & 10 in ref!)
                    float3 emptyRgb = float3(0.26, 0.78, 0.94) * 0.95;
                    float emptyAlpha = saturate(outline * 0.72 + inside * 0.05);

                    outCol.rgb = lerp(emptyRgb, litRgb, fillAmt);
                    outCol.a = lerp(emptyAlpha, litAlpha, fillAmt);
                }

                // Composite soft ambient stardust sparkles cleanly around & over bar zone
                float3 dustRgb = float3(0.55, 0.97, 1.0) * (1.5 + 0.8 * _BoostActive);
                outCol.rgb += dustRgb * dustDot * edgeMask * 0.65;
                outCol.a = saturate(outCol.a + dustDot * edgeMask * 0.55) * IN.color.a;

                return half4(outCol.rgb, outCol.a);
            }
            ENDHLSL
        }
    }
}
