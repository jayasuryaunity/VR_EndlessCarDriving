// Dark ring around the view while driving fast or turning. The mesh gives the angle from straight ahead in uv.x.
Shader "EndlessCarDriving/ComfortVignette"
{
    Properties
    {
        _Edge ("Clear until / dark from (degrees)", Vector) = (30, 52, 0, 0)
        _Strength ("Strength", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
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
                float angle : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _Edge;
                half _Strength;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.angle = IN.uv.x;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return half4(0.004h, 0.006h, 0.010h, (half)smoothstep(_Edge.x, _Edge.y, IN.angle) * _Strength);
            }
            ENDHLSL
        }
    }
}