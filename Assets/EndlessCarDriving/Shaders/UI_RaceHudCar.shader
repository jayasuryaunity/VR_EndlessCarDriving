// The small car on the race HUD track: a picture of the real car, with its paint in a separate
// texture so that it takes the colour the player has chosen. Without that texture it draws the HUD's
// lines. The gain makes up for the tone mapping, which turns plain white into grey.
Shader "UI/RaceHudCar"
{
    Properties
    {
        [PerRendererData] _MainTex ("Car without paint", 2D) = "white" {}
        _PaintTex ("Light on the paint", 2D) = "black" {}
        _Paint ("Paint", Color) = (1,1,1,1)
        _Gain ("Gain", Range(1, 4)) = 1.25
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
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
                half4 color       : COLOR;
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

            TEXTURE2D(_MainTex);  SAMPLER(sampler_MainTex);
            TEXTURE2D(_PaintTex); SAMPLER(sampler_PaintTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Paint;
                half _Gain;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half4 car = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half light = SAMPLE_TEXTURE2D(_PaintTex, sampler_PaintTex, IN.uv).r;
                // The little floor keeps a black car visible on the dark glass
                half3 rgb = car.rgb * _Gain + light * (_Paint.rgb * 1.2 + 0.02);
                return half4(rgb * IN.color.rgb, car.a * IN.color.a);
            }
            ENDHLSL
        }
    }
}
