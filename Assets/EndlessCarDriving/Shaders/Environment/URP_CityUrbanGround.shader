Shader "EndlessCarDriving/URP_CityUrbanGround"
{
    Properties
    {
        [NoScaleOffset] _PaveTex ("Concrete Albedo", 2D) = "grey" {}
        _FootpathTint ("Footpath Slabs", Color) = (0.80, 0.79, 0.76, 1.0)
        _PlazaTint ("Building Plot Paving", Color) = (0.56, 0.56, 0.57, 1.0)
        _PromenadeTint ("Promenade Paving", Color) = (0.86, 0.79, 0.68, 1.0)
        _AsphaltTint ("Side Street Asphalt", Color) = (0.27, 0.275, 0.285, 1.0)
        _LampColor ("Footpath Lamp Light", Color) = (1.0, 0.72, 0.40, 1.0)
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
            Name "CityUrbanGroundForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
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
                float2 uv         : TEXCOORD0; // x = zone, y = centre line of an avenue (world x)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 zone       : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_PaveTex);    SAMPLER(sampler_PaveTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _FootpathTint;
                half4 _PlazaTint;
                half4 _PromenadeTint;
                half4 _AsphaltTint;
                half4 _LampColor;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;

            float GroundHash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.23);
                return frac(p.x * p.y);
            }

            // Slab pattern: x = joint darkness (1 = open slab), y = random tone per slab
            float2 Slabs(float2 p, float2 size, float stagger)
            {
                float2 s = p / size;
                float2 fw = max(fwidth(s), 1e-4);
                s.y += stagger * fmod(abs(floor(s.x)), 2.0);
                float2 f = frac(s);
                float2 j = smoothstep(0.0, 1.0, min(f, 1.0 - f) / (0.012 / size + fw));
                float fade = saturate(1.4 - 2.6 * max(fw.x, fw.y));
                return float2(lerp(1.0, j.x * j.y, fade), lerp(0.5, GroundHash21(fmod(abs(floor(s)), 251.0) + 0.19), saturate(fade * 1.5)));
            }

            // Painted line of half-width w around d = 0, never thinner than a pixel can show
            float Stripe(float d, float w)
            {
                float fw = max(fwidth(d), 1e-4);
                return saturate((w - abs(d)) / fw + 0.5) * saturate(w * 2.0 / fw + 0.15);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.zone       = IN.uv;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float3 wp = IN.positionWS;
                float2 p = abs(N.y) > 0.5 ? wp.xz : (abs(N.x) > 0.5 ? wp.zy : wp.xy);
                int zone = (int)round(IN.zone.x);
                float camDist = length(wp - _WorldSpaceCameraPos);

                half3 pave = SAMPLE_TEXTURE2D(_PaveTex, sampler_PaveTex, p * 0.31).rgb;
                // Only the grain of the photo is kept, so its own printed slab lines do not fight the pattern
                half grain = lerp(1.0h, dot(pave, half3(0.33, 0.34, 0.33)) * 1.7h, 0.45h);

                half3 albedo;
                if (zone == 1 || zone == 5 || zone == 6)
                {
                    // Fine stone speckle up close, broad worn patches further off
                    float speck = GroundHash21(fmod(abs(floor(p * 45.0)), 509.0) + 0.13) - 0.5;
                    half worn = SAMPLE_TEXTURE2D(_PaveTex, sampler_PaveTex, p * 0.043 + 0.37).g;
                    albedo = _AsphaltTint.rgb * grain * (half)(1.0 + speck * 0.55 * saturate(1.0 - camDist / 22.0)) * (0.72h + worn * 0.55h);
                    float localZ = wp.z - floor(wp.z / 120.0) * 120.0;
                    float paint = 0.0;
                    if (zone == 1)
                    {
                        // Side street: dashed centre line, and a crossing where it meets the avenue
                        paint = Stripe(localZ - 60.0, 0.07) * step(0.45, frac(wp.x / 5.0));
                        float cross = 1.0 - smoothstep(1.45, 1.55, abs(wp.x - IN.zone.y));
                        paint = max(paint * step(2.4, abs(wp.x - IN.zone.y)), cross * Stripe(frac((localZ - 55.0) / 1.0) - 0.5, 0.25));
                    }
                    else if (zone == 5)
                    {
                        float across = wp.x - IN.zone.y;
                        paint = max(Stripe(across, 0.07) * step(0.45, frac(wp.z / 6.0)), Stripe(abs(across) - 4.55, 0.06));
                    }
                    albedo = lerp(albedo, half3(0.80, 0.80, 0.77), (half)(paint * 0.85));
                }
                else if (zone == 2)
                {
                    float2 s = Slabs(float2(p.y, p.x), float2(9.0, 1.0), 0.0);
                    albedo = half3(0.66, 0.66, 0.64) * grain * (half)lerp(0.72, 1.0, s.x);
                }
                else if (zone == 3)
                {
                    float2 s = Slabs(p, float2(1.2, 0.6), 0.5);
                    albedo = _PlazaTint.rgb * grain * (half)(lerp(0.70, 1.0, s.x) * (0.88 + 0.22 * s.y));
                }
                else if (zone == 4)
                {
                    float2 s = Slabs(p, float2(0.8, 0.8), 0.5);
                    albedo = _PromenadeTint.rgb * grain * (half)(lerp(0.72, 1.0, s.x) * (0.90 + 0.18 * s.y));
                    // Dark granite bands across the promenade
                    float band = Stripe(frac(wp.z / 10.0) * 10.0 - 5.0, 0.4);
                    albedo = lerp(albedo, half3(0.30, 0.30, 0.31) * grain, (half)(band * 0.8));
                }
                else
                {
                    float2 s = Slabs(p, float2(0.6, 0.6), 0.0);
                    albedo = _FootpathTint.rgb * grain * (half)(lerp(0.68, 1.0, s.x) * (0.90 + 0.18 * s.y));
                    // Yellow tactile guide strip and a dark border along the kerb
                    float a = abs(wp.x);
                    float guide = Stripe(a - 21.9, 0.20);
                    albedo = lerp(albedo, half3(0.78, 0.58, 0.16) * grain * (half)lerp(0.78, 1.0, step(0.35, frac(wp.x * 7.0))), (half)(guide * 0.9));
                    albedo = lerp(albedo, half3(0.42, 0.42, 0.43) * grain, (half)(saturate(Stripe(a - 18.6, 0.18) + Stripe(a - 25.0, 0.18)) * 0.8));
                }

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                float3 V = normalize(GetWorldSpaceViewDir(wp));
                half3 ambient = SampleSH(N) * 0.70h + _EnvSkyHorizonColor.rgb * 0.16h;
                half3 lit = albedo * (ambient + (half3)mainLight.color * (half)(saturate(dot(N, L)) * 0.78));
                float sheen = pow(max(1e-4, saturate(dot(N, normalize(L + V)))), 28.0) * 0.06;
                lit += (half3)mainLight.color * (half)sheen;

                // Pools of light under the footpath lamps, which stand every 20 m at 10, 30, 50 ... on both sides
                float night = smoothstep(0.36, 0.92, _EnvNightFactor);
                float dz = (frac((wp.z - 10.0) / 20.0 + 0.5) - 0.5) * 20.0;
                float ax = abs(wp.x) < 40.0 ? abs(wp.x) - 19.0 : wp.x - 74.6;
                float pool = 1.0 / (1.0 + (dz * dz + ax * ax) * 0.075);
                lit = lit * (half)lerp(1.0, 0.75, night) + albedo * _LampColor.rgb * (half)(pool * pool * night * 1.9);

                lit = MixFog(lit, IN.fogFactor);
                return half4(lit, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
