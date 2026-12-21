Shader "UI/HUDPillarRPMHDR"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _RpmNorm ("RPM Normalized", Range(0.0, 1.0)) = 0.35
        _BoostActive ("Boost Active", Range(0.0, 1.0)) = 0.0
        _GlowIntensity ("HDR Glow", Range(0.2, 4.0)) = 1.65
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
                float _RpmNorm;
                float _BoostActive;
                float _GlowIntensity;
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
                float v = saturate(uv.y); // 0 = bottom windshield corner, 1 = top brow corner

                // Wide sculpted A-pillar curve spine leaving generous space on left for 2 curved car-side feather border lines
                float topBend = pow(saturate((v - 0.60) / 0.40), 1.85);
                float spine = 0.66 - 0.045 * sin(v * 3.14159265) - 0.13 * topBend;

                // Two graceful car-side feather curves flaring outward at upper windshield shoulder & wrapping bottom cowl corner
                float flareTop = -0.115 * pow(saturate((v - 0.66) / 0.34), 1.75);
                float curveBot = +0.105 * pow(saturate((0.18 - v) / 0.18), 1.65);

                float uOuterBorder1 = spine - 0.235 + flareTop + curveBot;
                float uInnerBorder2 = spine - 0.115 + 0.35 * flareTop + 0.62 * curveBot;

                float featherEnd1 = smoothstep(0.02, 0.22, v) * smoothstep(0.995, 0.70, v);
                float featherEnd2 = smoothstep(0.035, 0.18, v) * smoothstep(0.94, 0.74, v);

                // Two crisp anti-aliased curved cyan-white border lines with Gaussian halos (zero long exponential edge patches!)
                float line1Core = exp(-pow((uv.x - uOuterBorder1) / 0.013, 2.0)) * featherEnd1 * 0.90;
                float line1Halo = exp(-pow((uv.x - uOuterBorder1) / 0.028, 2.0)) * featherEnd1 * 0.22;
                float line2Core = exp(-pow((uv.x - uInnerBorder2) / 0.011, 2.0)) * featherEnd2 * 0.94;
                float line2Halo = exp(-pow((uv.x - uInnerBorder2) / 0.024, 2.0)) * featherEnd2 * 0.22;

                // Subtle cowl glass corner wrap feather line near bottom-right beneath crimson tip
                float uCowlRim = spine + 0.082 + 0.62 * curveBot;
                float cowlFeather = smoothstep(0.02, 0.14, v) * smoothstep(0.38, 0.12, v);
                float cowlLine = exp(-pow((uv.x - uCowlRim) / 0.007, 2.0)) * cowlFeather * 0.45;

                // Smoothly feathered dark translucent channel between Outer Border 1 and blades (soft ends at top & bottom!)
                float chanClip = smoothstep(0.06, 0.19, v) * smoothstep(0.92, 0.77, v);
                float leftChanMask = smoothstep(uOuterBorder1 - 0.015, uOuterBorder1 + 0.025, uv.x);
                float rightChanMask = 1.0 - smoothstep(spine + 0.045, spine + 0.095, uv.x);
                float sleeveMask = leftChanMask * rightChanMask * chanClip;

                // Colored blades sit in [0.09..0.88] tapering gracefully to crescent tips inside the double curves
                float bladeV = saturate((v - 0.09) / 0.79);
                float tipTaper = smoothstep(0.0, 0.14, bladeV) * smoothstep(1.0, 0.82, bladeV);
                float bladeHalfW = 0.072 * (0.30 + 0.70 * tipTaper);
                float distX = abs(uv.x - spine);
                float bladeEnd = smoothstep(0.09, 0.135, v) * smoothstep(0.89, 0.835, v);
                float barMask = (1.0 - smoothstep(bladeHalfW - 0.016, bladeHalfW + 0.012, distX)) * bladeEnd;

                // 5 elongated diagonal-cut blades matching Concept 1 (Cyan upper -> Golden-Amber mid -> Crimson bottom)
                float vDiag = saturate((1.0 - bladeV) + (uv.x - spine) * 0.25);
                float segPos = vDiag * 5.0;
                float segId = floor(clamp(segPos, 0.0, 4.999));
                float segFrac = frac(segPos);
                float segGap = smoothstep(0.032, 0.068, segFrac) * smoothstep(0.968, 0.932, segFrac);
                float segNorm = (segId + 0.5) / 5.0;

                float activeFill = smoothstep(segNorm - 0.12, segNorm + 0.04, _RpmNorm);

                // Saturated Concept 1 jewel tones (avoiding pale yellow blowout!)
                float3 cyanCol = float3(0.14, 0.88, 1.00);
                float3 amberCol = float3(1.00, 0.56, 0.08);
                float3 redCol = float3(1.00, 0.13, 0.14);
                float3 zoneCol = lerp(cyanCol, amberCol, smoothstep(0.34, 0.44, segNorm));
                zoneCol = lerp(zoneCol, redCol, smoothstep(0.76, 0.84, segNorm));

                float redFlash = (_RpmNorm > 0.86 && segNorm > 0.76) ? (0.90 + 0.24 * sin(_Time.y * 28.0)) : 1.0;

                // Subtle soft radial core highlight inside each blade + deep saturated glass standby
                float bladeCore = 1.0 - 0.25 * saturate(distX / max(bladeHalfW, 0.01));
                float3 sleeveBg = float3(0.012, 0.032, 0.052);
                float sleeveA = sleeveMask * 0.68;

                float3 segColLit = zoneCol * (_GlowIntensity * 1.02 * bladeCore * redFlash * (1.0 + 0.24 * _BoostActive));
                float3 segColStandby = zoneCol * (0.44 + 0.42 * (1.0 - bladeCore));
                float3 cellRgb = lerp(segColStandby, segColLit, activeFill);
                float cellMask = barMask * segGap;

                float3 curveTint = float3(0.50, 0.94, 1.00) * _GlowIntensity;
                float curvesA = saturate(line1Core + line1Halo + line2Core + line2Halo + cowlLine);

                float3 bodyRgb = lerp(sleeveBg, cellRgb, cellMask);
                float bodyA = saturate(max(sleeveA, cellMask * 0.92));

                float3 outRgb = bodyRgb * (1.0 - curvesA * 0.5) + curveTint * curvesA;
                float quadMask = smoothstep(0.0, 0.05, uv.x) * smoothstep(1.0, 0.95, uv.x) * smoothstep(0.0, 0.02, uv.y) * smoothstep(1.0, 0.98, uv.y);
                float outAlpha = saturate(max(bodyA, curvesA * 0.95)) * quadMask * IN.color.a;
                return half4(outRgb, outAlpha);
            }
            ENDHLSL
        }
    }
}
