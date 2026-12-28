Shader "EndlessCarDriving/URP_EnvFoliageMountain"
{
    Properties
    {
        _BaseMap ("Albedo / Cutout Map", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.0
        _UVScale ("UV Scale (World XZ or Local)", Vector) = (1, 1, 0, 0)
        _UseWorldXZUV ("Use World XZ UVs (0=Mesh UV, 1=World XZ)", Float) = 0.0
        _BaseColor ("Tint Color", Color) = (1.0, 1.0, 1.0, 1.0)

        _AlphaClip ("Alpha Cutout Enabled", Float) = 0.0
        _Cutoff ("Alpha Cutout Threshold", Range(0.01, 0.95)) = 0.42
        [Enum(UnityEngine.Rendering.CullMode)] _CullMode ("Cull Mode (2=Back, 0=DoubleSided)", Float) = 2.0

        _WindStrength ("Canopy Breeze Sway", Range(0.0, 0.45)) = 0.08
        _SubsurfaceStrength ("Sun Backlight Foliage Glow", Range(0.0, 1.2)) = 0.0
        _AtmosphereBlend ("Aerial Haze Blend", Range(0.0, 0.85)) = 0.0
        _Smoothness ("Specular Sheen", Range(0.0, 0.8)) = 0.14
        _EmissiveTint ("Emissive Accent Tint", Color) = (0.0, 0.0, 0.0, 1.0)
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
            Name "EnvFoliageMountainForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_CullMode]
            ZWrite On
            ZTest LEqual
            AlphaToMask On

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

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseMap_TexelSize;
                float _BumpScale;
                float4 _UVScale;
                float _UseWorldXZUV;
                half4 _BaseColor;
                float _AlphaClip;
                float _Cutoff;
                float _WindStrength;
                float _SubsurfaceStrength;
                float _AtmosphereBlend;
                float _Smoothness;
                half4 _EmissiveTint;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posOS = IN.positionOS.xyz;
                if (_WindStrength > 0.001 && IN.color.a > 0.02)
                {
                    float swayPhase = _Time.y * 1.9 + posOS.x * 0.7 + posOS.z * 0.5;
                    posOS.x += sin(swayPhase) * _WindStrength * IN.color.a;
                    posOS.z += cos(swayPhase * 0.8) * _WindStrength * 0.6 * IN.color.a;
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, float facing : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 sampleUV = _UseWorldXZUV > 0.5 ? (IN.positionWS.xz * _UVScale.xy) : (IN.uv * _UVScale.xy);
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float distT = saturate((camDist - 12.0) / 70.0);
                float mipBias = (_AlphaClip > 0.5) ? lerp(0.15, 0.85, distT) : 0.0;
                half4 texSample = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, sampleUV, mipBias);

                half outAlpha = 1.0h;
                if (_AlphaClip > 0.5)
                {
                    float2 stepUV = max(_BaseMap_TexelSize.xy, float2(0.0005, 0.0005)) * 1.15;
                    half aN = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, sampleUV + float2(0.0,  stepUV.y), mipBias).a;
                    half aS = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, sampleUV + float2(0.0, -stepUV.y), mipBias).a;
                    half aE = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, sampleUV + float2( stepUV.x, 0.0), mipBias).a;
                    half aW = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, sampleUV + float2(-stepUV.x, 0.0), mipBias).a;
                    float softAlpha = (float)texSample.a * 0.52 + ((float)aN + (float)aS + (float)aE + (float)aW) * 0.12;
                    float dynCutoff = lerp(_Cutoff, _Cutoff * 0.72, distT);
                    float fw = clamp(fwidth(softAlpha) * 1.15 + 0.08 + distT * 0.10, 0.055, 0.32);
                    float aaAlpha = saturate((softAlpha - dynCutoff) / fw + 0.5);
                    clip(aaAlpha - 0.02);
                    outAlpha = (half)aaAlpha;
                }

                float3 geoN = normalize(IN.normalWS) * (facing >= 0.0 ? 1.0 : -1.0);
                float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_BumpMap, sampler_BumpMap, sampleUV, lerp(0.15, 0.75, distT)), _BumpScale * (_AlphaClip > 0.5 ? (1.0 - distT) : 1.0));
                float3 upRef = abs(geoN.y) < 0.9 ? float3(0, 1, 0) : float3(0, 0, 1);
                float3 T = normalize(cross(upRef, geoN));
                float3 B = cross(geoN, T);
                float3 N = normalize(T * tNorm.x + B * tNorm.y + geoN * tNorm.z);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                half3 albedo = texSample.rgb * IN.color.rgb * _BaseColor.rgb;
                float ndotl = saturate(dot(N, L) * 0.72 + 0.28);
                half3 ambient = SampleSH(N) * 0.72h + _EnvSkyHorizonColor.rgb * 0.26h;
                half3 lit = albedo * (ambient + (half3)mainLight.color * ndotl);

                // Warm sunlight subsurface transmission through pine needles & palm fronds
                if (_SubsurfaceStrength > 0.01)
                {
                    float sss = pow(saturate(dot(V, -L)), 2.5) * _SubsurfaceStrength;
                    lit += albedo * (half3)mainLight.color * (half)sss;
                }

                float3 dndx = ddx(N);
                float3 dndy = ddy(N);
                float variance = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 0.95);
                float effSmooth = _Smoothness * (1.0 - variance * 0.90);
                float spec = pow(saturate(dot(N, H)), lerp(10.0, 36.0, effSmooth)) * effSmooth * (_AlphaClip > 0.5 ? 0.06 : 0.28) * (1.0 - variance * 0.65);
                lit += (half3)mainLight.color * (half)spec;

                lit = lerp(lit, _EnvSkyHorizonColor.rgb, (half)_AtmosphereBlend);
                lit += _EmissiveTint.rgb * (half)lerp(0.15, 1.0, _EnvNightFactor);

                lit = MixFog(lit, IN.fogFactor);
                return half4(lit, outAlpha);
            }
            ENDHLSL
        }
    }
}
