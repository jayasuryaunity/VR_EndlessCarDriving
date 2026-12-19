Shader "EndlessCarDriving/URPCarPaintHoloRim"
{
    Properties
    {
        _BaseMap ("Paint Albedo", 2D) = "white" {}
        _BaseColor ("Paint Color", Color) = (0.22, 0.72, 0.96, 1.0)
        _Metallic ("Metallic Look", Range(0.0, 1.0)) = 0.65
        _Smoothness ("Clearcoat Gloss", Range(0.05, 1.0)) = 0.82
        _RimColor ("Holo Rim Outline Color", Color) = (0.48, 0.94, 1.0, 1.0)
        _RimPower ("Rim Sharpness", Range(1.0, 6.0)) = 2.8
        _RimIntensity ("Rim Intensity", Range(0.0, 2.0)) = 0.78
        _ScanIntensity ("Subtle Scanline", Range(0.0, 0.5)) = 0.10
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "SolidPaintHoloRim"
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Metallic;
                half _Smoothness;
                half4 _RimColor;
                half _RimPower;
                half _RimIntensity;
                half _ScanIntensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;
                half3 albedo = texCol * _BaseColor.rgb;

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 keyDir = normalize(float3(-0.45, 0.80, -0.35));
                float3 fillDir = normalize(float3(0.60, 0.25, -0.75));
                float3 H = normalize(keyDir + V);

                // Clean studio two-point + sky hemisphere lighting on solid paint
                half ndotlKey = saturate(dot(N, keyDir));
                half ndotlFill = saturate(dot(N, fillDir));
                half hemi = saturate(N.y * 0.5h + 0.5h);

                half3 diffuseLight = (0.34h + 0.52h * ndotlKey + 0.22h * ndotlFill + 0.24h * hemi);
                half3 basePaint = albedo * lerp(diffuseLight, diffuseLight * 0.82h, _Metallic);

                // Clearcoat specular studio reflection
                half specPow = lerp(16.0h, 96.0h, _Smoothness);
                half spec = pow(saturate(dot(N, H)), specPow) * lerp(0.35h, 0.95h, _Smoothness);
                half skySpec = pow(saturate(reflect(-V, N).y), 2.5h) * 0.22h * _Smoothness;

                // Subtle dark body contour + crisp glowing holographic cyan rim outline
                half ndotv = saturate(dot(N, V));
                half fresnel = pow(1.0h - ndotv, _RimPower);

                // Whisper-subtle animated holographic scan highlight
                float scan = 0.5 + 0.5 * sin(IN.positionWS.y * 90.0 - _Time.y * 2.0);
                half scanMask = lerp(1.0h, 0.86h + 0.14h * (half)scan, _ScanIntensity);

                half3 rgb = basePaint * scanMask
                          + spec * half3(0.95h, 0.98h, 1.0h)
                          + skySpec * lerp(half3(0.6h, 0.85h, 1.0h), albedo, 0.35h)
                          + _RimColor.rgb * (fresnel * _RimIntensity);

                return half4(rgb, 1.0h);
            }
            ENDHLSL
        }
    }
}
