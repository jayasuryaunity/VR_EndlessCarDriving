Shader "EndlessCarDriving/URP_CityBuildingLit"
{
    Properties
    {
        _BaseMap ("Facade Albedo Atlas (4x4 Bays)", 2D) = "gray" {}
        _BumpMap ("Facade Normal Map", 2D) = "bump" {}
        [NoScaleOffset] _MaskMap ("Mask (R:Glass, G:Smooth, B:RoomID, A:Depth)", 2D) = "white" {}
        _BumpScale ("Facade Normal Strength", Range(0.0, 2.5)) = 1.25

        _FacadeColor ("Structural Frame Tint", Color) = (0.86, 0.88, 0.92, 1.0)
        _GlassTint ("Curtain Wall Glass Tint", Color) = (0.55, 0.72, 0.88, 1.0)
        _CrownAccentColor ("Night Crown Accent Color", Color) = (0.18, 0.84, 1.0, 1.0)
        _WarmWindowColor ("Warm Room Light Color", Color) = (1.0, 0.82, 0.52, 1.0)
        _CoolWindowColor ("Cool Office Light Color", Color) = (0.62, 0.90, 1.0, 1.0)
        _AtlasWidthMeters ("4-Bay Tile Width (m)", Float) = 10.4
        _AtlasHeightMeters ("4-Floor Tile Height (m)", Float) = 14.4
        _WindowFill ("Window Occupancy", Range(0.1, 0.9)) = 0.44
        _GlassReflect ("Glass Sky Reflection", Range(0.0, 1.5)) = 0.88
        _EmissivePower ("Window / Crown Glow Boost", Range(0.0, 2.5)) = 1.15
        _FogFadeFactor ("Atmospheric Fog Multiplier", Range(0.4, 1.4)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "CityBuildingLitForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalOS   : TEXCOORD3;
                half4  color      : COLOR;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float _BumpScale;
                half4 _FacadeColor;
                half4 _GlassTint;
                half4 _CrownAccentColor;
                half4 _WarmWindowColor;
                half4 _CoolWindowColor;
                float _AtlasWidthMeters;
                float _AtlasHeightMeters;
                float _WindowFill;
                float _GlassReflect;
                float _EmissivePower;
                float _FogFadeFactor;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;
            float _VRRenderMipBoost;
            float _VRIsMirrorPass;

            float CityHash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalOS = IN.normalOS;
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z) * _FogFadeFactor;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float role = IN.color.r; // 0.0: textured facade, 0.42: concrete/podium, 0.75: crown, 0.96: beacon
                float bSeed = IN.color.g * 37.0 + floor(abs(IN.positionWS.x) * 0.07) * 11.3;

                // Metric architectural UVs matching true floor/bay proportions regardless of tower scale
                float objScaleX = length(float3(UNITY_MATRIX_M[0].x, UNITY_MATRIX_M[1].x, UNITY_MATRIX_M[2].x));
                float objScaleY = length(float3(UNITY_MATRIX_M[0].y, UNITY_MATRIX_M[1].y, UNITY_MATRIX_M[2].y));
                float objScaleZ = length(float3(UNITY_MATRIX_M[0].z, UNITY_MATRIX_M[1].z, UNITY_MATRIX_M[2].z));
                float3 absN = abs(normalize(IN.normalOS));
                float horizM = absN.x > absN.z ? (IN.positionOS.z * objScaleZ) : (IN.positionOS.x * objScaleX);
                float vertM = IN.positionOS.y * objScaleY;

                float2 bUV = float2(horizM / max(2.0, _AtlasWidthMeters), vertM / max(2.0, _AtlasHeightMeters));
                float isSideWall = 1.0 - smoothstep(0.55, 0.85, abs(IN.normalOS.y));

                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float windowCrisp = 1.0 - smoothstep(260.0, 680.0, camDist);
                float glassDistT = saturate((camDist - 12.0) / 85.0);
                float mipBias = lerp(0.32, 1.05, glassDistT) + _VRRenderMipBoost;

                half3 facadeAlbedo = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, bUV, mipBias).rgb;
                float3 tNorm = UnpackNormalScale(SAMPLE_TEXTURE2D_BIAS(_BumpMap, sampler_BumpMap, bUV, mipBias), _BumpScale * isSideWall * (1.0 - smoothstep(20.0, 95.0, camDist)) * (1.0 - _VRIsMirrorPass));
                half4 maskSample = SAMPLE_TEXTURE2D_BIAS(_MaskMap, sampler_MaskMap, bUV, mipBias);

                float winRaw = maskSample.r;
                float smoothness = maskSample.g;
                if (camDist < 28.0 && winRaw > 0.02 && winRaw < 0.98)
                {
                    float2 mStep = float2(0.0022, 0.0022);
                    half4 mN = SAMPLE_TEXTURE2D_BIAS(_MaskMap, sampler_MaskMap, bUV + float2(0.0,  mStep.y), mipBias + 0.20);
                    half4 mS = SAMPLE_TEXTURE2D_BIAS(_MaskMap, sampler_MaskMap, bUV + float2(0.0, -mStep.y), mipBias + 0.20);
                    half4 mE = SAMPLE_TEXTURE2D_BIAS(_MaskMap, sampler_MaskMap, bUV + float2( mStep.x, 0.0), mipBias + 0.20);
                    half4 mW = SAMPLE_TEXTURE2D_BIAS(_MaskMap, sampler_MaskMap, bUV + float2(-mStep.x, 0.0), mipBias + 0.20);
                    winRaw     = winRaw     * 0.52 + (float)(mN.r + mS.r + mE.r + mW.r) * 0.12;
                    smoothness = smoothness * 0.52 + (float)(mN.g + mS.g + mE.g + mW.g) * 0.12;
                }

                float3 geoN = normalize(IN.normalWS);
                float3 upRef = abs(geoN.y) < 0.9 ? float3(0, 1, 0) : float3(0, 0, 1);
                float3 T = normalize(cross(upRef, geoN));
                float3 B = cross(geoN, T);
                float3 N = normalize(T * tNorm.x + B * tNorm.y + geoN * tNorm.z);

                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 H = normalize(L + V);

                float winFw = clamp(fwidth(winRaw) * 1.15 + 0.04 + glassDistT * 0.08, 0.05, 0.30);
                float glassMask = smoothstep(0.5 - winFw, 0.5 + winFw, winRaw) * isSideWall * (1.0 - smoothstep(0.20, 0.35, role));
                float roomVar = maskSample.b;
                float depthShade = maskSample.a;

                float ndotl = saturate(dot(N, L));
                half3 skyHemi = lerp(_FacadeColor.rgb * 0.25h, _EnvSkyHorizonColor.rgb * 0.42h + SampleSH(N) * 0.65h, 0.65h);
                half3 directLit = (half3)mainLight.color * (ndotl * 0.92h);

                // Textured structural concrete / metal frame surface
                half3 stoneAlbedo = lerp(facadeAlbedo * _FacadeColor.rgb, _FacadeColor.rgb * 0.34h, (half)smoothstep(0.25, 0.45, role));
                half3 solidLit = stoneAlbedo * (skyHemi + directLit);

                // Macro normal smoothing + foliage-style Specular/Fresnel AA stops VR window & mullion sparkle
                float3 glassN = normalize(lerp(N, geoN, saturate(0.65 + glassDistT * 0.30)));
                float3 dndx = ddx(glassN), dndy = ddy(glassN);
                float3 vddx = ddx(V), vddy = ddy(V);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy) + (dot(vddx, vddx) + dot(vddy, vddy)) * 0.45) * 1.65);
                float aaSmooth = smoothness * (1.0 - nVar * 0.92) * (1.0 - glassDistT * 0.65);
                float fresnel = pow(max(1e-4, 1.0 - saturate(dot(glassN, V))), 3.0) * (1.0 - nVar * 0.72) * (1.0 - glassDistT * 0.45);
                float3 R = reflect(-V, glassN);
                half3 skyRefl = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 0.85 + 0.12));
                float sunSpec = pow(max(1e-4, saturate(dot(glassN, H))), lerp(12.0, 40.0, aaSmooth)) * lerp(0.08, 0.56, aaSmooth * aaSmooth) * (1.0 - nVar * 0.78) * (1.0 - glassDistT * 0.65);

                half3 glassLit = (facadeAlbedo * _GlassTint.rgb) * (skyHemi * 0.72h + directLit * 0.45h)
                    + skyRefl * ((half)((0.22 + 0.72 * fresnel) * _GlassReflect * (1.0 - nVar * 0.45)))
                    + (half3)mainLight.color * (half)sunSpec;

                half3 surfaceCol = lerp(solidLit, glassLit, (half)(glassMask * lerp(0.55, 1.0, windowCrisp)));

                // Stochastic illuminated office/apartment rooms: smooth window mask transition kills moire shimmer at distance
                float2 cell = float2(floor(horizM / (max(2.0, _AtlasWidthMeters) * 0.25)), floor(vertM / (max(2.0, _AtlasHeightMeters) * 0.25)));
                float rnd = CityHash21(cell + float2(bSeed, floor(cell.y * 0.5)));
                float suite = CityHash21(float2(floor(cell.x * 0.4), cell.y) + bSeed * 0.31);
                float floorBand = smoothstep(0.65, 0.92, CityHash21(float2(bSeed * 0.17, floor(cell.y * 0.5))));
                float nightBoost = smoothstep(0.24, 0.86, _EnvNightFactor);
                float onChance = lerp(0.03, saturate(_WindowFill * 0.58 + floorBand * 0.09), nightBoost);
                float isLit = smoothstep(1.0 - onChance - 0.06, 1.0 - onChance + 0.06, rnd * 0.55 + suite * 0.28 + roomVar * 0.17) * glassMask;

                half3 warmRich = lerp(_WarmWindowColor.rgb, half3(1.0, 0.62, 0.22), (half)(nightBoost * 0.65));
                half3 coolRich = lerp(_CoolWindowColor.rgb, half3(0.32, 0.86, 1.0), (half)(nightBoost * 0.55));
                half3 localRoomHue = lerp(warmRich, coolRich, step(0.76, CityHash21(cell * 1.7 + 9.2)));
                half3 roomHue = lerp(warmRich * 0.78h + coolRich * 0.22h, localRoomHue, (half)windowCrisp);
                float glowFade = lerp(0.04, 1.05, smoothstep(0.12, 0.90, _EnvNightFactor));
                float distWinFactor = lerp(onChance * 0.28, isLit * max(0.35, depthShade), windowCrisp);
                half3 windowEmissive = roomHue * (half)(distWinFactor * glowFade * _EmissivePower);

                // Darken structural concrete & distant skyline silhouettes sharply at night so windows pop like real LA downtown
                surfaceCol *= (half)lerp(1.0, 0.28, nightBoost);

                // Subtle zero-cost cyan & warm amber street-level bounce wash rising up building bases at night
                float baseH = exp(-max(0.0, vertM) * 0.055);
                float streetHueSel = CityHash21(float2(floor(IN.positionWS.x * 0.04), floor(IN.positionWS.z * 0.025)));
                half3 streetBounceCol = lerp(half3(0.06, 0.48, 0.72), half3(0.85, 0.46, 0.12), step(0.60, streetHueSel));
                half3 streetBounce = streetBounceCol * (half)(baseH * isSideWall * nightBoost * 0.26);

                // Skyline penthouse crown LED accent strip + aviation beacon
                float isCrown = smoothstep(0.62, 0.80, role) * (1.0 - smoothstep(0.84, 0.94, role));
                float isBeacon = smoothstep(0.90, 0.99, role);
                float pulse = 0.55 + 0.45 * sin(_Time.y * 2.8 + bSeed);

                half3 crownTint = lerp(_CrownAccentColor.rgb, half3(0.58, 0.92, 1.0), (half)(nightBoost * 0.40));
                half3 crownEmissive = crownTint * (half)(isCrown * lerp(0.16, 1.95, _EnvNightFactor));
                half3 beaconEmissive = half3(1.0, 0.16, 0.12) * (half)(isBeacon * pulse * lerp(0.32, 1.65, _EnvNightFactor));

                half3 finalCol = surfaceCol + windowEmissive + streetBounce + crownEmissive + beaconEmissive;
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
}
