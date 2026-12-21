Shader "EndlessCarDriving/URP_CrashRedVignette"
{
    Properties
    {
        _Intensity ("Vignette Intensity", Range(0.0, 2.0)) = 0.0
        _FlashBurst ("Impact Flash Burst", Range(0.0, 1.0)) = 0.0
        _DangerColor ("Deep Crimson Edge", Color) = (0.34, 0.012, 0.018, 1.0)
        _OuterCrimson ("Peak Corner Blood Red", Color) = (0.58, 0.028, 0.032, 1.0)
        _CoreFlashColor ("Impact Flash Tint", Color) = (0.95, 0.22, 0.14, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+90"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CrashRedVignettePass"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float _Intensity;
                float _FlashBurst;
                half4 _DangerColor;
                half4 _OuterCrimson;
                half4 _CoreFlashColor;
            CBUFFER_END

            float VigHash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vpi = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vpi.positionCS;
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Normalized per-eye screen UV guarantees consistent trauma vignette across any VR FOV or 16:9 Game View
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float2 centered = screenUV * 2.0 - 1.0;

                float radial = length(float2(centered.x * 0.92, centered.y * 0.98));
                float boxPerim = max(abs(centered.x), abs(centered.y));
                float perim = lerp(radial, boxPerim, 0.42);

                float grain = (VigHash(screenUV * 360.0) - 0.5) * 0.032;
                float p = perim + grain;

                float softRim = smoothstep(0.58, 1.06, p);
                float extremeCorner = smoothstep(0.80, 1.32, radial);

                // Subtle adrenaline heartbeat throb on GameOver
                float pulse = 0.92 + 0.08 * sin(_Time.y * 5.2);
                float alpha = saturate((softRim * 0.46 + extremeCorner * 0.36) * saturate(_Intensity) * pulse + _FlashBurst * 0.18);
                alpha = min(alpha, 0.72);

                half3 crimson = lerp(_DangerColor.rgb, _OuterCrimson.rgb, extremeCorner);
                half3 rgb = lerp(crimson, _CoreFlashColor.rgb, saturate(_FlashBurst * 0.65));
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
