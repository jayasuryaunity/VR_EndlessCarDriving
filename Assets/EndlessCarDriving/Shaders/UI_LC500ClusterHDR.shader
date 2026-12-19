Shader "UI/LC500ClusterHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)

        _BacklightBoost ("OLED Backlight HDR Boost", Range(0.5, 4.5)) = 2.45
        _LumaThreshold ("Luma Glow Threshold", Range(0.05, 0.95)) = 0.34
        _ChromaThreshold ("Chroma Glow Threshold", Range(0.05, 0.95)) = 0.25
        _BlackCut ("OLED Black Floor Cut", Range(0.0, 0.25)) = 0.03
        _ChromaGamma ("ACES Saturation Preservation", Range(1.0, 2.2)) = 1.45

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "LC500ClusterOLED"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4 _Color;
            half _BacklightBoost;
            half _LumaThreshold;
            half _ChromaThreshold;
            half _BlackCut;
            half _ChromaGamma;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float4 _MainTex_ST;

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);
                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            half4 frag(v2f IN) : SV_Target
            {
                half4 tex = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd) * IN.color;

                half peak = max(tex.r, max(tex.g, tex.b));
                half minC = min(tex.r, min(tex.g, tex.b));
                half chroma = peak - minC;
                half luma = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));

                // Keep deep OLED pitch black clean while preserving rich saturated hues under ACES Tonemapping
                half blackMask = smoothstep(_BlackCut, _BlackCut + 0.06h, peak);
                half3 cleanRgb = tex.rgb * lerp(0.32h, 1.0h, blackMask);
                half3 richRgb = pow(max(cleanRgb, half3(0.0001h, 0.0001h, 0.0001h)), lerp(1.0h, _ChromaGamma, smoothstep(0.15h, 0.70h, chroma)));

                // Selectively drive self-illuminated OLED segments into HDR bloom range
                half lumaGlow = smoothstep(_LumaThreshold, 0.85h, luma);
                half chromaGlow = smoothstep(_ChromaThreshold, 0.72h, chroma);
                half glowWeight = saturate(max(lumaGlow, chromaGlow));

                half3 hdrRgb = richRgb * lerp(1.0h, _BacklightBoost, glowWeight);

                half4 outCol = half4(hdrRgb, tex.a);

                #ifdef UNITY_UI_CLIP_RECT
                outCol.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(outCol.a - 0.001);
                #endif

                return outCol;
            }
            ENDCG
        }
    }
}
