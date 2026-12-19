Shader "EndlessCarDriving/URP_VRIntroDarkMerge"
{
    Properties
    {
        _MainTex ("Video RenderTexture", 2D) = "black" {}
        _VoidColor ("VR Void Dark Color", Color) = (0.004, 0.007, 0.014, 1)
        _FloorBlendColor ("Studio Gray Floor Tint", Color) = (0.065, 0.070, 0.080, 1)
        _BlackCutLow ("Luma Black Cut Low", Range(0.0, 0.10)) = 0.001
        _BlackCutHigh ("Luma Black Cut High", Range(0.005, 0.25)) = 0.018
        _BlackSubtract ("Studio Floor Subtract", Range(0.0, 0.05)) = 0.002
        _FeatherLeftRight ("Side Edge Feather", Range(0.02, 0.35)) = 0.14
        _FeatherTop ("Top Edge Feather", Range(0.02, 0.35)) = 0.12
        _FeatherBottom ("Bottom Platform Blend", Range(0.01, 0.30)) = 0.055
        _EmissionBoost ("Highlight Boost", Range(0.8, 2.0)) = 1.08
        _Contrast ("Contrast Curve", Range(0.8, 1.4)) = 1.00
        _MasterAlpha ("Fade Alpha", Range(0.0, 1.0)) = 1.0
        _IsFloorReflection ("Floor Reflection Mode (0/1)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "VRIntroDarkMerge"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _VoidColor;
                half4 _FloorBlendColor;
                half _BlackCutLow;
                half _BlackCutHigh;
                half _BlackSubtract;
                half _FeatherLeftRight;
                half _FeatherTop;
                half _FeatherBottom;
                half _EmissionBoost;
                half _Contrast;
                half _MasterAlpha;
                half _IsFloorReflection;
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
                float2 uv = IN.uv;
                if (_IsFloorReflection > 0.5h)
                {
                    // Reflect only the lower car headlights & bumper near the floor (avoid logo clutter under HUD)
                    uv.y = saturate(0.42 - uv.y * 0.38);
                }

                half3 rawRgb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb;

                // Cleanly remove Gemini corner watermark at bottom-right
                float2 wmDist = (uv - float2(0.905, 0.168)) / float2(0.036, 0.056);
                half wmMask = smoothstep(0.65h, 1.35h, (half)length(wmDist));
                rawRgb *= wmMask;

                half3 cleanRgb = max(half3(0, 0, 0), rawRgb - _BlackSubtract);
                half peak = max(cleanRgb.r, max(cleanRgb.g, cleanRgb.b));
                half luma = dot(cleanRgb, half3(0.299h, 0.587h, 0.114h));

                // Smooth outer edge feathering so rectangular video bounds vanish in VR
                half fadeL = smoothstep(0.0h, _FeatherLeftRight, (half)IN.uv.x);
                half fadeR = smoothstep(0.0h, _FeatherLeftRight, (half)(1.0 - IN.uv.x));
                half fadeT = smoothstep(0.0h, _FeatherTop, (half)(1.0 - IN.uv.y));
                half fadeB = smoothstep(0.0h, _FeatherBottom, (half)IN.uv.y);

                float2 c = (IN.uv - float2(0.5, 0.46)) * float2(1.0, 1.05);
                half radialDist = (half)length(c);
                half ovalFade = 1.0h - smoothstep(0.38h, 0.54h, radialDist);
                half edgeMask = saturate(fadeL * fadeR * fadeT * fadeB * lerp(0.50h, 1.0h, ovalFade));

                // Keep central car + logo silhouette completely intact; only key pure black void outside
                half centerKeep = 1.0h - smoothstep(0.26h, 0.44h, radialDist);
                half darkKey = max(centerKeep, smoothstep(_BlackCutLow, _BlackCutHigh, max(peak, luma * 1.25h)));

                half3 graded = pow(max(cleanRgb, half3(0.0001h, 0.0001h, 0.0001h)), _Contrast);
                half highlight = smoothstep(0.35h, 0.92h, peak);
                half3 finalRgb = graded * lerp(1.0h, _EmissionBoost, highlight);

                if (_IsFloorReflection > 0.5h)
                {
                    half reflFade = pow(smoothstep(0.95h, 0.05h, (half)IN.uv.y), 1.8h) * 0.11h;
                    half radialDeck = 1.0h - smoothstep(0.14h, 0.45h, (half)length(IN.uv - 0.5));
                    half aRefl = saturate(smoothstep(0.03h, 0.18h, peak) * reflFade * radialDeck * _MasterAlpha);
                    return half4(finalRgb * 0.55h, aRefl);
                }

                // Softly blend outer bottom region toward studio gray floor tone for seamless VR floor merge
                half floorZone = (1.0h - smoothstep(0.0h, 0.28h, (half)IN.uv.y)) * (1.0h - centerKeep);
                finalRgb = lerp(finalRgb, max(finalRgb, _FloorBlendColor.rgb), floorZone * 0.45h);

                half finalAlpha = saturate(darkKey * edgeMask * _MasterAlpha);
                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
