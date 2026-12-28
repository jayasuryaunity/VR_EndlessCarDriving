Shader "EndlessCarDriving/URP_CutLog"
{
    // Bark and cut ends of the log piles. Unlike URP_EnvFoliageMountain it uses the mesh tangents, because the bark of a
    // lying log runs along the log. Vertex colour RGB: tone of the log times the shade between the logs.
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.0
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Smoothness ("Sheen", Range(0.0, 0.8)) = 0.12
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "CutLogForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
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
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 tangentWS   : TEXCOORD2;
                float3 bitangentWS : TEXCOORD3;
                float3 uvFog       : TEXCOORD4;
                half3  color       : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _BumpScale;
                float _Smoothness;
            CBUFFER_END

            half4 _EnvSkyHorizonColor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.tangentWS = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                OUT.uvFog = float3(TRANSFORM_TEX(IN.uv, _BaseMap), ComputeFogFactor(posInputs.positionCS.z));
                OUT.color = IN.color.rgb;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 toEye = _WorldSpaceCameraPos - IN.positionWS;
                float camDist = length(toEye);
                float3 V = toEye / camDist;

                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uvFog.xy).rgb * _BaseColor.rgb * IN.color;
                float3 geoN = normalize(IN.normalWS), N = geoN;
                float relief = _BumpScale * saturate(1.35 - camDist * 0.012);
                if (relief > 0.01)
                {
                    float3 t = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uvFog.xy), relief);
                    N = normalize(IN.tangentWS * t.x + IN.bitangentWS * t.y + geoN * t.z);
                }

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                half3 sun = (half3)mainLight.color;
                float ndotl = saturate(dot(N, L) * 0.80 + 0.20);
                half3 ambient = SampleSH(N) * 0.72h + _EnvSkyHorizonColor.rgb * 0.26h;
                half3 col = albedo * (ambient + sun * (half)ndotl);

                float3 dndx = ddx(N), dndy = ddy(N);
                float sheen = _Smoothness * (1.0 - saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.65)); // no sparkle in the distance
                col += sun * IN.color * (half)(pow(saturate(dot(N, normalize(L + V))), 18.0) * sheen * 0.30);

                col = MixFog(col, IN.uvFog.z);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
