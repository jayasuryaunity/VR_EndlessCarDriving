Shader "EndlessCarDriving/URP_VRHandClean"
{
    Properties
    {
        _ColorTop ("Top Color", Color) = (0.18, 0.25, 0.33, 1.0)
        _ColorBottom ("Bottom Color", Color) = (0.09, 0.13, 0.18, 1.0)
        _FresnelColor ("Rim Color", Color) = (0.24, 0.54, 0.68, 1.0)
        _RimIntensity ("Rim Intensity", Range(0.0, 1.0)) = 0.42
        _FresnelPower ("Fresnel Power", Range(0.25, 6.0)) = 2.4
        _Opacity ("Opacity", Range(0.0, 1.0)) = 0.84
        _WristFade ("Wrist Fade", Range(0.0, 1.0)) = 0.42
        _MaxLdr ("Max Linear Brightness", Range(0.1, 0.85)) = 0.66
        _FingerGlowMask ("Wrist / Finger Mask", 2D) = "white" {}
        [HideInInspector] _WristScale ("Wrist Scale", Float) = 1.0
        [HideInInspector] _WristLocalOffset ("Wrist Local Offset", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        // Depth prepass pushed 1 ULP back so overlapping fingers self-occlude cleanly
        // without Z-fighting or hollowing out the front skin pass on Quest Vulkan MSAA.
        Pass
        {
            Name "HandDepthPrepass"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Back
            Offset 1, 1

            HLSLPROGRAM
            #pragma vertex vertDepth
            #pragma fragment fragDepth
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vertDepth(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 fragDepth(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                return half4(0, 0, 0, 0);
            }
            ENDHLSL
        }

        // Clean URP forward transparent fill with NaN-free Fresnel & strict LDR cap
        Pass
        {
            Name "HandCleanFill"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_FingerGlowMask);
            SAMPLER(sampler_FingerGlowMask);

            CBUFFER_START(UnityPerMaterial)
                half4 _ColorTop;
                half4 _ColorBottom;
                half4 _FresnelColor;
                float4 _FingerGlowMask_ST;
                half _RimIntensity;
                float _FresnelPower;
                half _Opacity;
                half _WristFade;
                half _MaxLdr;
                float _WristScale;
                float4 _WristLocalOffset;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _FingerGlowMask);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float nLenSq = dot(IN.normalWS, IN.normalWS);
                float3 N = nLenSq > 1e-6 ? IN.normalWS * rsqrt(nLenSq) : float3(0.0, 1.0, 0.0);

                float3 viewRaw = GetWorldSpaceViewDir(IN.positionWS);
                float vLenSq = dot(viewRaw, viewRaw);
                float3 V = vLenSq > 1e-6 ? viewRaw * rsqrt(vLenSq) : float3(0.0, 0.0, 1.0);

                // Strictly non-negative base avoids pow(neg, frac) NaN on Adreno/Quest Vulkan
                float ndotv = saturate(abs(dot(N, V)));
                float rimBase = max(1.0 - ndotv, 1e-4);
                half fresnel = (half)saturate(pow(rimBase, max(_FresnelPower, 0.25)));

                // Gentle zenith-to-palm directional shading independent of harsh cockpit specular
                half shade = saturate((half)N.y * 0.22h + 0.78h);
                half gradT = saturate((half)IN.uv.y);
                half3 baseRgb = lerp(_ColorBottom.rgb, _ColorTop.rgb, gradT) * shade;

                half3 rimRgb = _FresnelColor.rgb * (fresnel * _RimIntensity);
                half3 finalRgb = min(baseRgb + rimRgb, half3(_MaxLdr, _MaxLdr, _MaxLdr));
                finalRgb = max(finalRgb, half3(0.0h, 0.0h, 0.0h));

                half maskAlpha = SAMPLE_TEXTURE2D(_FingerGlowMask, sampler_FingerGlowMask, IN.uv).a;
                half finalAlpha = saturate(maskAlpha + _WristFade) * _Opacity;

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
