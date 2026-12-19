Shader "EndlessCarDriving/UI_GlassTipPill"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _BgColor ("Glass Fill", Color) = (0.032, 0.055, 0.088, 0.76)
        _BorderColor ("Border Glow", Color) = (0.30, 0.52, 0.72, 0.60)
        _Aspect ("Rect Aspect (W/H)", Float) = 19.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "GlassTipPill"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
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
                half4 _Color;
                half4 _BgColor;
                half4 _BorderColor;
                float _Aspect;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.texcoord;
                OUT.color = (half4)IN.color * _Color;
                return OUT;
            }

            float sdRoundedBox(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = float2((IN.uv.x - 0.5) * _Aspect, IN.uv.y - 0.5);
                float d = sdRoundedBox(p, float2(_Aspect * 0.49, 0.44), 0.16);

                half fillMask = (half)(1.0 - smoothstep(-0.025, 0.025, d));
                half borderMask = (half)exp(-pow(d / 0.028, 2.0));

                // Subtle top glass specular highlight
                half sheen = smoothstep(0.0h, 0.45h, (half)p.y) * 0.04h;
                half3 rgb = _BgColor.rgb + sheen + _BorderColor.rgb * borderMask * 0.85h;
                half alpha = saturate(fillMask * _BgColor.a + borderMask * _BorderColor.a) * IN.color.a;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
