Shader "EndlessCarDriving/URP_VRIntroDarkMerge"
{
    Properties
    {
        _MainTex ("Video RenderTexture", 2D) = "black" {}
        _VoidColor ("VR Void Dark Color", Color) = (0.004, 0.008, 0.020, 1)
        _BlackCutLow ("Luma Black Cut Low", Range(0.0, 0.15)) = 0.018
        _BlackCutHigh ("Luma Black Cut High", Range(0.02, 0.35)) = 0.095
        _BlackSubtract ("Black Studio Floor Subtract", Range(0.0, 0.10)) = 0.015
        _FeatherLeftRight ("Side Edge Feather", Range(0.02, 0.35)) = 0.16
        _FeatherTop ("Top Edge Feather", Range(0.02, 0.35)) = 0.14
        _FeatherBottom ("Bottom Platform Blend", Range(0.01, 0.30)) = 0.10
        _EmissionBoost ("Luminous Glow Boost", Range(0.8, 3.0)) = 1.45
        _Contrast ("Dark Contrast Curve", Range(0.8, 1.6)) = 1.08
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
                    // Mirror vertically for glossy VR floor reflection anchored at the car base
                    uv.y = saturate(1.0 - uv.y * 0.65);
                }

                half3 rawRgb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb;

                // Cleanly erase Gemini corner watermark located at u~[0.887..0.924], v~[0.135..0.200]
                float2 wmDist = (uv - float2(0.905, 0.168)) / float2(0.036, 0.056);
                half wmMask = smoothstep(0.65h, 1.35h, (half)length(wmDist));
                rawRgb *= wmMask;

                // Subtract dim MP4 compression studio floor bias so pure black void merges invisibly
                half3 cleanRgb = max(half3(0, 0, 0), rawRgb - _BlackSubtract);
                half peak = max(cleanRgb.r, max(cleanRgb.g, cleanRgb.b));
                half luma = dot(cleanRgb, half3(0.299h, 0.587h, 0.114h));

                // Super-elliptical spatial feathering: removes ALL rectangular screen bounds in VR
                half fadeL = smoothstep(0.0h, _FeatherLeftRight, (half)IN.uv.x);
                half fadeR = smoothstep(0.0h, _FeatherLeftRight, (half)(1.0 - IN.uv.x));
                half fadeT = smoothstep(0.0h, _FeatherTop, (half)(1.0 - IN.uv.y));
                half fadeB = smoothstep(0.0h, _FeatherBottom, (half)IN.uv.y);

                // Radial outer stage oval envelope so corners dissolve softly into dark showroom mist
                float2 c = (IN.uv - 0.5) * float2(1.0, 1.05);
                half ovalFade = 1.0h - smoothstep(0.36h, 0.56h, (half)length(c));
                half edgeMask = saturate(fadeL * fadeR * fadeT * fadeB * lerp(0.55h, 1.0h, ovalFade));

                // Luma-key dark studio backdrop -> true 3D VR void + subtle metallic hood retention
                half darkKey = smoothstep(_BlackCutLow, _BlackCutHigh, max(peak, luma * 1.15h));

                half3 graded = pow(max(cleanRgb, half3(0.0001h, 0.0001h, 0.0001h)), _Contrast);
                half highlight = smoothstep(0.28h, 0.90h, peak);
                half3 finalRgb = graded * lerp(1.0h, _EmissionBoost, highlight);

                if (_IsFloorReflection > 0.5h)
                {
                    half reflFade = pow(smoothstep(0.95h, 0.05h, (half)IN.uv.y), 1.6h) * 0.12h;
                    half radialDeck = 1.0h - smoothstep(0.14h, 0.46h, (half)length(IN.uv - 0.5));
                    half aRefl = saturate(darkKey * reflFade * radialDeck * _MasterAlpha);
                    return half4(finalRgb * 0.60h, aRefl);
                }

                // Keep slightly soft dark veil only directly under the car silhouette while blending edges to zero
                half finalAlpha = saturate(darkKey * edgeMask * _MasterAlpha);
                finalRgb = lerp(_VoidColor.rgb, finalRgb, smoothstep(0.0h, 0.25h, peak));

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
