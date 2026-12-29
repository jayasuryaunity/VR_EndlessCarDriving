Shader "EndlessCarDriving/URP_TunnelInterior"
{
    Properties
    {
        _BaseMap ("Base Texture", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (0.58, 0.60, 0.63, 1.0)
        _Metallic ("Metallic", Range(0, 1)) = 0.08
        _Smoothness ("Smoothness", Range(0, 1)) = 0.24
        _IsEmissiveLight ("Is Ceiling Lamp (0/1)", Float) = 0.0
        _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _AmbientFloor ("Interior Sheltered Ambient", Range(0.05, 0.6)) = 0.21
        _LampPoolStrength ("Ceiling Lamp Pool Brightness", Range(0, 1.5)) = 0.68
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "TunnelForwardLit"
            Tags { "LightMode" = "UniversalForward" }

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
                float3 localPos   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                float  _Metallic;
                float  _Smoothness;
                float  _IsEmissiveLight;
                half4  _EmissionColor;
                float  _AmbientFloor;
                float  _LampPoolStrength;
            CBUFFER_END

            float _EnvNightFactor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                OUT.localPos   = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                if (!isFrontFace) N = -N;
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                if (_IsEmissiveLight > 0.5)
                {
                    // Soft diffused fixture brightness (smooth edge falloff on grazing angles so fixtures glow softly without harsh blocks)
                    float ndotv = saturate(abs(dot(N, V)));
                    half3 em = _EmissionColor.rgb * (half)(0.72 + 0.34 * ndotv);
                    half3 tunFogEm = lerp(unity_FogColor.rgb, half3(0.12h, 0.11h, 0.10h), 0.75h);
                    em = MixFogColor(em, tunFogEm, IN.fogFactor);
                    return half4(em, 1.0h);
                }

                half4 tex = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, 0.25);
                half3 albedo = tex.rgb * _BaseColor.rgb;

                // Smooth volumetric ceiling & cove light spread (zero periodic stripe lines!):
                // Matches dual ceiling spot rows at x = +/- 6.13m (spaced ~10m in Z) + twin upper cove strip wash near x = +/- 14m, y = 11.1m
                float absX = abs(IN.localPos.x);
                float dxSpot = absX - 6.13;
                float dzSpot = (frac(IN.positionWS.z * 0.1) - 0.5) * 10.0;
                float spotGlow = exp(-(dxSpot * dxSpot * 0.013 + dzSpot * dzSpot * 0.018));

                // Soft continuous longitudinal ceiling-downward light diffusion so illumination spreads smoothly everywhere
                float ceilingWash = exp(-pow(max(0.0, 11.6 - IN.localPos.y), 2.0) * 0.016);
                float coveDistY = max(0.0, 11.1 - IN.localPos.y);
                float coveDistX = max(0.0, 14.2 - absX);
                float coveWash = exp(-(coveDistX * coveDistX * 0.014 + coveDistY * coveDistY * 0.022));

                float lampSpread = (0.34 + 0.66 * spotGlow) * (0.45 + 0.55 * ceilingWash) + coveWash * 0.52;
                lampSpread *= _LampPoolStrength;

                // Directional shading toward the overhead lamp bay & center ceiling bounce (keeps jet fans, doors, ribs crisp!)
                float3 toLamp = normalize(float3(sign(IN.localPos.x + 1e-4) * (6.13 - absX), 11.55 - IN.localPos.y + 0.5, -dzSpot * 0.45));
                float diffuseWrap = 0.52 + 0.48 * saturate(dot(N, toLamp) * 0.65 + 0.35);

                float groundBounceAO = lerp(0.76, 1.0, smoothstep(0.0, 2.2, IN.localPos.y));
                half3 ambientConcrete = half3(0.46h, 0.50h, 0.58h) * (half)(_AmbientFloor * groundBounceAO);
                half3 warmSpreadGlow  = half3(1.00h, 0.90h, 0.74h) * (half)(lampSpread * diffuseWrap * groundBounceAO);

                float3 dndx = ddx(N), dndy = ddy(N);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 1.45);
                float effSmooth = _Smoothness * (1.0 - nVar * 0.90);
                float3 H = normalize(toLamp + V);
                float spec = pow(saturate(dot(N, H)), lerp(10.0, 36.0, effSmooth)) * effSmooth * (0.16 + _Metallic * 0.36) * (0.35 + spotGlow) * (1.0 - nVar * 0.75);

                half3 lit = albedo * (ambientConcrete + warmSpreadGlow) + half3(1.0h, 0.92h, 0.80h) * (half)spec;

                float nightScale = lerp(1.0, 0.86, saturate(_EnvNightFactor));
                lit *= (half)nightScale;
                half3 tunFogCol = lerp(unity_FogColor.rgb, half3(0.12h, 0.11h, 0.10h), 0.78h);
                lit = MixFogColor(lit, tunFogCol, IN.fogFactor);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
