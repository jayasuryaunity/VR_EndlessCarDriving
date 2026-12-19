Shader "EndlessCarDriving/URPHologramCar"
{
    Properties
    {
        _HoloColor ("Base Hologram Color", Color) = (0.22, 0.78, 1.0, 0.34)
        _RimColor ("Fresnel Rim Color", Color) = (0.68, 0.98, 1.0, 1.0)
        _RimPower ("Rim Power", Range(0.5, 6.0)) = 1.65
        _ScanDensity ("Scanline Density", Float) = 65.0
        _ScanSpeed ("Scanline Speed", Float) = 2.2
        _ScanIntensity ("Scanline Intensity", Range(0.0, 1.0)) = 0.48
        _AlphaBoost ("Overall Opacity", Range(0.1, 2.0)) = 1.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+20"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "HologramForward"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _HoloColor;
                half4 _RimColor;
                half _RimPower;
                float _ScanDensity;
                float _ScanSpeed;
                half _ScanIntensity;
                half _AlphaBoost;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 viewDirWS = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 normalWS = normalize(IN.normalWS);

                half ndotv = saturate(abs(dot(normalWS, viewDirWS)));
                half fresnel = pow(1.0h - ndotv, _RimPower);

                // Animated horizontal holographic scanlines in world Y
                float scanPhase = IN.positionWS.y * _ScanDensity - _Time.y * _ScanSpeed;
                half scanWave = 0.5h + 0.5h * sin(scanPhase);
                half fineLine = smoothstep(0.35h, 0.95h, scanWave);

                // Subtle sweeping highlight band
                float sweep = 0.5 + 0.5 * sin(IN.positionWS.y * 12.0 - _Time.y * 1.6);
                half sweepBoost = pow(sweep, 4.0) * 0.35h;

                // Sleek silver-slate studio hologram shading + sharp fine cyan-ice edge lines
                half topLight = saturate(normalWS.y * 0.55h + 0.45h);
                half3 studioBody = lerp(_HoloColor.rgb * 0.55h, _RimColor.rgb * 0.72h, topLight * 0.65h);
                half3 rgb = lerp(studioBody, _RimColor.rgb, saturate(fresnel * 0.95h + sweepBoost * 0.6h));
                rgb += _RimColor.rgb * pow(fresnel, 1.4h) * 0.45h;
                rgb *= lerp(1.0h, 0.72h + 0.38h * fineLine, _ScanIntensity);

                half alpha = saturate((_HoloColor.a * (0.65h + 0.35h * topLight) + fresnel * _RimColor.a * 0.68h + sweepBoost * 0.25h) * _AlphaBoost);
                alpha *= lerp(1.0h, 0.78h + 0.22h * fineLine, _ScanIntensity);

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
