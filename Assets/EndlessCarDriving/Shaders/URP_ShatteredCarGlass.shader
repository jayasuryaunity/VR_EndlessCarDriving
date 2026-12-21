Shader "EndlessCarDriving/URP_ShatteredCarGlass"
{
    Properties
    {
        _RestColor ("Rest Glass Color", Color) = (0.259, 0.457, 0.562, 0.09)
        _CrackAmount ("Crack Progress", Range(0.0, 1.0)) = 0.0
        _GlassTint ("Broken Glass Tint", Color) = (0.84, 0.95, 0.93, 1.0)
        _FrostTint ("Laminated PVB Crush Tint", Color) = (0.86, 0.91, 0.94, 1.0)
        _ImpactCarPos ("Windshield Impact CarPos", Vector) = (-0.34, 1.35, 0.54, 0.0)
        _GlassZone ("Glass Zone (0=FrontRear, 1=Left, 2=Right)", Float) = 0.0
        _RefractStrength ("Screen Refraction Strength", Range(0.0, 0.08)) = 0.026
        _SpecIntensity ("Glass Bevel Sparkle Intensity", Range(0.0, 4.0)) = 1.65

        _CarMatRow0 ("CarFromObj Row 0", Vector) = (1, 0, 0, 0)
        _CarMatRow1 ("CarFromObj Row 1", Vector) = (0, 1, 0, 0)
        _CarMatRow2 ("CarFromObj Row 2", Vector) = (0, 0, 1, 0)

        [NoScaleOffset] _WindDataTex ("Windshield Shatter Data", 2D) = "black" {}
        [NoScaleOffset] _WindNormTex ("Windshield Shatter Normal", 2D) = "bump" {}
        [NoScaleOffset] _SideDataTex ("Side Tempered Data", 2D) = "black" {}
        [NoScaleOffset] _SideNormTex ("Side Tempered Normal", 2D) = "bump" {}
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+15"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ShatteredCarGlassRefractive"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 carPos     : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_WindDataTex); SAMPLER(sampler_WindDataTex);
            TEXTURE2D(_WindNormTex); SAMPLER(sampler_WindNormTex);
            TEXTURE2D(_SideDataTex); SAMPLER(sampler_SideDataTex);
            TEXTURE2D(_SideNormTex); SAMPLER(sampler_SideNormTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _RestColor;
                float _CrackAmount;
                half4 _GlassTint;
                half4 _FrostTint;
                float4 _ImpactCarPos;
                float _GlassZone;
                float _RefractStrength;
                float _SpecIntensity;
                float4 _CarMatRow0;
                float4 _CarMatRow1;
                float4 _CarMatRow2;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vpi = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vpi.positionCS;
                output.positionWS = vpi.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);

                float4 pOS = float4(input.positionOS.xyz, 1.0);
                output.carPos = float3(
                    dot(_CarMatRow0, pOS),
                    dot(_CarMatRow1, pOS),
                    dot(_CarMatRow2, pOS)
                );
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 col = _RestColor;
                if (_CrackAmount <= 0.002)
                    return col;

                float3 c = input.carPos;
                float2 uv = float2(0.5, 0.5);
                bool useSideTempered = false;
                float uvFade = 1.0;

                if (_GlassZone < 0.5)
                {
                    if (c.z > -0.15)
                    {
                        // Sloped Front Windshield 1:1 metric coordinates anchored at driver impact point
                        float windV = (c.y - 1.18) * 0.379 - (c.z - 1.00) * 0.925;
                        float impV = (_ImpactCarPos.y - 1.18) * 0.379 - (_ImpactCarPos.z - 1.00) * 0.925;
                        float2 delta = float2(c.x - _ImpactCarPos.x, windV - impV);
                        uv = delta * 0.52 + 0.5;
                    }
                    else
                    {
                        // Rear Backglass / Roof canopy
                        float2 delta = float2(c.x + 0.08, c.z + 1.52);
                        uv = delta * 0.62 + 0.5;
                    }
                }
                else
                {
                    // Left & Right Door Windows: Tempered diced crystal glass impact near side-mirror corner
                    useSideTempered = true;
                    float zCenter = (_GlassZone < 1.5) ? 0.14 : 0.12;
                    uv = float2(0.68 + (c.z - zCenter) * 0.68, 0.42 + (c.y - 1.28) * 0.68);
                }

                // Softly attenuate outside [0..1] fracture sheet instead of repeating edges
                float2 edgeDist = min(uv, 1.0 - uv);
                uvFade = smoothstep(-0.02, 0.04, min(edgeDist.x, edgeDist.y));
                float2 clampedUV = saturate(uv);

                half4 dat = useSideTempered
                    ? SAMPLE_TEXTURE2D(_SideDataTex, sampler_SideDataTex, clampedUV)
                    : SAMPLE_TEXTURE2D(_WindDataTex, sampler_WindDataTex, clampedUV);

                half3 nEncoded = useSideTempered
                    ? SAMPLE_TEXTURE2D(_SideNormTex, sampler_SideNormTex, clampedUV).rgb
                    : SAMPLE_TEXTURE2D(_WindNormTex, sampler_WindNormTex, clampedUV).rgb;

                float3 tNorm = float3(nEncoded.x * 2.0 - 1.0, nEncoded.y * 2.0 - 1.0, max(0.05, nEncoded.z * 2.0 - 1.0));
                tNorm.xy *= uvFade;

                float crack = dat.r * uvFade;
                float darkEdge = dat.g * uvFade;
                float frost = dat.b * uvFade;
                float spreadMask = dat.a; // 1 near epicenter -> 0 toward far corners

                float t = saturate(_CrackAmount);
                float progGate = 1.0 - smoothstep(t * 1.18 - 0.14, t * 1.18 + 0.03, 1.0 - spreadMask);
                if (t >= 0.995) progGate = 1.0;

                crack *= progGate;
                darkEdge *= progGate;
                frost *= progGate;
                float tiltMag = length(tNorm.xy) * progGate;

                // Physical optical visibility mask: skip opaque resample on untouched smooth glass
                float shatterMask = saturate(max(max(crack, darkEdge), frost) + smoothstep(0.04, 0.35, tiltMag));
                if (shatterMask <= 0.004)
                    return col;

                // URP True Screen-Space Refraction + subtle chromatic dispersion along tilted glass shards
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float2 refractOffset = tNorm.xy * (_RefractStrength * progGate);
                half3 bgR = SampleSceneColor(screenUV + refractOffset * 1.14).rgb;
                half3 bgG = SampleSceneColor(screenUV + refractOffset).rgb;
                half3 bgB = SampleSceneColor(screenUV + refractOffset * 0.86).rgb;
                half3 refracted = half3(bgR.r, bgG.g, bgB.b);

                // Automotive glass slight green-teal internal absorption proportional to shard tilt
                refracted *= lerp(half3(1.0h, 1.0h, 1.0h), _GlassTint.rgb, saturate(tiltMag * 0.95));

                // Construct world-space perturbed glass normal for real directional sun specular glints & Fresnel
                float3 nWS = normalize(input.normalWS);
                float3 upRef = abs(nWS.y) < 0.92 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 tanWS = normalize(cross(upRef, nWS));
                float3 bitanWS = cross(nWS, tanWS);
                float3 shardN = normalize(nWS + tanWS * (tNorm.x * progGate * 1.35) + bitanWS * (tNorm.y * progGate * 1.35));

                float3 vWS = normalize(GetWorldSpaceViewDir(input.positionWS));
                Light mainLight = GetMainLight();
                float3 hWS = normalize(mainLight.direction + vWS);
                float spec = pow(saturate(dot(shardN, hWS)), 88.0) * _SpecIntensity;
                float skyGlint = pow(saturate(dot(shardN, normalize(float3(-0.15, 0.85, 0.50) + vWS))), 22.0) * 0.34;
                float fresnel = pow(1.0 - saturate(dot(shardN, vWS)), 3.6);

                // Real glass crack optical shading:
                // 1) Total Internal Reflection dark bottle-green/charcoal seam inside cleavage edge
                half3 tirTint = refracted * half3(0.10h, 0.16h, 0.18h);
                half3 glassRgb = lerp(refracted, tirTint, saturate(darkEdge * 0.88));

                // 2) Bevel light scatter + directional sun glint (NO flat chalky outline in shadow!)
                half specStrength = (half)saturate(spec + skyGlint * 0.75 + fresnel * 0.55);
                half glintVal = (half)saturate(0.05 + specStrength * 1.15);
                half3 crackHighlightCol = half3(0.84h, 0.93h, 0.98h) * mainLight.color + half3(0.10h, 0.14h, 0.17h);
                glassRgb = lerp(glassRgb, crackHighlightCol * glintVal, saturate(crack * (0.14 + 0.82 * specStrength)));
                glassRgb += half3(0.96h, 0.99h, 1.0h) * (spec * (0.28 + crack * 0.85));

                // 3) Translucent milky PVB delamination haze around core crush & inner fractured pockets
                half3 pvbLit = _FrostTint.rgb * saturate(0.55h + 0.45h * (half)saturate(dot(nWS, mainLight.direction) * 0.5 + 0.5));
                glassRgb = lerp(glassRgb, pvbLit, saturate(frost * 0.72));

                // Subtle sky Fresnel sheen on tilted broken fragments
                glassRgb += half3(0.52h, 0.66h, 0.78h) * (fresnel * saturate(tiltMag * 1.4) * 0.48);

                half outAlpha = saturate(max(col.a, shatterMask));
                return half4(glassRgb, outAlpha);
            }
            ENDHLSL
        }
    }
}
