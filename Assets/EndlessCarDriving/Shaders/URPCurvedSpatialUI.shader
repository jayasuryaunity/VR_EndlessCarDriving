Shader "EndlessCarDriving/URPCurvedSpatialUI"
{
    Properties
    {
        _MainTex ("UI RenderTexture", 2D) = "white" {}
        _GlassTint ("Feathered Glass Tint", Color) = (0.06, 0.16, 0.25, 0.34)
        _EdgeGlowColor ("Rim Glow Color", Color) = (0.35, 0.88, 1.0, 0.90)
        _FeatherSize ("Edge Feather Width", Range(0.01, 0.25)) = 0.06
        _CornerRadius ("Corner Feather", Range(0.01, 0.15)) = 0.045
        _FeatherSide ("Inner Fade Side (-1=Left, +1=Right, 0=None)", Range(-1.0, 1.0)) = 0.0
        _AlphaMult ("Master Alpha", Range(0.0, 1.5)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+40"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CurvedSpatialUI"
            Blend One OneMinusSrcAlpha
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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _GlassTint;
                half4 _EdgeGlowColor;
                half _FeatherSize;
                half _CornerRadius;
                half _FeatherSide;
                half _AlphaMult;
            CBUFFER_END

            float roundedBoxSDF(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return min(max(q.x, q.y), 0.0) + length(max(q, 0.0)) - r;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            // The panel textures hold about 2.5 texels per headset pixel, so one trilinear tap reads a blurred mip.
            // Four taps on a rotated grid, each one mip sharper, cover the same pixel: crisp text without shimmer.
            half4 SampleUI(float2 uv)
            {
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);
                half4 c = SAMPLE_TEXTURE2D_BIAS(_MainTex, sampler_MainTex, uv + dx * 0.125 + dy * 0.375, -1.0);
                c += SAMPLE_TEXTURE2D_BIAS(_MainTex, sampler_MainTex, uv - dx * 0.125 - dy * 0.375, -1.0);
                c += SAMPLE_TEXTURE2D_BIAS(_MainTex, sampler_MainTex, uv + dx * 0.375 - dy * 0.125, -1.0);
                c += SAMPLE_TEXTURE2D_BIAS(_MainTex, sampler_MainTex, uv - dx * 0.375 + dy * 0.125, -1.0);
                return c * 0.25h;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half4 ui = SampleUI(IN.uv);

                // Pure transparent mode (e.g., CenterMode) renders ONLY the UI elements cleanly
                if (_EdgeGlowColor.a < 0.01h && _GlassTint.a < 0.01h)
                {
                    return half4(ui.rgb, ui.a) * _AlphaMult;
                }

                // Signed distance inside UV [0..1] for sleek open-ended feathered HUD wings
                float2 centered = IN.uv - 0.5;
                float sdf = roundedBoxSDF(centered, float2(0.478, 0.478), _CornerRadius);

                // Analytical screen-pixel AA prevents sub-pixel 1px border & rim shimmer in VR
                half sdfPx = (half)max(fwidth(sdf), 0.0008);
                half outerMask = 1.0h - smoothstep(-0.015h - sdfPx, 0.022h + sdfPx, sdf);

                // True reference inner-side feather dissolve:
                // Strong, crisp, luminous outer edge + top/bottom borders across outer ~58% of wing,
                // then BOTH border & glass mist feather smoothly out to 0.00 before the windshield center!
                half innerFade = 1.0h;
                if (_FeatherSide > 0.5h)
                {
                    innerFade = 1.0h - smoothstep(0.52h, 0.95h, (half)IN.uv.x);
                }
                else if (_FeatherSide < -0.5h)
                {
                    innerFade = 1.0h - smoothstep(0.48h, 0.05h, (half)IN.uv.x);
                }
                half mistBalance   = pow(saturate(innerFade), 0.72h);
                half borderBalance = pow(saturate(innerFade), 1.25h);

                // Luminous electric ice-white-cyan rim matching reference LeftWing/RightWing border intensity
                half innerMist    = smoothstep(-_FeatherSize, -0.002h, sdf) * outerMask * borderBalance;
                half rimHairline  = (1.0h - smoothstep(0.0h, max(0.0024h, sdfPx * 1.45h), abs(sdf))) * outerMask * borderBalance;
                half rimHotCore   = (1.0h - smoothstep(0.0h, max(0.0014h, sdfPx * 0.95h), abs(sdf))) * outerMask * borderBalance;
                half outerWhisper = (1.0h - smoothstep(0.0h, 0.015h, max(sdf, 0.0h))) * 0.30h * borderBalance;

                // Cool frosted diagonal sheen across upper outer region
                half sheen = saturate(0.28h - (IN.uv.x * 0.28h + (1.0h - IN.uv.y) * 0.28h)) * 0.20h * mistBalance;

                half3 glassRgb = _GlassTint.rgb
                               + _EdgeGlowColor.rgb * (innerMist * 0.24h + rimHairline * 0.95h + sheen)
                               + half3(0.88h, 0.98h, 1.0h) * (rimHotCore * 0.55h);
                half glassAlpha = (_GlassTint.a * outerMask * mistBalance)
                                + (innerMist * 0.14h + rimHairline * 0.85h + rimHotCore * 0.35h)
                                + outerWhisper * _EdgeGlowColor.a;
                glassAlpha = saturate(glassAlpha);

                // Premultiplied OVER compositing: UI text & widgets stay crisp across the full panel width
                half3 premulGlass = glassRgb * glassAlpha;
                half uiCoverage = saturate(max(ui.a, max(ui.r, max(ui.g, ui.b)) * 0.42h));
                half3 finalRgb = (premulGlass * (1.0h - ui.a) + ui.rgb) * _AlphaMult;
                half finalAlpha = saturate((glassAlpha * (1.0h - ui.a) + max(ui.a, uiCoverage * 0.88h)) * _AlphaMult);

                return half4(finalRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
}
