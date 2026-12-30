// Draws the side of the driver's seat and the player's hand into the round live view of the seat popup.
// It has its own camera matrix and light, so it looks the same by day and night and needs no camera of its own.
Shader "EndlessCarDriving/SeatLiveView"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Gain ("Gain", Range(0.5, 6)) = 1
        _Shine ("Shine", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Gain;
                half _Shine;
            CBUFFER_END

            float4x4 _SeatViewProj; // for positions relative to _SeatEye, which keeps them exact far down the road
            float3 _SeatEye;
            float3 _SeatKeyDir, _SeatFillDir;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 fromEye     : TEXCOORD0;
                half3 normalWS     : TEXCOORD1;
                float2 uv          : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.fromEye = mul(UNITY_MATRIX_M, float4(IN.positionOS.xyz, 1.0)).xyz - _SeatEye;
                OUT.positionHCS = mul(_SeatViewProj, float4(OUT.fromEye, 1.0));
                OUT.normalWS = (half3)normalize(mul((float3x3)UNITY_MATRIX_M, IN.normalOS));
                OUT.uv = IN.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 V = (half3)normalize(-IN.fromEye);
                half3 N = normalize(IN.normalWS);
                N *= dot(N, V) < 0.0h ? -1.0h : 1.0h;
                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb * _Gain;
                half key = saturate(dot(N, (half3)_SeatKeyDir)), fill = saturate(dot(N, (half3)_SeatFillDir));
                half3 color = albedo * (half3(0.42h, 0.46h, 0.50h) + key * half3(0.72h, 0.70h, 0.66h) + fill * half3(0.10h, 0.24h, 0.28h));
                half3 H = normalize((half3)_SeatKeyDir + V);
                half rim = 1.0h - saturate(dot(N, V));
                color += _Shine * (pow(saturate(dot(N, H)), 24.0h) * 0.35h + rim * rim * rim * half3(0.05h, 0.20h, 0.22h));
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
}