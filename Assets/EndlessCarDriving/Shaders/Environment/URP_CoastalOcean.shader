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

            float _VRRenderMipBoost;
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
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float distT = saturate((camDist - 25.0) / 220.0);
                float mipBias = 0.30 + distT * 0.95 + _VRRenderMipBoost;
                float normalFade = 1.0 - distT * 0.72;

                float3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_WaveBumpMap, sampler_WaveBumpMap, wp * _WaveScale + float2(t * 0.22, t * 0.14), mipBias), _BumpScale * normalFade);
                float3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_WaveBumpMap, sampler_WaveBumpMap, wp * (_WaveScale * 2.75) + float2(-t * 0.18, t * 0.26), mipBias + 0.2), _BumpScale * 0.72 * normalFade);
                // Convert tangent wave normals (xy = XZ world plane, z = UP +Y) cleanly
                float3 N = normalize(float3(n1.x + n2.x, n1.z * n2.z + 0.5, n1.y + n2.y));

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 dndx = ddx(N), dndy = ddy(N);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 1.45);
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                // The quay only exists in city slots 74..6 and 10..13 of the 76-slot loop; elsewhere this is open water
                float slot = frac(wp.y / 9120.0) * 76.0;
                float3 past = max(0.0, max(float3(-2.0, 10.0, 74.0) - slot, slot - float3(7.0, 14.0, 83.0)));
                float alongShore = min(past.x, min(past.y, past.z)) * 120.0;
                float shoreDist = length(float2(max(0.0, abs(wp.x) - _SeawallEdgeX), alongShore));
                // Beach of the palm coast (slots 50..61): the sand goes under at x = 62
                float offBeach = wp.x - 62.0;
                float beach = smoothstep(50.7, 52.0, slot) * (1.0 - smoothstep(60.0, 61.3, slot)) * step(-8.0, offBeach);
                shoreDist = lerp(shoreDist, max(0.0, offBeach), beach);

                float depthBlend = smoothstep(1.5, 90.0, max(0.0, shoreDist));
                half3 waterBase = lerp(_ShallowColor.rgb, _DeepColor.rgb, (half)depthBlend);

                float fresnel = pow(1.0 - saturate(dot(N, V)), 4.2) * (1.0 - nVar * 0.65);
                half3 skyRefl = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, 0.35h);
                half3 shadedWater = waterBase * (0.45h + (half3)mainLight.color * 0.55h);
                half3 litWater = lerp(shadedWater, skyRefl, (half)saturate(fresnel * 0.52 + 0.05));

                float effPower = lerp(_SpecPower, 18.0, saturate(nVar + distT * 0.75));
                float glint = pow(saturate(dot(N, H)), effPower) * _SpecIntensity * (1.0 - nVar * 0.80) * (1.0 - distT * 0.55);
                litWater += (half3)mainLight.color * (half)glint;

                // Crisp breaking shoreline seafoam hugging seawall edge (softened at far horizon to avoid flicker)
                float foamNoise = (n1.x * 0.5 + n2.y * 0.5) * (1.0 - distT * 0.6) + 0.5;
                float surfRipple = sin(shoreDist * 1.4 - _Time.y * 2.2 + foamNoise * 4.5);
                float shoreMask = (1.0 - smoothstep(0.3, 4.4, max(0.0, shoreDist))) * (1.0 - distT * 0.65);
                float foam = smoothstep(0.42, 0.85, surfRipple * 0.52 + foamNoise * 0.65) * shoreMask * 0.78;
                if (beach > 0.0 && offBeach < 60.0)
                {
                    // Long breakers rolling in, uneven along the shore, and a white edge where they run out
                    float bend = sin(wp.y * 0.031) * 1.3 + sin(wp.y * 0.0117 + 1.7) * 2.1;
                    float roll = sin(offBeach * 0.36 + _Time.y * 0.75 + bend + foamNoise * 1.6);
                    float breaker = smoothstep(0.62, 0.98, roll) * (1.0 - smoothstep(14.0, 52.0, offBeach)) * (0.45 + foamNoise * 0.6);
                    float edge = 1.0 - smoothstep(0.6, 3.6 + bend * 0.5, offBeach + foamNoise * 1.5);
                    foam = max(foam, saturate(max(breaker, edge * 0.85)) * beach);
                }
                litWater = lerp(litWater, _FoamColor.rgb * (0.58h + (half3)mainLight.color * 0.38h), (half)foam);

                litWater = MixFog(litWater, IN.fogFactor);
                return half4(litWater, 1.0);
            }
            ENDHLSL
        }
    }
}
