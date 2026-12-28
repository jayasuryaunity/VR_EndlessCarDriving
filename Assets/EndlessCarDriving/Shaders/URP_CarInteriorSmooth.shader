Shader "EndlessCarDriving/URP_CarInteriorSmooth"
{
    Properties
    {
        _BaseMap ("Albedo (RGBA)", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.85
        _Metallic ("Metallic", Range(0, 1)) = 0.0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        _AlphaClip ("Alpha Clip (0/1)", Float) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0.05, 0.9)) = 0.35
        _AlphaToMask ("Alpha To Mask (0/1)", Float) = 0.0
        _EdgeSoftness ("Soft Edge Feather", Range(0, 1)) = 0.55
        _SpecularAA ("Specular Anti-Aliasing", Range(0, 2)) = 1.15
        _MipBias ("Mip Soft Bias", Range(-0.75, 1.0)) = 0.0
        _UiBacklight ("UI Backlight Boost", Range(0, 2.5)) = 0.0
        _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)

        [Header(Thin alpha detail such as stitching)]
        _ThinDetail ("Keep Thin Detail At Distance (0/1)", Range(0, 1)) = 0.0

        [Header(Metal trim painted from one atlas swatch)]
        _TrimUvRect ("Trim Swatch UV (xMin yMin xMax yMax)", Vector) = (0, 0, 0, 0)
        _TrimColor ("Trim Metal Color", Color) = (0.80, 0.83, 0.88, 1)
        _TrimMetallic ("Trim Metallic", Range(0, 1)) = 0.0
        _TrimSmoothness ("Trim Smoothness", Range(0, 1)) = 0.85
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back
        ZWrite On
        ZTest LEqual
        AlphaToMask [_AlphaToMask]

        Pass
        {
            Name "CarInteriorSmoothForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local _NORMALMAP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 tangentWS  : TEXCOORD2;
                float3 bitanWS    : TEXCOORD3;
                float2 uv         : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                float3 cabinUvw   : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            float4 _BaseMap_TexelSize;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4  _BaseColor;
                float  _BumpScale;
                float  _Metallic;
                float  _Smoothness;
                float  _AlphaClip;
                float  _Cutoff;
                float  _AlphaToMask;
                float  _EdgeSoftness;
                float  _SpecularAA;
                float  _MipBias;
                float  _UiBacklight;
                half4  _EmissionColor;
                float  _ThinDetail;
                float4 _TrimUvRect;
                half4  _TrimColor;
                float  _TrimMetallic;
                float  _TrimSmoothness;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;

            // Light of the LED lines, baked by CockpitAmbientBuilder. rgb = direction it comes from, a = sqrt(amount / 16).
            TEXTURE3D(_CabinAmbientVolume); SAMPLER(sampler_CabinAmbientVolume);
            float4x4 _CabinAmbientToVolume;
            float4x4 _CabinAmbientToWorld;
            half4 _CabinAmbientColor;   // a = 0 while the lines are off
            half  _CabinAmbientStrength;

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = normInputs.normalWS;
                OUT.tangentWS  = normInputs.tangentWS;
                OUT.bitanWS    = normInputs.bitangentWS;
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                // Read the light a little in front of the surface, not inside the panel
                OUT.cabinUvw   = _CabinAmbientColor.a > 0.0h ? mul(_CabinAmbientToVolume, float4(posInputs.positionWS + normInputs.normalWS * 0.02, 1.0)).xyz : 0.0;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                half4 centerTex = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, _MipBias);
                half3 albedo = centerTex.rgb * _BaseColor.rgb;
                half outAlpha = centerTex.a * _BaseColor.a;

                // Door handles and trim strips share the switch atlas but sample a single grey swatch,
                // so only that swatch becomes metal and the buttons and icons keep their own look.
                float2 atlasUv = frac(IN.uv);
                float2 inTrim = step(_TrimUvRect.xy, atlasUv) * step(atlasUv, _TrimUvRect.zw);
                float trimMask = inTrim.x * inTrim.y * step(0.001, _TrimMetallic);
                albedo = lerp(albedo, _TrimColor.rgb, (half)trimMask);
                float surfMetallic = lerp(_Metallic, _TrimMetallic, trimMask);
                float surfSmoothness = lerp(_Smoothness, _TrimSmoothness, trimMask);

                #ifdef _ALPHATEST_ON
                if (_AlphaClip > 0.5)
                {
                    float softAlpha = (float)outAlpha;
                    float aaAlpha;
                    if (_ThinDetail > 0.5)
                    {
                        // Threads fill about 4% of the texture, so mip averaging drops their alpha below any fixed
                        // cutoff at seat distance. Compare against the peak alpha each mip still holds instead.
                        float lod = CALCULATE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, IN.uv) + _MipBias;
                        float peak = clamp(0.25 * exp2((6.0 - lod) * 1.2), 0.10, 0.92);
                        aaAlpha = smoothstep(0.22, 0.62, softAlpha / peak);
                    }
                    else
                    {
                    // Same foliage derivative + 4-tap neighbor feathering to erase harsh 1-bit edge flicker
                    if (outAlpha > 0.005h && outAlpha < 0.985h)
                    {
                        float2 texelStep = max(_BaseMap_TexelSize.xy, float2(0.0005, 0.0005)) * lerp(0.85, 1.35, _EdgeSoftness);
                        half tapN = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(0.0,  texelStep.y), _MipBias + 0.15).a * _BaseColor.a;
                        half tapS = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(0.0, -texelStep.y), _MipBias + 0.15).a * _BaseColor.a;
                        half tapE = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2( texelStep.x, 0.0), _MipBias + 0.15).a * _BaseColor.a;
                        half tapW = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv + float2(-texelStep.x, 0.0), _MipBias + 0.15).a * _BaseColor.a;
                        softAlpha = (float)outAlpha * 0.52 + ((float)tapN + (float)tapS + (float)tapE + (float)tapW) * 0.12;
                    }
                    float fw = clamp(fwidth(softAlpha) * 1.10 + _EdgeSoftness * 0.09, 0.045, 0.30);
                    aaAlpha = saturate((softAlpha - _Cutoff) / fw + 0.5);
                    }
                    clip(aaAlpha - 0.02);
                    outAlpha = (half)aaAlpha;
                }
                else
                {
                    outAlpha = 1.0h;
                }
                #else
                outAlpha = 1.0h;
                #endif

                float3 N = normalize(IN.normalWS);

                #ifdef _NORMALMAP
                if (_BumpScale > 0.01)
                {
                    // Suppress micro-grain normal aliasing (perforated leather, speaker grilles, carbon weave)
                    float uvDeriv = length(fwidth(IN.uv));
                    float normalAA = 1.0 - saturate(uvDeriv * 14.0);
                    float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_BumpMap, sampler_BumpMap, IN.uv, _MipBias + 0.35), _BumpScale * normalAA);
                    float3 T = normalize(IN.tangentWS);
                    float3 B = normalize(IN.bitanWS);
                    N = normalize(T * tNorm.x + B * tNorm.y + N * tNorm.z);
                }
                #endif

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Screen-space derivative Specular Anti-Aliasing (Toksvig-style variance clamp) eliminates interior & bezel shimmer
                float3 dndx = ddx(N);
                float3 dndy = ddy(N);
                float variance = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 1.15 * _SpecularAA);
                float effectiveSmooth = min(surfSmoothness, 0.86) * (1.0 - variance * 0.90);

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                // Smooth cockpit illumination (avoids crawling 1-cascade shadow map staircase flicker inside cabin)
                float wrapNdotL = saturate(dot(N, L) * 0.55 + 0.45);
                half3 shFill = SampleSH(N) * 0.65h + lerp(_EnvSkyHorizonColor.rgb * 0.24h, _EnvSkyZenithColor.rgb * 0.22h, (half)saturate(N.y * 0.5 + 0.5)) * 0.45h;
                half3 directFill = (half3)mainLight.color * (half)(wrapNdotL * 0.48);

                half metallic = saturate((half)surfMetallic);
                half uiGlowAmt = saturate((half)(_UiBacklight * (1.0 - trimMask)));
                half3 diffColor = albedo * (1.0h - metallic) * lerp(1.0h, 0.35h, uiGlowAmt);
                half3 F0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half NdotV = saturate((half)dot(N, V));
                half fresnel = pow(1.0h - NdotV, 4.0h) * (1.0h - (half)variance * 0.78h);
                half3 F = F0 + (1.0h - F0) * fresnel;

                float3 R = reflect(-V, N);
                half perceptualRoughness = saturate(1.0h - (half)effectiveSmooth);
                half dielecEnv = lerp(0.02h, 0.45h, (half)effectiveSmooth);
                half metalEnv  = lerp(0.45h, 1.28h, (half)effectiveSmooth);
                half envWeight = lerp(dielecEnv, metalEnv, metallic) * (half)(1.0 - variance * 0.80);

                // High-contrast automotive cabin HDRI reflection without transcendental exp/sin on matte dielectric surfaces
                float upR = R.y;
                float horizBand = smoothstep(-0.04, 0.08, upR) * (1.0 - smoothstep(0.16, 0.36, upR));
                half skyT = saturate(1.0h - abs((half)upR - 0.52h) * 3.2h);
                half skyBand = skyT * skyT;
                float overhead = smoothstep(0.22, 0.85, upR);
                half3 darkCabinBounce = half3(0.022h, 0.025h, 0.034h);
                half3 studioHorizon = lerp(half3(0.62h, 0.67h, 0.76h), _EnvSkyHorizonColor.rgb * 1.30h + half3(0.22h, 0.25h, 0.30h), 0.50h);
                half3 studioZenith  = lerp(half3(0.08h, 0.11h, 0.17h), _EnvSkyZenithColor.rgb * 0.70h, 0.55h);
                half3 studioEnv = darkCabinBounce
                                + studioHorizon * (half)(horizBand * 1.15)
                                + studioHorizon * (skyBand * 0.42h)
                                + studioZenith  * (half)(overhead * 0.65);

                half3 envReflect = studioEnv;
                if (metallic > 0.02h || effectiveSmooth > 0.38)
                {
                    half3 probeEnv = GlossyEnvironmentReflection(R, IN.positionWS, perceptualRoughness, 1.0h);
                    float glint = pow(saturate(dot(normalize(float3(R.x * 0.55, max(0.04, R.y + 0.32), R.z * 0.55)), normalize(float3(0.35, 0.78, 0.52)))), lerp(5.0, 34.0, effectiveSmooth));
                    studioEnv += (half3)mainLight.color * (half)(glint * lerp(0.18, 1.10, effectiveSmooth));
                    if (metallic > 0.02h)
                    {
                        float sweepAngle = sin(R.x * 3.8 + R.z * 2.4) * 0.5 + 0.5;
                        studioEnv *= (half)lerp(1.0, lerp(0.76, 1.18, sweepAngle), metallic);
                    }
                    envReflect = lerp(probeEnv, studioEnv, lerp(0.15h, 0.68h, metallic));
                }

                float specPow = lerp(16.0, 160.0, effectiveSmooth * effectiveSmooth);
                float specAmt = pow(saturate(dot(N, H)), specPow) * lerp(0.08, 1.15, effectiveSmooth) * (1.0 - variance * 0.65);

                half3 color = diffColor * (shFill + directFill)
                            + F * ((half3)mainLight.color * (half)specAmt + envReflect * envWeight);

                // Analytical overhead dome fill replaces runtime NightCabinDomeLight so cockpit stays well-lit at zero point-light cost.
                half nightDomeMask = (half)smoothstep(0.25, 0.90, _EnvNightFactor);
                if (nightDomeMask > 0.001h)
                {
                    half3 domeCol = half3(0.92h, 0.94h, 1.00h);
                    float3 domeDir = normalize(float3(-0.18, 0.92, 0.35));
                    half dWrap = saturate((half)(dot(N, domeDir) * 0.55 + 0.45));
                    half dSpec = (half)pow(saturate(dot(N, normalize(domeDir + V))), max(8.0, specPow * 0.45)) * lerp(0.08h, 0.45h, (half)effectiveSmooth);
                    color += (diffColor * dWrap * 0.24h + F * (dSpec * 0.20h)) * domeCol * nightDomeMask;
                }

                if (_CabinAmbientColor.a > 0.001h)
                {
                    half4 baked = SAMPLE_TEXTURE3D_LOD(_CabinAmbientVolume, sampler_CabinAmbientVolume, IN.cabinUvw, 0);
                    half amount = baked.a * baked.a * 16.0h;
                    // Keeps the panels next to a line bright and lets the far corners of the cabin stay dark
                    amount *= amount / (amount + 1.1h) * 1.25h * _CabinAmbientColor.a * _CabinAmbientStrength;
                    half3 from = (half3)mul((float3x3)_CabinAmbientToWorld, baked.rgb * 2.0h - 1.0h);
                    half facing = saturate(0.30h + 0.70h * (half)dot(N, from));
                    half sheen = (half)pow(saturate(dot(N, normalize((float3)from + V + 1e-4))), 14.0) * lerp(0.05h, 0.45h, (half)effectiveSmooth);
                    // The trim is almost black, so it gets a floor or it would swallow the light
                    half3 surface = albedo * 0.55h + 0.045h;
                    color += _CabinAmbientColor.rgb * (amount * (1.0h - 0.5h * uiGlowAmt)) * (surface * facing + F * sheen);
                }

                half lum = dot(albedo, half3(0.2126h, 0.7152h, 0.0722h));
                half uiMask = smoothstep(0.055h, 0.26h, lum);
                color += _EmissionColor.rgb + albedo * uiMask * (half)(_UiBacklight * (1.0 - trimMask));
                color = MixFog(color, IN.fogFactor);
                return half4(color, outAlpha);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
