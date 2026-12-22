Shader "EndlessCarDriving/URP_HorizonSkybox"
{
    Properties
    {
        [NoScaleOffset] _CloudTex ("Equirectangular Volumetric Clouds", 2D) = "black" {}
        _ZenithColor ("Zenith Color", Color) = (0.11, 0.34, 0.72, 1.0)
        _MidSkyColor ("Mid Sky Color", Color) = (0.34, 0.62, 0.90, 1.0)
        _HorizonColor ("Horizon Color", Color) = (0.76, 0.88, 0.98, 1.0)
        _GroundColor ("Ground Horizon Color", Color) = (0.24, 0.36, 0.46, 1.0)
        _SunColor ("Sun Core & Glow Color", Color) = (1.0, 0.95, 0.84, 1.0)
        _SunDir ("Sun Direction", Vector) = (0.38, 0.22, 0.89, 0.0)
        _SunSize ("Sun Disc Size", Range(0.004, 0.08)) = 0.020
        _SunGlowPower ("Sun Glow Falloff", Range(2.0, 64.0)) = 18.0
        _SunGlowIntensity ("Sun Glow Intensity", Range(0.0, 2.5)) = 0.85

        _CloudColorLit ("Cloud Lit Color", Color) = (1.0, 0.98, 0.96, 1.0)
        _CloudColorShadow ("Cloud Shadow Color", Color) = (0.56, 0.66, 0.80, 1.0)
        _CloudCoverage ("Cloud Coverage", Range(0.0, 1.0)) = 0.56
        _CloudSoftness ("Cloud Softness", Range(0.05, 0.45)) = 0.22
        _CloudSpeed ("Cloud Drift Speed", Range(0.0, 0.04)) = 0.0035

        _NightFactor ("Night Factor", Range(0.0, 1.0)) = 0.0
        _StarIntensity ("Star Intensity", Range(0.0, 2.0)) = 1.2
        _CityHorizonGlow ("City Horizon Bounce Color", Color) = (0.95, 0.45, 0.24, 1.0)
        _CityGlowStrength ("City Horizon Glow Strength", Range(0.0, 1.0)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        ZWrite Off

        Pass
        {
            Name "HorizonDynamicSkybox"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirOS      : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidSkyColor;
                half4 _HorizonColor;
                half4 _GroundColor;
                half4 _SunColor;
                float4 _SunDir;
                float _SunSize;
                float _SunGlowPower;
                float _SunGlowIntensity;
                half4 _CloudColorLit;
                half4 _CloudColorShadow;
                float _CloudCoverage;
                float _CloudSoftness;
                float _CloudSpeed;
                float _NightFactor;
                float _StarIntensity;
                half4 _CityHorizonGlow;
                float _CityGlowStrength;
            CBUFFER_END

            float SkyHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.dirOS = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 dir = normalize(IN.dirOS);
                float y = dir.y;
                float3 sunDir = normalize(_SunDir.xyz);

                // Smooth Rayleigh + Mie sky scattering dome
                float upMask = saturate(y);
                half3 upperSky = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, (half)pow(upMask, 0.38));
                upperSky = lerp(upperSky, _ZenithColor.rgb, (half)pow(upMask, 1.05));

                float downMask = saturate(-y * 3.5);
                half3 sky = lerp(upperSky, _GroundColor.rgb, (half)downMask);

                float horizonBand = exp(-abs(y) * 8.5);
                sky += _CityHorizonGlow.rgb * (half)(horizonBand * _CityGlowStrength);

                // Solar Mie corona + crisp solar disc
                float sunDot = saturate(dot(dir, sunDir));
                float sunAboveHorizon = smoothstep(-0.10, 0.04, y);
                float wideHalo = pow(sunDot, 3.2) * 0.38;
                float tightHalo = pow(sunDot, _SunGlowPower) * _SunGlowIntensity;
                float discAngle = acos(clamp(dot(dir, sunDir), -1.0, 1.0));
                float sunDisc = (1.0 - smoothstep(_SunSize * 0.65, _SunSize * 1.15, discAngle)) * (1.0 - _NightFactor * 0.88);

                sky += _SunColor.rgb * (half)((wideHalo + tightHalo) * sunAboveHorizon);
                sky = lerp(sky, _SunColor.rgb * 1.25h, (half)(sunDisc * sunAboveHorizon));

                // Sample 3D volumetric equirectangular cloud dome cleanly (zero atan2 seam via LOD 0)
                float u = atan2(dir.z, dir.x) * (0.5 / 3.14159265) + 0.5 + _Time.y * _CloudSpeed;
                float v = asin(clamp(-dir.y, -1.0, 1.0)) / 3.14159265 + 0.5;
                half4 cloudSample = SAMPLE_TEXTURE2D_LOD(_CloudTex, sampler_CloudTex, float2(frac(u), v), 0);

                float cumDens = cloudSample.r;
                float lightTrans = cloudSample.g;
                float cirrusVeil = cloudSample.b;

                float horizonFade = smoothstep(0.015, 0.14, y);
                float cumAlpha = smoothstep(1.0 - _CloudCoverage * 1.15, 1.0 - _CloudCoverage * 0.25 + _CloudSoftness, cumDens + 0.22 * _CloudCoverage) * horizonFade;
                cumAlpha = saturate(cumAlpha * 0.94);
                float cirAlpha = cirrusVeil * horizonFade * lerp(0.45, 0.22, _NightFactor);
                float totalCloudOcc = saturate(max(cumAlpha, cirAlpha * 0.65));

                if (_NightFactor > 0.01)
                {
                    float3 moonDir = normalize(float3(max(0.28, abs(sunDir.x) + 0.22), 0.34, max(0.75, abs(sunDir.z))));
                    float moonAngle = acos(clamp(dot(dir, moonDir), -1.0, 1.0));
                    float moonDisc = 1.0 - smoothstep(0.016, 0.021, moonAngle);
                    float moonGlow = pow(saturate(dot(dir, moonDir)), 22.0) * 0.42;
                    sky += half3(0.72, 0.85, 1.0) * (half)(moonGlow * _NightFactor * sunAboveHorizon);
                    sky = lerp(sky, half3(0.96, 0.98, 1.0), (half)(moonDisc * _NightFactor * sunAboveHorizon * (1.0 - totalCloudOcc * 0.82)));

                    if (y > 0.025)
                    {
                        float2 starUV = dir.xz / (y + 0.38) * 76.0;
                        float2 cell = floor(starUV);
                        float2 f = frac(starUV) - 0.5;
                        float rnd = SkyHash21(cell);
                        float starMask = step(0.962, rnd);
                        float2 jitter = float2(SkyHash21(cell + 19.3), SkyHash21(cell + 47.1)) - 0.5;
                        float dist = length(f - jitter * 0.52);
                        float sizeR = lerp(0.030, 0.065, SkyHash21(cell + 7.1));
                        float twinkle = 0.72 + 0.28 * sin(_Time.y * (1.5 + rnd * 4.0) + rnd * 62.0);
                        float star = (1.0 - smoothstep(0.0, sizeR, dist)) * starMask * twinkle;
                        float skyVis = smoothstep(0.03, 0.24, y) * (1.0 - totalCloudOcc * 0.92);
                        half3 starTint = lerp(half3(0.84, 0.90, 1.0), half3(1.0, 0.94, 0.82), (half)SkyHash21(cell + 91.7));
                        sky += starTint * (half)(star * _StarIntensity * _NightFactor * skyVis);
                    }
                }

                // Multi-scattered volumetric cirrus + cumulus blend
                half3 cirrusCol = lerp(_CloudColorShadow.rgb, _CloudColorLit.rgb, 0.72h) + _SunColor.rgb * (half)(pow(sunDot, 4.0) * 0.42);
                sky = lerp(sky, cirrusCol, (half)cirAlpha);

                float forwardMie = pow(sunDot, 6.0) * 0.75 + pow(sunDot, 2.0) * 0.25;
                float litWeight = saturate(lightTrans * 0.88 + forwardMie * 0.45 * (1.0 - cumDens * 0.45));
                half3 cumLit = _CloudColorLit.rgb + _SunColor.rgb * (half)(forwardMie * 0.52);
                half3 cumCol = lerp(_CloudColorShadow.rgb, cumLit, (half)litWeight);
                // Blend lower cloud base gracefully with atmospheric horizon haze
                cumCol = lerp(cumCol, _HorizonColor.rgb, (half)(exp(-y * 14.0) * 0.55));
                sky = lerp(sky, cumCol, (half)cumAlpha);

                return half4(saturate(sky), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
