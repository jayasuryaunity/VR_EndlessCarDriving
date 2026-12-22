Shader "EndlessCarDriving/URP_CoastalOcean"
{
    Properties
    {
        [NoScaleOffset] _WaveBumpMap ("Ocean Ripple Normal", 2D) = "bump" {}
        _ShallowColor ("Coastal Shallow Turquoise", Color) = (0.03, 0.30, 0.42, 1.0)
        _DeepColor ("Deep Sea Navy", Color) = (0.01, 0.09, 0.22, 1.0)
        _FoamColor ("Shoreline Seafoam Color", Color) = (0.86, 0.94, 0.98, 1.0)
        _SeawallEdgeX ("Right Seawall Edge X (m)", Float) = 32.0
        _WaveScale ("World Wave Scale", Float) = 0.025
        _WaveSpeed ("Wave Scroll Speed", Float) = 0.35
        _BumpScale ("Wave Chop Normal Strength", Range(0.1, 2.0)) = 0.85
        _SpecPower ("Sun Glitter Sharpness", Range(16.0, 256.0)) = 120.0
        _SpecIntensity ("Sun Glitter Strength", Range(0.0, 3.0)) = 1.45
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
            Name "CoastalOceanForward"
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float  fogFactor  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_WaveBumpMap); SAMPLER(sampler_WaveBumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float _SeawallEdgeX;
                float _WaveScale;
                float _WaveSpeed;
                float _BumpScale;
                float _SpecPower;
                float _SpecIntensity;
            CBUFFER_END

            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 wp = IN.positionWS.xz;
                float t = _Time.y * _WaveSpeed;

                float3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaveBumpMap, sampler_WaveBumpMap, wp * _WaveScale + float2(t * 0.22, t * 0.14)), _BumpScale);
                float3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaveBumpMap, sampler_WaveBumpMap, wp * (_WaveScale * 2.75) + float2(-t * 0.18, t * 0.26)), _BumpScale * 0.72);
                // Convert tangent wave normals (xy = XZ world plane, z = UP +Y) cleanly
                float3 N = normalize(float3(n1.x + n2.x, n1.z * n2.z + 0.5, n1.y + n2.y));

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float shoreDist = abs(wp.x) - _SeawallEdgeX;
                float depthBlend = smoothstep(1.5, 90.0, max(0.0, shoreDist));
                half3 waterBase = lerp(_ShallowColor.rgb, _DeepColor.rgb, (half)depthBlend);

                float fresnel = pow(1.0 - saturate(dot(N, V)), 4.2);
                half3 skyRefl = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, 0.35h);
                half3 shadedWater = waterBase * (0.45h + (half3)mainLight.color * 0.55h);
                half3 litWater = lerp(shadedWater, skyRefl, (half)saturate(fresnel * 0.52 + 0.05));

                float glint = pow(saturate(dot(N, H)), _SpecPower) * _SpecIntensity;
                litWater += (half3)mainLight.color * (half)glint;

                // Crisp breaking shoreline seafoam hugging seawall edge
                float foamNoise = n1.x * 0.5 + n2.y * 0.5 + 0.5;
                float surfRipple = sin(shoreDist * 1.4 - _Time.y * 2.2 + foamNoise * 4.5);
                float shoreMask = 1.0 - smoothstep(0.3, 4.4, max(0.0, shoreDist));
                float foam = smoothstep(0.42, 0.85, surfRipple * 0.52 + foamNoise * 0.65) * shoreMask * 0.78;
                litWater = lerp(litWater, _FoamColor.rgb * (0.58h + (half3)mainLight.color * 0.38h), (half)foam);

                litWater = MixFog(litWater, IN.fogFactor);
                return half4(litWater, 1.0);
            }
            ENDHLSL
        }
    }
}
