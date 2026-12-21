Shader "EndlessCarDriving/VFX_SpeedWarpTunnel"
{
    Properties
    {
        _StreakColor ("Wind Streak Color", Color) = (0.78, 0.94, 1.0, 1.0)
        _BoostColor  ("Nitro Warp Color", Color) = (0.14, 0.90, 1.0, 1.0)
        _SpeedNorm   ("Speed Factor", Range(0.0, 1.0)) = 0.0
        _Boost       ("Boost Blend", Range(0.0, 1.0)) = 0.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+8" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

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
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 localPos    : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _StreakColor;
                float4 _BoostColor;
                float _SpeedNorm;
                float _Boost;
            CBUFFER_END

            float hash11(float p)
            {
                p = frac(p * 0.1031);
                p *= p + 33.33;
                p *= p + p;
                return frac(p);
            }

            float streakLayer(float angle01, float zFlow, float lanes, float seed)
            {
                float id = floor(angle01 * lanes);
                float cellU = frac(angle01 * lanes);
                float rnd = hash11(id + seed);
                // Sparse razor-sharp angular streak (~22% active lanes)
                float activeLane = step(0.76 - _Boost * 0.18, rnd);
                float radialPeak = exp(-pow((cellU - (0.3 + 0.4 * frac(rnd * 7.1))) * 7.5, 2.0));

                float streakRate = zFlow * (0.85 + 0.65 * rnd) + rnd * 19.0;
                float cellV = frac(streakRate);
                float tail = smoothstep(0.0, 0.25, cellV) * pow(1.0 - cellV, 2.4);

                return activeLane * radialPeak * tail;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.localPos = IN.positionOS.xyz;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float energy = saturate(_SpeedNorm * 0.65 + _Boost * 1.1);
                if (energy < 0.02) return half4(0, 0, 0, 0);

                float u = IN.uv.x; // 0..1 around cylinder perimeter
                float v = saturate(IN.uv.y); // 0 = rear behind driver, 1 = front ahead of hood

                // Smooth entry & exit envelope along tunnel Z so streaks never pop abruptly
                float axialEnv = smoothstep(0.02, 0.22, v) * smoothstep(0.98, 0.52, v);

                // Keep center windshield road 100% open & avoid floor bleed; strictly peripheral side glass/A-pillars
                float3 dir = normalize(IN.localPos);
                float peripheralMask = smoothstep(0.38, 0.78, abs(dir.x));
                float horizonClean = smoothstep(-0.30, 0.08, dir.y);

                float scroll = _Time.y * (1.8 + _SpeedNorm * 2.8 + _Boost * 4.4);
                float zCoord = (1.0 - v) * (1.6 - 0.7 * _Boost) - scroll;

                float s1 = streakLayer(u, zCoord * 1.0, 64.0, 11.3);
                float s2 = streakLayer(u, zCoord * 1.45, 96.0, 47.9) * 0.72;
                float streaks = saturate(s1 + s2);

                float3 col = lerp(_StreakColor.rgb, _BoostColor.rgb, _Boost);
                float alpha = streaks * axialEnv * peripheralMask * horizonClean * energy * (0.28 + 0.52 * _Boost);

                return half4(col * (1.1 + 1.4 * _Boost), alpha);
            }
            ENDHLSL
        }
    }
}
