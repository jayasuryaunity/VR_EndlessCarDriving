Shader "EndlessCarDriving/URP_CityStreetProps"
{
    // Vertex-coloured street furniture. uv.x = smoothness, uv.y = night glow strength.
    Properties
    {
        _GlowBoost ("Night Glow", Range(0.0, 4.0)) = 2.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "CityStreetPropsForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half4  color      : COLOR;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float _GlowBoost;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv         = IN.uv;
                OUT.color      = IN.color;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float night = smoothstep(0.36, 0.92, _EnvNightFactor);

                half3 ambient = SampleSH(N) * 0.72h + _EnvSkyHorizonColor.rgb * 0.22h;
                half3 lit = IN.color.rgb * (ambient + (half3)mainLight.color * (half)(saturate(dot(N, L)) * 0.88));

                float3 dndx = ddx(N), dndy = ddy(N);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 1.45);
                float smoothness = IN.uv.x * (1.0 - nVar * 0.90);
                float spec = pow(max(1e-4, saturate(dot(N, normalize(L + V)))), lerp(8.0, 54.0, smoothness)) * smoothness * (1.0 - nVar * 0.75);
                float rim = pow(max(1e-4, 1.0 - saturate(dot(N, V))), 4.0) * smoothness * (1.0 - nVar * 0.75);
                lit += (half3)mainLight.color * (half)(spec * 0.45) + _EnvSkyHorizonColor.rgb * (half)(rim * 0.30);

                lit += IN.color.rgb * half3(1.0, 0.74, 0.44) * (half)(night * 0.10);
                lit += IN.color.rgb * (half)(IN.uv.y * lerp(0.15, _GlowBoost, night));

                lit = MixFog(lit, IN.fogFactor);
                return half4(lit, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
