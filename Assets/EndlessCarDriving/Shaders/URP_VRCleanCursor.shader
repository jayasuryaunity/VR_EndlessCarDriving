Shader "EndlessCarDriving/URP_VRCleanCursor"
{
    Properties
    {
        _Color ("Color", Color) = (0.28, 0.76, 0.92, 0.85)
        _OutlineColor ("Outline Color", Color) = (0.10, 0.22, 0.30, 0.90)
        _Radius ("Radius", Float) = 0.5
        _OutlineThickness ("Outline Thickness", Float) = 0.06
        _MaxLdr ("Max Linear Brightness", Range(0.1, 0.85)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+58"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CleanRayCursor"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _OutlineColor;
                float _Radius;
                float _OutlineThickness;
                half _MaxLdr;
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

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 centered = IN.uv - float2(0.5, 0.5);
                float dist = length(centered);
                float aa = max(fwidth(dist), 0.015);

                float radius = clamp(_Radius, 0.05, 0.5);
                float outerEdge = 1.0 - smoothstep(radius - aa, radius + aa, dist);
                float innerRadius = max(radius - clamp(_OutlineThickness, 0.01, 0.25), 0.0);
                float innerFill = 1.0 - smoothstep(innerRadius - aa, innerRadius + aa, dist);

                // Safe LDR cap prevents RayInteractorCursorVisual's runtime white override from triggering Bloom
                half3 safeFill = min(_Color.rgb, half3(_MaxLdr, _MaxLdr, _MaxLdr));
                half3 safeOutline = min(_OutlineColor.rgb, half3(_MaxLdr, _MaxLdr, _MaxLdr));
                half3 finalRgb = lerp(safeOutline, safeFill, (half)innerFill);
                half finalAlpha = lerp(_OutlineColor.a, _Color.a, (half)innerFill) * (half)outerEdge;

                return half4(max(finalRgb, half3(0, 0, 0)), saturate(finalAlpha));
            }
            ENDHLSL
        }
    }
}
