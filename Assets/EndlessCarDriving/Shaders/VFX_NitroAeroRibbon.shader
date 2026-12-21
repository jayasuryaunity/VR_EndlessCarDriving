Shader "EndlessCarDriving/VFX_NitroAeroRibbon"
{
    Properties
    {
        _BaseColor  ("Idle Slipstream Color", Color) = (0.72, 0.92, 1.0, 0.35)
        _BoostColor ("Nitro Plasma Color", Color) = (0.12, 0.88, 1.0, 0.85)
        _Boost      ("Boost Blend", Range(0.0, 1.0)) = 0.0
        _Intensity  ("HDR Intensity", Range(0.0, 4.0)) = 1.6
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float4 color       : COLOR;
                float2 uv          : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _BoostColor;
                float _Boost;
                float _Intensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float x = saturate(IN.uv.x); // 0=tail, 1=emitter
                float y = saturate(IN.uv.y); // 0..1 across width

                float crossProfile = pow(saturate(sin(y * 3.14159265)), 2.2);
                float lengthFade = smoothstep(0.0, 0.72, x) * smoothstep(1.0, 0.90, x);
                float spiral = 0.78 + 0.22 * sin(x * 26.0 + _Time.y * 28.0 + y * 6.283);

                float4 tint = lerp(_BaseColor, _BoostColor, _Boost);
                float alpha = crossProfile * lengthFade * spiral * tint.a * IN.color.a;
                float3 rgb = tint.rgb * IN.color.rgb * (_Intensity * (0.65 + 0.85 * _Boost));

                return half4(rgb, saturate(alpha));
            }
            ENDHLSL
        }
    }
}
