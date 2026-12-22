Shader "EndlessCarDriving/URP_StreetLampGlow"
{
    Properties
    {
        _GlowColor ("Lamp Glow Color", Color) = (1.0, 0.80, 0.44, 1.0)
        _ConeColor ("Light Cone Tint", Color) = (1.0, 0.74, 0.36, 0.09)
        _DayDim ("Day Emissive Multiplier", Range(0.0, 1.0)) = 0.08
        _IsBeamCone ("Is Additive Cone (0=Solid Head, 1=Soft Cone)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "StreetLampEmissive"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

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
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _GlowColor;
                half4 _ConeColor;
                float _DayDim;
                float _IsBeamCone;
            CBUFFER_END

            float _EnvNightFactor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float nightBoost = lerp(_DayDim, 1.45, _EnvNightFactor);

                if (_IsBeamCone > 0.5)
                {
                    float3 N = normalize(IN.normalWS);
                    float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                    float edgeFeather = pow(saturate(abs(dot(N, V))), 3.0);
                    float vFade = smoothstep(0.08, 0.85, IN.uv.y) * (1.0 - smoothstep(0.92, 1.0, IN.uv.y));
                    float alpha = _ConeColor.a * edgeFeather * vFade * smoothstep(0.35, 0.95, _EnvNightFactor);
                    half3 col = MixFog(_ConeColor.rgb * (half)(1.15 * nightBoost), IN.fogFactor);
                    return half4(col, saturate(alpha));
                }
                else
                {
                    half3 col = MixFog(_GlowColor.rgb * (half)(1.25 * nightBoost), IN.fogFactor);
                    return half4(col, 1.0);
                }
            }
            ENDHLSL
        }
    }
}
