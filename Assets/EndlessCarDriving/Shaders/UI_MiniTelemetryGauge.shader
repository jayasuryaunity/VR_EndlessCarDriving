Shader "EndlessCarDriving/UI_MiniTelemetryGauge"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Progress ("Gauge Progress", Range(0.0, 1.0)) = 0.85
        _CyanColor ("Arc Cyan Color", Color) = (0.16, 0.88, 1.0, 1)
        _RedColor ("Redline Color", Color) = (1.0, 0.28, 0.14, 1)
        _NeedleColor ("Needle Color", Color) = (1.0, 0.60, 0.14, 1)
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
            Name "MiniTelemetryGauge"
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
                half _Progress;
                half4 _CyanColor;
                half4 _RedColor;
                half4 _NeedleColor;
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

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = (IN.uv - float2(0.5, 0.34)) * 2.0;
                float r = length(p);
                float ang = atan2(p.x, p.y);

                float maxAng = 2.05;
                float inArc = step(abs(ang), maxAng);

                // Recessed dark translucent dial face
                half dialBg = (half)(1.0 - smoothstep(0.66, 0.72, r)) * (half)step(-0.26, p.y);

                // Glowing cyan-to-red outer arc with soft outer halo
                half arcBand = (half)exp(-pow((r - 0.62) / 0.042, 2.0)) * (half)inArc;
                half arcHalo = (half)exp(-pow((r - 0.64) / 0.11, 2.0)) * (half)inArc * 0.35h;
                half redZone = smoothstep(0.75h, 1.45h, (half)ang);
                half3 arcCol = lerp(_CyanColor.rgb, _RedColor.rgb, redZone) * 1.65h;

                // Crisp radial tick marks
                float tickPhase = (ang + maxAng) / (2.0 * maxAng) * 8.0;
                float tickDist = abs(frac(tickPhase + 0.5) - 0.5);
                half tickMask = (half)(1.0 - smoothstep(0.04, 0.12, tickDist)) * (half)exp(-pow((r - 0.49) / 0.055, 2.0)) * (half)inArc;

                // Sweeping glowing orange needle
                float needleAng = lerp(-maxAng * 0.92, maxAng * 0.92, saturate((float)_Progress));
                float2 nDir = float2(sin(needleAng), cos(needleAng));
                float2 perpDir = float2(nDir.y, -nDir.x);
                float along = dot(p, nDir);
                float across = abs(dot(p, perpDir));
                half needleCore = (half)(1.0 - smoothstep(0.014, 0.030, across))
                                * (half)(smoothstep(-0.04, 0.02, along) * (1.0 - smoothstep(0.55, 0.59, along)));
                half needleGlow = (half)exp(-pow(across / 0.05, 2.0))
                                * (half)(smoothstep(-0.04, 0.02, along) * (1.0 - smoothstep(0.54, 0.60, along))) * 0.45h;

                // Metallic hub
                half hubOuter = (half)(1.0 - smoothstep(0.075, 0.095, r));
                half hubInner = (half)(1.0 - smoothstep(0.035, 0.050, r));

                half3 col = half3(0.022h, 0.042h, 0.068h) * dialBg * 0.72h
                          + arcCol * (arcBand + arcHalo)
                          + half3(0.85h, 0.94h, 1.0h) * tickMask * 0.90h
                          + _NeedleColor.rgb * (needleCore * 1.9h + needleGlow)
                          + half3(0.32h, 0.40h, 0.48h) * hubOuter
                          + half3(0.65h, 0.75h, 0.84h) * hubInner;

                half alpha = saturate(dialBg * 0.68h + arcBand + arcHalo + tickMask + needleCore + needleGlow + hubOuter) * IN.color.a;
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
