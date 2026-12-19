Shader "EndlessCarDriving/URP_VRSmoothSmoke"
{
    Properties
    {
        _TintColor ("Smoke Tint", Color) = (0.50, 0.56, 0.64, 0.13)
        _RimTint ("Subtle Cyan Rim Tint", Color) = (0.20, 0.62, 0.85, 0.11)
        _Softness ("Gaussian Falloff", Range(2.0, 7.0)) = 4.2
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+5"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "VRSmoothSmoke"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _TintColor;
                half4 _RimTint;
                half _Softness;
            CBUFFER_END

            // Smooth gradient noise (no square/tile grid artifacts)
            float2 grad2(float2 p)
            {
                float a = frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453) * 6.2831853;
                return float2(cos(a), sin(a));
            }

            float perlin2(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);

                float n00 = dot(grad2(i + float2(0.0, 0.0)), f - float2(0.0, 0.0));
                float n10 = dot(grad2(i + float2(1.0, 0.0)), f - float2(1.0, 0.0));
                float n01 = dot(grad2(i + float2(0.0, 1.0)), f - float2(0.0, 1.0));
                float n11 = dot(grad2(i + float2(1.0, 1.0)), f - float2(1.0, 1.0));

                return lerp(lerp(n00, n10, u.x), lerp(n01, n11, u.x), u.y) * 0.5 + 0.5;
            }

            float rotatedFbm(float2 p)
            {
                float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
                float v = 0.0;
                float amp = 0.55;
                for (int k = 0; k < 3; k++)
                {
                    v += amp * perlin2(p);
                    p = mul(rot, p) * 2.05 + float2(1.7, 9.2);
                    amp *= 0.5;
                }
                return v;
            }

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
                float2 p = (IN.uv - 0.5) * 2.0;
                float r2 = dot(p, p);

                // Smooth Gaussian radial mask that reaches strictly 0 before the quad edge
                half edgeKill = 1.0h - smoothstep(0.62h, 0.96h, (half)sqrt(r2));
                half radial = (half)exp(-r2 * (float)_Softness) * edgeKill;

                float2 nUv = IN.uv * 2.2 + float2(_Time.y * 0.06, -_Time.y * 0.035);
                float n = rotatedFbm(nUv);
                half wisp = smoothstep(0.28h, 0.78h, (half)n);

                half3 col = lerp(_TintColor.rgb, _RimTint.rgb, (half)n * 0.40h) * IN.color.rgb;
                half alpha = radial * wisp * _TintColor.a * IN.color.a;
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
}
