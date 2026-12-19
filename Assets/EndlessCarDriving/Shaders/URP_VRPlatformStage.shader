Shader "EndlessCarDriving/URP_VRPlatformStage"
{
    Properties
    {
        _BaseColor ("Obsidian Platform Color", Color) = (0.015, 0.020, 0.032, 1)
        _OuterFadeColor ("Horizon Void Color", Color) = (0.003, 0.006, 0.016, 0)
        _RingColor ("Cyan Accent Ring Color", Color) = (0.14, 0.78, 1.0, 1)
        _WarmRingColor ("Gold Inner Accent Color", Color) = (1.0, 0.58, 0.16, 1)
        _RingIntensity ("Ring Glow Intensity", Range(0.0, 3.0)) = 1.45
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
                half4 _OuterFadeColor;
                half4 _RingColor;
                half4 _WarmRingColor;
                half _RingIntensity;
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
                float r = length(p);
                float angle = atan2(p.y, p.x);

                // Smooth obsidian radial deck tapering invisibly into dark void at r -> 0.96
                half deckAlpha = 1.0h - smoothstep(0.62h, 0.98h, (half)r);

                // Subtle brushed radial showroom floor sheen
                half floorSheen = (1.0h - smoothstep(0.0h, 0.72h, (half)r)) * 0.45h;
                half3 deckRgb = lerp(_OuterFadeColor.rgb, _BaseColor.rgb * (1.0h + floorSheen), deckAlpha);

                // Concentric precision turntable rings anchored around showroom stage
                half ringOuter = exp(-pow(((half)r - 0.62h) / 0.0085h, 2.0h));
                half ringMid   = exp(-pow(((half)r - 0.46h) / 0.0055h, 2.0h));
                half ringInner = exp(-pow(((half)r - 0.30h) / 0.0045h, 2.0h));

                // Subtle radial tick marks around turntable perimeter
                half tickWave = smoothstep(0.92h, 0.99h, (half)cos(angle * 36.0));
                half tickBand = exp(-pow(((half)r - 0.54h) / 0.018h, 2.0h)) * tickWave * 0.45h;

                half shimmer = 0.85h + 0.15h * sin(_Pulse * 2.0h + (half)r * 8.0h);
                half3 glowCol = _RingColor.rgb * (ringOuter * 0.95h + ringInner * 0.45h + tickBand) * _RingIntensity * shimmer
                              + _WarmRingColor.rgb * (ringMid * 0.55h) * _RingIntensity;

                // Dark ambient fog reflection pool
                half3 outRgb = deckRgb + glowCol;
                return half4(outRgb, saturate(deckAlpha));
            }
            ENDHLSL
        }
    }
}
