Shader "EndlessCarDriving/VFX_NitroJetFlame"
{
    Properties
    {
        _CoreColor ("Core Color", Color) = (0.85, 0.99, 1.0, 1.0)
        _MidColor  ("Mid Plasma Color", Color) = (0.06, 0.80, 1.0, 1.0)
        _TipColor  ("Outer Tip Color", Color) = (0.18, 0.28, 1.0, 1.0)
        _Intensity ("HDR Intensity", Range(0.0, 6.0)) = 3.2
        _Boost     ("Boost Blend", Range(0.0, 1.0)) = 1.0
        _FlowSpeed ("Plasma Flow Speed", Range(5.0, 60.0)) = 32.0
    }
    SubShader
    {
        Tags { "Queue"="Transparent+12" "RenderType"="Transparent" "IgnoreProjector"="True" "RenderPipeline"="UniversalPipeline" }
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
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float3 viewDirWS   : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor;
                float4 _MidColor;
                float4 _TipColor;
                float _Intensity;
                float _Boost;
                float _FlowSpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                float v = saturate(IN.uv.y);
                float wave1 = sin(v * 14.0 - _Time.y * _FlowSpeed + IN.uv.x * 6.28318);
                float wave2 = cos(v * 23.0 - _Time.y * (_FlowSpeed * 1.37) - IN.uv.x * 12.566);
                float disp = (wave1 * 0.018 + wave2 * 0.010) * pow(v, 1.1) * _Boost;

                float3 pos = IN.positionOS.xyz + IN.normalOS * disp;
                VertexPositionInputs vpi = GetVertexPositionInputs(pos);
                OUT.positionHCS = vpi.positionCS;
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceViewDir(vpi.positionWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float u = IN.uv.x;
                float v = saturate(IN.uv.y); // 0 = exhaust nozzle, 1 = tapered flame tip

                // Smooth Fresnel view-alignment fade (zero hard polygon silhouettes)
                float ndv = abs(dot(normalize(IN.normalWS), normalize(IN.viewDirWS)));
                float fresnelSoft = pow(saturate(ndv), 1.35);

                // Axial root-to-tip feathering (continuous fiery body + smooth tail fade)
                float rootFade = smoothstep(0.0, 0.05, v);
                float tipFade = pow(saturate(1.0 - v), 1.15);

                // Multi-band axial plasma turbulence
                float flow = v * 7.5 - _Time.y * (_FlowSpeed * 0.42);
                float turb = 0.72 + 0.16 * sin(flow * 2.1 + u * 12.566) + 0.12 * cos(flow * 3.7 - u * 18.849);

                // Broad continuous Supersonic Mach Shock Chevrons (no harsh isolated beads)
                float shockWave = sin(v * 14.0 - _Time.y * (_FlowSpeed * 0.45));
                float shockDiamond = pow(saturate(shockWave * 0.5 + 0.5), 2.0) * smoothstep(0.04, 0.18, v) * (1.0 - smoothstep(0.55, 0.95, v));

                // Color mix along plume: blazing white-cyan body -> electric cyan -> cobalt-violet tip
                float3 col = lerp(_MidColor.rgb, _TipColor.rgb, smoothstep(0.32, 0.94, v));
                float coreWeight = smoothstep(0.68, 0.02, v) * (0.78 + 0.35 * shockDiamond);
                col = lerp(col, _CoreColor.rgb, saturate(coreWeight));

                float body = (0.72 + 0.36 * shockDiamond) * fresnelSoft * rootFade * tipFade * saturate(turb);
                float alpha = saturate(body * _Boost * 1.18);

                return half4(col * (_Intensity * (0.95 + 0.45 * shockDiamond)), alpha);
            }
            ENDHLSL
        }
    }
}
