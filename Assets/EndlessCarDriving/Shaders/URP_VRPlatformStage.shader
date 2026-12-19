Shader "EndlessCarDriving/URP_VRPlatformStage"
{
    Properties
    {
        _BaseColor ("Studio Gray Floor Color", Color) = (0.115, 0.122, 0.138, 1)
        _CenterSheenColor ("Center Soft Light Tint", Color) = (0.185, 0.195, 0.215, 1)
        _OuterFadeColor ("Horizon Void Color", Color) = (0.004, 0.007, 0.015, 0)
        _CenterFalloff ("Center Light Radius", Range(0.15, 0.95)) = 0.58
        _EdgeFadeStart ("VR Merge Fade Start", Range(0.20, 0.85)) = 0.42
        _EdgeFadeEnd ("VR Merge Fade End", Range(0.50, 1.0)) = 0.96
        _Pulse ("Pulse Phase", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "VRPlatformStage"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _CenterSheenColor;
                half4 _OuterFadeColor;
                half _CenterFalloff;
                half _EdgeFadeStart;
                half _EdgeFadeEnd;
                half _Pulse;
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
                float2 p = (IN.uv - 0.5) * 2.0;
                half r = (half)length(p);

                // Smooth radial fade into the dark VR void with zero hard edges or rings
                half deckAlpha = 1.0h - smoothstep(_EdgeFadeStart, _EdgeFadeEnd, r);

                // Soft overhead studio light pool on satin gray floor matching the intro video
                half centerPool = pow(saturate(1.0h - r / max(0.05h, _CenterFalloff)), 1.6h);
                half3 studioGray = lerp(_BaseColor.rgb, _CenterSheenColor.rgb, centerPool);

                // Subtle micro-dither to prevent 8-bit/VR color banding across dark gray gradient
                half dither = (frac(sin(dot(IN.uv * 512.0, float2(12.9898, 78.233))) * 43758.5453) - 0.5) * 0.004h;
                half3 outRgb = lerp(_OuterFadeColor.rgb, max(half3(0, 0, 0), studioGray + dither), deckAlpha);

                return half4(outRgb, saturate(deckAlpha));
            }
            ENDHLSL
        }
    }
}
