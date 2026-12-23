Shader "EndlessCarDriving/URP_HighwayBarrier"
{
    Properties
    {
        _BaseMap ("Concrete Barrier Albedo", 2D) = "gray" {}
        _BumpMap ("Concrete Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.15
        _BaseColor ("Concrete Tint", Color) = (0.86, 0.88, 0.90, 1.0)
        _TileAlongZ ("Repeat Per Meter (Z)", Float) = 0.25
        _BarrierHeight ("Barrier Height (m)", Float) = 0.90
        _Smoothness ("Concrete Sheen", Range(0.0, 0.6)) = 0.16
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
            Name "HighwayBarrierForward"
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _BumpScale;
                float _TileAlongZ;
                float _BarrierHeight;
                float _Smoothness;
            CBUFFER_END

            half4 _EnvSkyHorizonColor;
            float4 _EnvTunnelBounds; // x = minZ, y = maxZ, z = fadeMeters, w = active(0/1)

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
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float u = IN.positionWS.z * _TileAlongZ;
                float v = saturate(IN.positionWS.y / max(0.2, _BarrierHeight));
                half3 texCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, float2(u, v)).rgb * _BaseColor.rgb;

                float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.positionWS.zy * 0.35 + IN.positionWS.xz * 0.35), _BumpScale);
                float3 geoN = normalize(IN.normalWS);
                float3 upRef = abs(geoN.y) < 0.9 ? float3(0, 1, 0) : float3(0, 0, 1);
                float3 T = normalize(cross(upRef, geoN));
                float3 B = cross(geoN, T);
                float3 N = normalize(T * tNorm.x + B * tNorm.y + geoN * tNorm.z);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float ndotl = saturate(dot(N, L));
                half3 ambient = SampleSH(N) * 0.78h + _EnvSkyHorizonColor.rgb * 0.22h;
                half3 col = texCol * (ambient + (half3)mainLight.color * ndotl);

                float spec = pow(saturate(dot(N, H)), 24.0) * _Smoothness;
                col += (half3)mainLight.color * (half)spec;

                float tunnelMask = smoothstep(0.0, _EnvTunnelBounds.z, IN.positionWS.z - _EnvTunnelBounds.x)
                                 * smoothstep(0.0, _EnvTunnelBounds.z, _EnvTunnelBounds.y - IN.positionWS.z)
                                 * _EnvTunnelBounds.w;
                if (tunnelMask > 0.001)
                {
                    float dzT = (frac(IN.positionWS.z * 0.1) - 0.5) * 10.0;
                    float coveGlow = 0.08 + 0.18 * exp(-dzT * dzT * 0.024);
                    half3 tCol = texCol * (half3(0.08h, 0.09h, 0.11h) + half3(1.0h, 0.88h, 0.70h) * (half)coveGlow);
                    col = lerp(col, tCol, (half)tunnelMask);
                }

                half3 tunFogCol = lerp(unity_FogColor.rgb, half3(0.10h, 0.095h, 0.09h), (half)tunnelMask);
                col = MixFogColor(col, tunFogCol, IN.fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
