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
        _ProceduralMode ("Procedural UV Canvas Mode", Float) = 0.0
        _RearCrackScale ("Rear Glass Crack Scale", Range(0.0, 1.0)) = 0.0
        _RefractStrength ("Screen Refraction Strength", Range(0.0, 0.08)) = 0.026
        _SpecIntensity ("Glass Bevel Sparkle Intensity", Range(0.0, 4.0)) = 2.05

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
                float _ProceduralMode;
                float _RearCrackScale;
                float _RefractStrength;
                float _SpecIntensity;
                float4 _CarMatRow0;
                float4 _CarMatRow1;
                float4 _CarMatRow2;
            CBUFFER_END

            float2 GlassHash2(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            // Fast 3x3 Voronoi F2-F1 edge metric for razor-sharp native-resolution micro-crazing inside crushed cores
            void EvalMicroCrystals(float2 p, out float edgeLine, out float facetTint)
            {
                float2 n = floor(p);
                float2 f = frac(p);
                float d1 = 8.0, d2 = 8.0;
                float cellId = 0.0;
                [unroll]
                for (int j = -1; j <= 1; j++)
                {
                    [unroll]
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2((float)i, (float)j);
                        float2 o = GlassHash2(n + g);
                        float2 r = g + o - f;
                        float d = dot(r, r);
                        if (d < d1) { d2 = d1; d1 = d; cellId = o.x; }
                        else if (d < d2) { d2 = d; }
                    }
                }
                float gap = sqrt(d2) - sqrt(d1);
                float aa = max(0.025, length(fwidth(p)) * 1.45);
                edgeLine = 1.0 - smoothstep(0.0, aa, gap);
                facetTint = cellId;
            }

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
                float rearAtten = 1.0;

                if (_ProceduralMode > 0.5)
                {
                    if (_GlassZone < 0.5)
                    {
                        if (c.z > -0.15)
                        {
                            // Full conformal 1:1 metric windshield canvas [0..1] x [0..1] (1.76m wide x 0.95m tall)
                            float windV = (c.y - 1.18) * 0.379 - (c.z - 1.00) * 0.925;
                            uv = float2((c.x + 0.88) / 1.76, windV / 0.95);
                        }
                        else
                        {
                            // Rear backglass / canopy: remain clear unless extreme crash escalates _RearCrackScale
                            uv = float2((c.x + 0.90) / 1.80, (c.z + 2.15) / 1.20);
                            rearAtten = saturate(_RearCrackScale);
                        }
                    }
                    else
                    {
                        // Left & Right Door Windows mapped to dedicated 1.40m x 0.45m procedural fracture canvases
                        uv = float2((c.z + 0.84) / 1.40, (c.y - 1.10) / 0.45);
                    }
                }
                else if (_GlassZone < 0.5)
                {
                    if (c.z > -0.15)
                    {
                        // Legacy static impact offset fallback
                        float windV = (c.y - 1.18) * 0.379 - (c.z - 1.00) * 0.925;
                        float impV = (_ImpactCarPos.y - 1.18) * 0.379 - (_ImpactCarPos.z - 1.00) * 0.925;
                        float2 delta = float2(c.x - _ImpactCarPos.x, windV - impV);
                        uv = delta * 0.52 + 0.5;
                    }
                    else
                    {
                        float2 delta = float2(c.x + 0.08, c.z + 1.52);
                        uv = delta * 0.62 + 0.5;
                    }
                }
                else
                {
                    useSideTempered = true;
                    float zCenter = (_GlassZone < 1.5) ? 0.14 : 0.12;
                    uv = float2(0.68 + (c.z - zCenter) * 0.68, 0.42 + (c.y - 1.28) * 0.68);
                }

                if (rearAtten <= 0.002)
                    return col;

                // Softly attenuate outside [0..1] fracture sheet instead of repeating edges
                float2 edgeDist = min(uv, 1.0 - uv);
                uvFade = smoothstep(-0.02, 0.03, min(edgeDist.x, edgeDist.y)) * rearAtten;
                float2 clampedUV = saturate(uv);

                half4 dat = useSideTempered
                    ? SAMPLE_TEXTURE2D(_SideDataTex, sampler_SideDataTex, clampedUV)
                    : SAMPLE_TEXTURE2D(_WindDataTex, sampler_WindDataTex, clampedUV);

                half3 nEncoded = useSideTempered
                    ? SAMPLE_TEXTURE2D(_SideNormTex, sampler_SideNormTex, clampedUV).rgb
                    : SAMPLE_TEXTURE2D(_WindNormTex, sampler_WindNormTex, clampedUV).rgb;

                float3 tNorm = float3(nEncoded.x * 2.0 - 1.0, nEncoded.y * 2.0 - 1.0, max(0.05, nEncoded.z * 2.0 - 1.0));
                tNorm.xy *= uvFade;

                float3 nWS = normalize(input.normalWS);
                float3 upRef = abs(nWS.y) < 0.92 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 tanWS = normalize(cross(upRef, nWS));
                float3 bitanWS = cross(nWS, tanWS);
                float3 vWS = normalize(GetWorldSpaceViewDir(input.positionWS));

                // Laminated 2-Ply Glass Parallax: second glass sheet offset slightly along eye ray reveals true 3D thickness
                float2 eyeTangent = float2(dot(vWS, tanWS), dot(vWS, bitanWS));
                float2 innerUV = saturate(clampedUV - eyeTangent * 0.0026);
                half4 innerDat = (_ProceduralMode > 0.5 && !useSideTempered)
                    ? SAMPLE_TEXTURE2D(_WindDataTex, sampler_WindDataTex, innerUV)
                    : dat;

                float crack = dat.r * uvFade;
                float darkEdge = max(dat.g, innerDat.g * 0.72) * uvFade;
                float innerEcho = innerDat.r * uvFade;
                float frost = dat.b * uvFade;
                float spreadMask = max(dat.a, innerDat.a * 0.65);

                float t = saturate(_CrackAmount);
                float progGate = (_ProceduralMode > 0.5)
                    ? t
                    : (1.0 - smoothstep(t * 1.18 - 0.14, t * 1.18 + 0.03, 1.0 - spreadMask));
                if (_ProceduralMode <= 0.5 && t >= 0.995) progGate = 1.0;

                crack *= progGate;
                darkEdge *= progGate;
                innerEcho *= progGate;
                frost *= progGate;
                float tiltMag = length(tNorm.xy) * progGate * saturate(spreadMask * 3.0 + crack + frost);

                // Keep untouched glass completely crystal clear
                float shatterMask = saturate(max(max(crack, darkEdge), max(frost, innerEcho * 0.65)) + smoothstep(0.14, 0.55, tiltMag) * 0.14);
                if (shatterMask <= 0.004)
                    return col;

                // Crisp native-resolution micro-crazing inside crushed laminated PVB pockets
                if (_ProceduralMode > 0.5 && (frost > 0.06 || crack > 0.45))
                {
                    float cellEdge = 0.0, cellSeed = 0.0;
                    EvalMicroCrystals(clampedUV * float2(145.0, 78.0), cellEdge, cellSeed);
                    float microMask = saturate((frost * 0.95 + max(0.0, crack - 0.40) * 0.55) * uvFade) * progGate;
                    crack = max(crack, cellEdge * microMask * 0.85);
                    darkEdge = max(darkEdge, cellEdge * microMask * 0.35 * step(0.52, cellSeed));
                }

                // Sharpen fracture ridge contrast against texel smoothing
                float crackCrisp = smoothstep(0.08, 0.72, crack);
                float darkCrisp = smoothstep(0.10, 0.68, darkEdge);
                float echoCrisp = smoothstep(0.16, 0.80, innerEcho);

                float3 shardN = normalize(nWS + tanWS * (tNorm.x * progGate * 1.55) + bitanWS * (tNorm.y * progGate * 1.55));
                Light mainLight = GetMainLight();
                float3 refrDir = normalize(-vWS + shardN * (_RefractStrength * 12.0 * progGate));
                half3 envTint = lerp(half3(0.06h, 0.12h, 0.14h), half3(0.46h, 0.68h, 0.78h), saturate(refrDir.y * 0.5 + 0.5));
                half3 refracted = envTint * lerp(half3(1.0h, 1.0h, 1.0h), _GlassTint.rgb, saturate(tiltMag * 0.95));
                float3 hWS = normalize(mainLight.direction + vWS);
                float spec = pow(saturate(dot(shardN, hWS)), 72.0) * _SpecIntensity;
                float skyGlint = pow(saturate(dot(shardN, normalize(float3(-0.15, 0.85, 0.50) + vWS))), 18.0) * 0.62;
                float fresnel = pow(1.0 - saturate(dot(shardN, vWS)), 2.5);

                // 1) Total Internal Reflection dark emerald-charcoal cleavage shadow (2-ply offset creates 3D glass thickness)
                half3 tirTint = half3(0.015h, 0.048h, 0.056h);
                half3 glassRgb = lerp(refracted, tirTint, saturate(darkCrisp * 0.98));

                // 2) Inner-ply faint seafoam refraction echo beneath the outer fracture line
                half3 echoCol = half3(0.46h, 0.86h, 0.82h) * (0.45h + (half)skyGlint * 0.55h);
                glassRgb = lerp(glassRgb, echoCol, saturate(echoCrisp * (1.0 - crackCrisp) * 0.58));

                // 3) Outer-ply razor-sharp aqua-emerald glass cleavage bevel + blinding sun specular glints
                half specStrength = (half)saturate(spec * 1.15 + skyGlint * 0.92 + fresnel * 0.75);
                half3 laminatedAquaEdge = lerp(half3(0.72h, 0.98h, 0.93h), half3(1.00h, 1.00h, 1.00h), saturate(spec * 0.85 + fresnel * 0.55));
                half3 crackHighlightCol = laminatedAquaEdge * (mainLight.color * 0.78h + half3(0.42h, 0.48h, 0.50h)) * (0.58h + specStrength * 0.85h);
                glassRgb = lerp(glassRgb, crackHighlightCol, saturate(crackCrisp * (0.64 + 0.36 * specStrength)));
                glassRgb += half3(0.95h, 1.00h, 0.99h) * (spec * (0.30 + crackCrisp * 1.25));

                // 4) Pulverized chalk-white / ice-aqua PVB crush crater
                half3 pvbBase = lerp(_FrostTint.rgb, half3(0.84h, 0.98h, 0.95h), 0.48h);
                half3 pvbLit = pvbBase * saturate(0.80h + 0.30h * (half)saturate(dot(nWS, mainLight.direction) * 0.5 + 0.5));
                glassRgb = lerp(glassRgb, pvbLit, saturate(frost * 0.90));

                // 5) Subtle shard Fresnel glint without washing out transparent un-cracked pockets
                glassRgb += half3(0.54h, 0.82h, 0.85h) * (fresnel * saturate(tiltMag * 1.25) * 0.24);

                half edgeAlpha = saturate(max(max(crackCrisp * 1.05h, darkCrisp * 0.98h), max(frost * 0.92h, echoCrisp * 0.48h)) + (half)(tiltMag * 0.08));
                half outAlpha = saturate(max(col.a, edgeAlpha));
                return half4(glassRgb, outAlpha);
            }
            ENDHLSL
        }
    }
}
