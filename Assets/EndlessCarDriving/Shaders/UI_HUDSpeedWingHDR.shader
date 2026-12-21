Shader "UI/HUDSpeedWingHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Accent Color", Color) = (0.28, 0.92, 1.0, 1.0)
        _GlassTint ("Feathered Glass Tint", Color) = (0.28, 0.78, 0.94, 0.10)
        _GlowIntensity ("Glow Intensity", Range(0.2, 3.0)) = 1.42
        _LeftSlope ("Left Edge Slope", Float) = 0.08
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
                float4 _GlassTint;
                float _GlowIntensity;
                float _LeftSlope;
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

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float2 uv = IN.uv;

                // Left edge matches PillarRPMBar's top-right lean cleanly via _LeftSlope!
                float leftEdgeU = clamp(0.03 + _LeftSlope * uv.y, 0.01, 0.35);
                float relX = saturate((uv.x - leftEdgeU) / max(1.0 - leftEdgeU, 0.001));

                // Ultra-delicate frosted icy optical halo fading effortlessly into open sky (zero cloudy rectangle!)
                float leftSoft = smoothstep(0.0, 0.025, relX);
                float horizFade = leftSoft * pow(smoothstep(0.74, 0.08, relX), 1.50);
                float vertFade = smoothstep(0.04, 0.22, uv.y) * smoothstep(0.96, 0.80, uv.y);
                float glass = horizFade * vertFade;

                // Razor-crisp Concept 1 top & bottom feathered horizontal hairlines projecting out off A-pillar rim
                float lineMask = smoothstep(0.0, 0.02, relX) * smoothstep(0.72, 0.05, relX);
                float topLine = exp(-pow((uv.y - 0.90) / 0.0060, 2.0)) * lineMask * 0.96;
                float botLine = exp(-pow((uv.y - 0.07) / 0.0055, 2.0)) * lineMask * 0.82;

                float lines = saturate(topLine + botLine);
                float3 frostedRgb = float3(0.32, 0.78, 0.96);
                float alpha = saturate(glass * _GlassTint.a + lines * 0.90) * IN.color.a;
                float3 rgb = lerp(frostedRgb, IN.color.rgb * _GlowIntensity, saturate(lines / max(alpha, 0.001)));

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
