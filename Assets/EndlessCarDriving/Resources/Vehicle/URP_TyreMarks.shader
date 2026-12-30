// Rubber that locked or sliding tyres leave on the road. It darkens what is below it, so it fits day, sunset and night
// without any lighting of its own.
Shader "EndlessCarDriving/URP_TyreMarks"
{
    Properties
    {
        _Darkness ("Darkness", Range(0, 1)) = 0.72
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-120" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "TyreMarks"
            Blend DstColor Zero, Zero One
            ZWrite Off
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Darkness;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 uv : TEXCOORD0; // across 0..1, metres along the mark, strength
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 uv : TEXCOORD0;
                half fog : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.uv = v.uv;
                o.fog = (half)ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float x = i.uv.x;
                float px = fwidth(x);

                // Soft shoulders, a little darker than the middle, as the edges of the tread carry the load
                float edge = saturate(min(x, 1.0 - x) / max(0.10, px));
                float shoulder = lerp(0.80, 1.0, smoothstep(0.18, 0.38, abs(x - 0.5)));

                // Three tread grooves. They fade out before they get thinner than a pixel, which would shimmer.
                float groove = smoothstep(0.80, 0.97, cos((x - 0.5) * 4.0 * 6.2831853) * 0.5 + 0.5) * step(0.2, x) * step(x, 0.8);
                groove *= saturate(1.5 - px * 14.0);

                // Slow changes along the mark: the tyre skips over the road surface
                float y = i.uv.y;
                float uneven = 0.90 + 0.10 * sin(y * 2.1 + 1.7 * sin(y * 0.73));

                half a = (half)(saturate(i.uv.z) * edge * shoulder * uneven * (1.0 - groove * 0.38)) * _Darkness;
            #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                a *= saturate((half)ComputeFogIntensity(i.fog));
            #endif
                half3 rubber = half3(0.07h, 0.07h, 0.075h);
                return half4(lerp(half3(1, 1, 1), rubber, a), 1);
            }
            ENDHLSL
        }
    }
}
