Shader "UI/HUDCanopyBrowHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _GlassColor ("Optical Glass Color", Color) = (0.045, 0.22, 0.32, 0.36)
        _BorderColor ("Feathered Rim Color", Color) = (0.34, 0.92, 1.0, 1.0)
        _GlowIntensity ("Border Glow", Range(0.2, 4.0)) = 1.30
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _RaceMode ("Race Mode", Range(0.0, 1.0)) = 0.0
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" "RenderPipeline"="UniversalPipeline" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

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
                float4 _Color;
                float4 _GlassColor;
                float4 _BorderColor;
                float _GlowIntensity;
                float _BoostActive;
                float _RaceMode;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color * _Color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float2 uv = IN.uv;
                float ax = abs(uv.x - 0.5) * 2.0; // 0 = center, 1 = quad edges

                // Quad safety envelope ensures alpha == 0 cleanly well inside quad bounds (ZERO edge patch clipping!)
                float quadMask = smoothstep(0.0, 0.14, uv.y) * smoothstep(1.0, 0.86, uv.y)
                               * smoothstep(0.0, 0.06, uv.x) * smoothstep(1.0, 0.94, uv.x);

                // Exact Concept 1 gull-wing visor silhouette (widens shelf cleanly in Race Mode while keeping Endless Mode identical)
                float ramp = smoothstep(lerp(0.63, 0.74, _RaceMode), lerp(0.81, 0.89, _RaceMode), ax);
                float yBot = lerp(0.24, 0.65, ramp);
                float yTop = 0.79;

                // Soft feathered outer wing dissolve across the horizontal shelf tips
                float wingFade = smoothstep(lerp(0.96, 0.985, _RaceMode), lerp(0.75, 0.85, _RaceMode), ax);

                // Translucent frosted glass interior (soft feathered bottom edge, zero hard boxy edge!)
                float insideTop = smoothstep(yTop + 0.035, yTop - 0.015, uv.y);
                float insideBot = smoothstep(yBot - 0.025, yBot + 0.022, uv.y);
                float glassFill = insideTop * insideBot * wingFade;

                // TOP-ONLY highlight border rail + subtle atmospheric top glow ("mela tha highlight border varum")
                float topRailFade = smoothstep(lerp(0.96, 0.985, _RaceMode), lerp(0.66, 0.78, _RaceMode), ax);
                float dyTop = uv.y - yTop;
                float topHighlight = exp(-pow((dyTop + 0.010) / 0.014, 2.0)) * topRailFade * 0.72;
                float topBloomHalo = exp(-pow(dyTop / 0.045, 2.0)) * topRailFade * 0.22;

                // BOTTOM: ZERO bright highlight line! Instead soft diffused upward inner tint + mild downward scatter feather glow ("kizha highlight illama mild glow feather + scatter")
                float distBelow = max(0.0, yBot - uv.y);
                float inRamp = smoothstep(lerp(0.61, 0.72, _RaceMode), lerp(0.67, 0.78, _RaceMode), ax)
                             * smoothstep(lerp(0.83, 0.91, _RaceMode), lerp(0.77, 0.85, _RaceMode), ax);
                float perpBelow = distBelow / sqrt(1.0 + inRamp * 0.35);
                float bottomFadeMask = smoothstep(lerp(0.92, 0.97, _RaceMode), lerp(0.68, 0.80, _RaceMode), ax);

                // Subtle mild frosted inner edge scatter right above bottom contour + gentle downward atmospheric scatter below
                float innerBottomFeather = exp(-pow(max(0.0, uv.y - yBot) / 0.055, 2.0)) * insideBot * glassFill * 0.28;
                float belowScatterGlow = exp(-pow(perpBelow / 0.085, 2.0)) * (1.0 - insideBot * 0.65) * bottomFadeMask * 0.16;
                float belowWideMist = exp(-pow(perpBelow / 0.165, 2.0)) * smoothstep(yBot + 0.02, yBot - 0.02, uv.y) * bottomFadeMask * 0.075;

                // Razor-crisp delicate etched glass dividers (Endless: Nitro | NearMiss | Score; Race: Nitro | LiveTrack | Stats)
                float divFadeY = smoothstep(yBot + 0.06, yBot + 0.18, uv.y) * smoothstep(yTop - 0.05, yTop - 0.16, uv.y);
                float div1X = lerp(0.481, 0.382, _RaceMode);
                float div2X = lerp(0.665, 0.650, _RaceMode);
                float div1 = exp(-pow((uv.x - div1X) * 720.0, 2.0)) * divFadeY;
                float div2 = exp(-pow((uv.x - div2X) * 720.0, 2.0)) * divFadeY;
                float dividers = (div1 + div2) * 0.38 * glassFill;

                float boostMult = _GlowIntensity * (1.0 + 0.25 * _BoostActive);
                float3 topRgb = _BorderColor.rgb * boostMult;
                float3 scatterRgb = lerp(_GlassColor.rgb * 1.45, _BorderColor.rgb * 0.85, 0.55);
                float glassRgbBoost = lerp(1.0, 0.58, _RaceMode);
                float3 glassRgb = _GlassColor.rgb * glassRgbBoost * (0.95 + 0.20 * smoothstep(yBot, yTop, uv.y));

                float glassAlphaBase = lerp(_GlassColor.a, saturate(_GlassColor.a * 1.45 + 0.16), _RaceMode);
                float glassA = glassFill * glassAlphaBase;
                float topA = saturate(topHighlight + topBloomHalo);
                float scatterA = saturate(innerBottomFeather + belowScatterGlow + belowWideMist);

                float totalA = saturate(glassA + scatterA + topA + dividers) * quadMask * IN.color.a;
                float3 outRgb = glassRgb * glassA
                              + scatterRgb * scatterA
                              + topRgb * (topA + dividers);
                outRgb /= max(glassA + scatterA + topA + dividers, 0.001);

                return half4(outRgb, totalA);
            }
            ENDHLSL
        }
    }
}
