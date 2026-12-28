Shader "EndlessCarDriving/URP_RacingGlove"
{
    // The driver's gloves: fabric, suede, rubber print and carbon pads from one texture set, lit the same way as the cabin
    // around them, including the light of the ambient LED lines at night.
    Properties
    {
        _BaseMap ("Albedo (RGB) Smoothness (A)", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 1.0
        _Sheen ("Fabric Sheen", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On

        Pass
        {
            Name "RacingGlove"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _ADDITIONAL_LIGHTS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3  normalWS   : TEXCOORD1;
                half4  tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                float3 cabinUvw   : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                half   _BumpScale;
                half   _Sheen;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;

            // Baked light of the cabin LED lines, see CockpitAmbientLight
            TEXTURE3D(_CabinAmbientVolume); SAMPLER(sampler_CabinAmbientVolume);
            float4x4 _CabinAmbientToVolume;
            float4x4 _CabinAmbientToWorld;
            half4 _CabinAmbientColor;
            half  _CabinAmbientStrength;

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.normalWS = (half3)n.normalWS;
                OUT.tangentWS = half4(n.tangentWS, IN.tangentOS.w * GetOddNegativeScale());
                OUT.uv = IN.uv;
                OUT.cabinUvw = _CabinAmbientColor.a > 0.0h ? mul(_CabinAmbientToVolume, float4(p.positionWS + n.normalWS * 0.02, 1.0)).xyz : 0.0;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb;
                half smooth = tex.a;

                half3 tn = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale);
                half3 bitangent = cross(IN.normalWS, IN.tangentWS.xyz) * IN.tangentWS.w;
                half3 N = normalize(IN.tangentWS.xyz * tn.x + bitangent * tn.y + IN.normalWS * tn.z);
                half3 V = (half3)normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Same soft daylight as the rest of the cabin, which gets no shadow map either
                Light sun = GetMainLight();
                half wrap = saturate(dot(N, sun.direction) * 0.6h + 0.4h);
                half3 fill = (half3)SampleSH(N) * 0.65h + lerp(_EnvSkyHorizonColor.rgb * 0.24h, _EnvSkyZenithColor.rgb * 0.22h, saturate(N.y * 0.5h + 0.5h)) * 0.45h;
                half3 color = albedo * (fill + sun.color * (wrap * 0.55h));

                half power = exp2(3.0h + 5.0h * smooth);
                half gloss = smooth * smooth;
                half3 H = normalize(sun.direction + V);
                color += sun.color * (pow(saturate(dot(N, H)), power) * gloss * 0.55h * wrap);
                half rim = 1.0h - saturate(dot(N, V));
                // Fine fibres catch the light at the edge, rubber and carbon reflect the sky there
                color += fill * (rim * rim * rim * lerp(_Sheen * 0.35h, 0.45h, gloss));

                half nightDomeMask = (half)smoothstep(0.25, 0.90, _EnvNightFactor);
                if (nightDomeMask > 0.001h)
                {
                    half3 domeDir = normalize(half3(-0.18h, 0.92h, 0.35h));
                    half dWrap = saturate(dot(N, domeDir) * 0.55h + 0.45h);
                    color += albedo * half3(0.92h, 0.94h, 1.00h) * (dWrap * 0.24h * nightDomeMask);
                }

                #ifdef _ADDITIONAL_LIGHTS
                uint count = GetAdditionalLightsCount();
                for (uint i = 0u; i < count; ++i)
                {
                    Light l = GetAdditionalLight(i, IN.positionWS);
                    half w = saturate(dot(N, l.direction) * 0.6h + 0.4h);
                    half s = pow(saturate(dot(N, normalize(l.direction + V))), power) * gloss * 0.4h;
                    color += (albedo * w + s) * (half3)(l.color * l.distanceAttenuation);
                }
                #endif

                if (_CabinAmbientColor.a > 0.001h)
                {
                    half4 baked = SAMPLE_TEXTURE3D_LOD(_CabinAmbientVolume, sampler_CabinAmbientVolume, IN.cabinUvw, 0);
                    half amount = baked.a * baked.a * 16.0h;
                    amount *= amount / (amount + 1.1h) * 1.25h * _CabinAmbientColor.a * _CabinAmbientStrength;
                    half3 from = (half3)mul((float3x3)_CabinAmbientToWorld, baked.rgb * 2.0h - 1.0h);
                    half facing = saturate(0.30h + 0.70h * dot(N, from));
                    half s = pow(saturate(dot(N, normalize(from + V + 1e-3h))), 14.0h) * lerp(0.01h, 0.12h, smooth);
                    color += _CabinAmbientColor.rgb * (amount * ((dot(albedo, 0.333h) * 0.35h + 0.03h) * facing + s)) + albedo * _CabinAmbientColor.rgb * (amount * facing * 0.35h);
                }
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
