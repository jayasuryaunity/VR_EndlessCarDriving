Shader "EndlessCarDriving/URP_CityUrbanGround"
{
    Properties
    {
        _DayBlockColor ("Day Block Asphalt", Color) = (0.14, 0.15, 0.17, 1.0)
        _DayStreetColor ("Day Street Surface", Color) = (0.09, 0.10, 0.12, 1.0)
        _NightBlockColor ("Night Block Base", Color) = (0.014, 0.020, 0.032, 1.0)
        _NightStreetGlowCyan ("Night Cyan Street Glow", Color) = (0.06, 0.68, 0.96, 1.0)
        _NightStreetGlowAmber ("Night Amber Street Glow", Color) = (0.98, 0.54, 0.16, 1.0)
        _BlockPitch ("City Block Grid Pitch (m)", Float) = 44.0
        _StreetWidthRatio ("Street Avenue Width Ratio", Range(0.12, 0.45)) = 0.24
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float  fogFactor  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _DayBlockColor;
                half4 _DayStreetColor;
                half4 _NightBlockColor;
                half4 _NightStreetGlowCyan;
                half4 _NightStreetGlowAmber;
                float _BlockPitch;
                float _StreetWidthRatio;
            CBUFFER_END

            float _EnvNightFactor;

            float GroundHash21(float2 p)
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
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float nightT = smoothstep(0.62, 0.96, _EnvNightFactor);
                float pitch = max(12.0, _BlockPitch);

                // World-locked urban block grid + cross avenues
                float2 gridUV = IN.positionWS.xz / pitch;
                float2 cellId = floor(gridUV);
                float2 f = frac(gridUV);
                float2 edgeDist = min(f, 1.0 - f);
                float halfRoad = _StreetWidthRatio * 0.5;

                // Soft feathered asphalt avenue falloff instead of crisp hard stripes
                float isRoadX = 1.0 - smoothstep(halfRoad * 0.55, halfRoad * 1.45, edgeDist.x);
                float isRoadZ = 1.0 - smoothstep(halfRoad * 0.55, halfRoad * 1.45, edgeDist.y);
                float isStreet = saturate(max(isRoadX, isRoadZ));

                // Subtle soft centerline core glow
                float centerStripX = 1.0 - smoothstep(0.0, halfRoad * 0.42, edgeDist.x);
                float centerStripZ = 1.0 - smoothstep(0.0, halfRoad * 0.42, edgeDist.y);
                float laneCore = saturate(max(centerStripX, centerStripZ));

                // Daytime & Sunset dark paved urban asphalt grid
                Light mainLight = GetMainLight();
                float ndotl = saturate(dot(float3(0, 1, 0), normalize(mainLight.direction)));
                half3 dayLight = SampleSH(float3(0, 1, 0)) * 0.65h + (half3)mainLight.color * (ndotl * 0.80h);
                half3 dayBase = lerp(_DayBlockColor.rgb, _DayStreetColor.rgb, (half)isStreet);
                dayBase += half3(0.03, 0.03, 0.035) * (half)(laneCore * isStreet);
                half3 dayCol = dayBase * dayLight;

                // Nighttime dark obsidian blocks + atmospheric soft cyan/amber streetlight canyon bounce
                float blkRnd = GroundHash21(cellId);
                float poolWave = 0.45 + 0.55 * sin(IN.positionWS.z * 0.14 + blkRnd * 6.28) * cos(IN.positionWS.x * 0.12);
                half3 avenueGlowCol = lerp(_NightStreetGlowCyan.rgb * 0.72h, _NightStreetGlowAmber.rgb * 0.68h, step(0.68, blkRnd));
                float avenueStr = isStreet * (0.14 + 0.28 * poolWave + 0.34 * laneCore);

                // Near highway verge (X > -32m): blend cleanly into highway grass shoulder
                float vergeFade = smoothstep(-32.0, -56.0, IN.positionWS.x);
                half3 nightCol = _NightBlockColor.rgb * 0.75h + avenueGlowCol * (half)(avenueStr * 0.34 * vergeFade);

                half3 finalCol = lerp(dayCol, nightCol, (half)nightT);
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
