Shader "UI/HUDGearBracketHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Bracket Color", Color) = (0.28, 0.95, 0.72, 1.0)
        _GlassTint ("Inner Glass Tint", Color) = (0.015, 0.06, 0.09, 0.24)
        _GlowIntensity ("Glow Intensity", Range(0.2, 3.5)) = 1.40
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
                float2 p = IN.uv - 0.5;
                float ax = abs(p.x);
                float ay = abs(p.y);

                // Concept 1 45-degree chamfered open double-brackets (( D7 )) wrapping top/bottom cleanly without horizontal bars
                float chamfer = ax + 0.44 * max(0.0, ay - 0.14);
                float yMask = smoothstep(0.47, 0.36, ay);

                float innerLine = exp(-pow((chamfer - 0.345) / 0.012, 2.0)) * yMask * 1.05;
                float outerLine = exp(-pow((chamfer - 0.402) / 0.0095, 2.0)) * smoothstep(0.41, 0.24, ay) * 0.82;

                float fill = (1.0 - smoothstep(0.30, 0.345, chamfer)) * smoothstep(0.43, 0.30, ay) * 0.24;
                float3 glowCol = IN.color.rgb * _GlowIntensity;
                float rimAlpha = saturate(innerLine + outerLine);

                float outAlpha = saturate(fill * _GlassTint.a + rimAlpha) * IN.color.a;
                float3 frostedCenter = float3(0.20, 0.68, 0.86);
                float3 outRgb = lerp(frostedCenter, glowCol, saturate(rimAlpha / max(outAlpha, 0.001)));

                return half4(outRgb, outAlpha);
            }
            ENDHLSL
        }
    }
}
