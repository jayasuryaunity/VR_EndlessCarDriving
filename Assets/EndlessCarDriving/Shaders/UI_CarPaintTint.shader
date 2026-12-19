Shader "UI/CarPaintTint"
{
    Properties
    {
        [PerRendererData] _MainTex ("Car Base (RGBA)", 2D) = "white" {}
        _MaskTex ("Paint Mask (R)", 2D) = "black" {}
        _EdgeTex ("Holo Edge & Glow (RGB)", 2D) = "black" {}
        _PaintColor ("Paint Color", Color) = (0.22, 0.72, 0.96, 1)
        _HoloRimColor ("Holo Contour Color", Color) = (0.72, 0.96, 1.0, 1)
        _HoloHaloColor ("Holo Bloom Color", Color) = (0.25, 0.86, 1.0, 1)
        _EdgeIntensity ("Contour Edge Strength", Range(0, 2)) = 0.28
        _FresnelIntensity ("Rim Fresnel Strength", Range(0, 2)) = 0.20
        _HaloIntensity ("Soft Halo Strength", Range(0, 2)) = 0.14
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _PulseBoost ("Pulse Boost", Range(0, 1)) = 0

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
            Name "Default"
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
            sampler2D _MaskTex;
            sampler2D _EdgeTex;
            fixed4 _Color;
            fixed4 _PaintColor;
            fixed4 _HoloRimColor;
            fixed4 _HoloHaloColor;
            half _EdgeIntensity;
            half _FresnelIntensity;
            half _HaloIntensity;
            half _PulseBoost;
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

            fixed4 frag(v2f IN) : SV_Target
            {
                fixed4 baseCol = (tex2D(_MainTex, IN.texcoord) + _TextureSampleAdd);
                half paintMask = tex2D(_MaskTex, IN.texcoord).r;
                half3 edgeData = tex2D(_EdgeTex, IN.texcoord).rgb; // R=sharp, G=halo, B=rim

                half luma = dot(baseCol.rgb, half3(0.299h, 0.587h, 0.114h));
                half diffuseShade = clamp(luma / 0.62h, 0.04h, 1.25h);
                half spec = pow(saturate((luma - 0.68h) / 0.32h), 2.0h);

                half3 tintedPaint = saturate(_PaintColor.rgb * diffuseShade + spec * 0.28h);
                half3 carRgb = lerp(baseCol.rgb, tintedPaint, paintMask);

                // Premium holographic edge highlight + wheel rim contour + soft headlight/silhouette bloom (strictly clipped to car silhouette)
                carRgb += _HoloRimColor.rgb * (edgeData.r * _EdgeIntensity + edgeData.b * _FresnelIntensity);
                carRgb += _HoloHaloColor.rgb * (edgeData.g * _HaloIntensity * smoothstep(0.02h, 0.45h, baseCol.a));

                // Subtle holographic scanlines & preset switch pulse
                half scan = 0.96h + 0.04h * sin(IN.texcoord.y * 420.0h);
                carRgb = saturate(carRgb * scan);
                carRgb += _HoloHaloColor.rgb * (_PulseBoost * 0.14h * saturate(edgeData.r + paintMask * 0.65h));

                // Integrated glass hologram alpha with zero outside-silhouette crop halo
                half outAlpha = saturate(baseCol.a * 0.95h);
                fixed4 color = fixed4(carRgb, outAlpha) * IN.color;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
