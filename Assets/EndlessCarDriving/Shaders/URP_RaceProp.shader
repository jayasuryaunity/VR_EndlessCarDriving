Shader "EndlessCarDriving/URP_RaceProp"
{
    // Race gantries, signs, flags, road markings and confetti. Vertex colour: rgb tints, alpha 0 glows and alpha 1 is lit.
    Properties
    {
        _BaseMap ("Atlas", 2D) = "white" {}
        _Glow ("Glow", Range(0, 3)) = 1.15
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _Offset ("Depth Offset", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            Offset [_Offset], [_Offset]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _Tint;
                half _Glow;
                half _Cull;
                half _Offset;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half3 light : TEXCOORD1;
                half3 tint : TEXCOORD2;
                float2 uv : TEXCOORD0;
                half fog : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                half3 n = TransformObjectToWorldNormal(IN.normalOS);
                Light sun = GetMainLight();
                half3 lit = SampleSH(n) + sun.color * saturate(dot(n, sun.direction)) * 0.75h;
                lit = lerp(lit, dot(lit, half3(0.3h, 0.5h, 0.2h)), 0.6h); // painted white should not take the full colour of a sunset
                OUT.light = lerp(_Glow.xxx, lit, IN.color.a);
                OUT.tint = IN.color.rgb * _Tint.rgb;
                OUT.uv = IN.uv;
                OUT.fog = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * IN.tint * IN.light;
                return half4(MixFog(c, IN.fog), 1);
            }
            ENDHLSL
        }
    }
}
