Shader "EndlessCarDriving/URP_HighwayBarrier"
{
    // Everything beside the road that keeps cars on it, in one draw per chunk: steel guardrail, wooden blocks, reflectors,
    // concrete parapet and the ground strip below. Meshes come from RoadsideBarrierBuilder.
    // Vertex colour: R material (0 concrete, 0.25 ground, 0.5 wood, 0.75 reflector, 1 steel), G shade, B amber reflector.
    // UV: x metres along the road, y -1..1 across the W-beam or 9 where there are no bolts.
    Properties
    {
        _BaseMap ("Concrete Albedo, 2.5 m (A = relief)", 2D) = "gray" {}
        _BaseColor ("Concrete Tint", Color) = (1, 1, 1, 1)
        _SteelColor ("Galvanised Steel", Color) = (0.50, 0.52, 0.54, 1)
        _WoodColor ("Weathered Wood Block", Color) = (0.23, 0.18, 0.135, 1)
        _GroundColor ("Ground Strip", Color) = (0.27, 0.25, 0.22, 1)
        _RustColor ("Rust", Color) = (0.26, 0.12, 0.05, 1)
        _JointSpacing ("Concrete Joint Spacing (m)", Float) = 6
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "HighwayBarrierForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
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
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 uv         : TEXCOORD2;
                half3  color      : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _SteelColor;
                half4 _WoodColor;
                half4 _GroundColor;
                half4 _RustColor;
                float _JointSpacing;
            CBUFFER_END

            float _EnvNightFactor;
            half4 _EnvSkyHorizonColor;
            half4 _EnvSkyZenithColor;
            float4 _EnvTunnelBounds;
            float _VRRenderMipBoost;
            float _VRIsMirrorPass; // x = minZ, y = maxZ, z = fadeMeters, w = active(0/1)

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.color = IN.color.rgb;
                return OUT;
            }

            // Part of a pixel of width w that a line of the given half width covers
            float LineCover(float d, float halfWidth, float w)
            {
                return saturate((min(d + w * 0.5, halfWidth) - max(d - w * 0.5, -halfWidth)) / w);
            }

            half4 frag(Varyings IN, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 pos = IN.positionWS;
                float3 toEye = _WorldSpaceCameraPos - pos;
                float camDist = length(toEye);
                float3 V = toEye / camDist;
                float3 N = normalize(IN.normalWS) * (front ? 1.0 : -1.0);
                // 120 m is a whole number of beams, posts, joints and texture tiles
                float z = IN.uv.x, pxZ = max(fwidth(z), 1e-4), pxY = max(fwidth(pos.y), 1e-4);
                half kind = IN.color.r;

                float2 wallUV = float2(z, pos.y + pos.x * 0.7) * 0.4;
                float mipSoft = saturate(camDist * 0.015) * 0.45 + _VRRenderMipBoost;
                half4 tex = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, wallUV, mipSoft);
                half grain = tex.a * 2.0h; // about 1
                // Long thin rain marks, straight down
                half rain = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, float2(z * 1.2, 0.37 + pos.y * 0.035), mipSoft + 0.15).a * 2.0h;

                half3 albedo; half metal = 0.0h, gloss = 0.05h; half3 glow = 0.0h;
                if (kind > 0.9h)
                {
                    // Galvanised steel: dull grey zinc with paler blooms, darker rain marks
                    albedo = _SteelColor.rgb * lerp(1.0h, grain, 0.35h) * lerp(1.0h, rain, 0.45h);
                    metal = 0.62h; gloss = 0.42h * grain;
                    if (IN.uv.y < 2.0 && camDist < 60.0)
                    {
                        float across = IN.uv.y * 0.156, pxA = max(fwidth(across), 1e-4);
                        // Beams of 4 m overlap: the edge of the outer one, and eight bolts around it
                        float s = z - floor(z * 0.25 + 0.5) * 4.0;
                        float lap = LineCover(s - 0.155, 0.004, pxZ);
                        float2 c = float2(abs(s) - 0.108, abs(across) - 0.112);
                        float d = min(length(float2(abs(s) - 0.055, abs(across) - 0.112)), min(length(c), length(float2(abs(s) - 0.082, abs(across) - 0.058))));
                        // One bolt at every post, in the valley
                        float p = z - floor(z * 0.5 + 0.5) * 2.0;
                        d = min(d, length(float2(p, across)));
                        float px = max(pxZ, pxA);
                        float head = saturate((0.013 - d) / px + 0.5) * saturate(1.6 - px * 40.0);
                        float ring = saturate((0.019 - d) / px + 0.5) * saturate(1.6 - px * 40.0) - head;
                        float rust = saturate(1.0 - d / 0.07) * saturate(rain * 2.0 - 1.35) + 0.5 * saturate(1.0 - abs(s - 0.17) / 0.05) * saturate(1.5 - rain);
                        albedo = lerp(albedo, _RustColor.rgb, (half)(saturate(rust) * 0.55));
                        albedo *= (half)(1.0 - 0.60 * lap - 0.55 * saturate(ring));
                        albedo = lerp(albedo, _SteelColor.rgb * 1.15h, (half)(head * 0.7));
                    }
                }
                else if (kind > 0.6h)
                {
                    // Reflectors send the headlights back to the driver
                    half3 tint = lerp(half3(0.80h, 0.82h, 0.84h), half3(0.95h, 0.50h, 0.04h), IN.color.b);
                    albedo = tint * 0.8h; gloss = 0.3h;
                    glow = tint * (half)(smoothstep(0.35, 0.95, _EnvNightFactor) * 1.5 * saturate(1.15 - camDist * 0.006) * saturate(-V.z * 1.5));
                }
                else if (kind > 0.4h) albedo = _WoodColor.rgb * lerp(1.0h, grain, 0.8h) * lerp(1.0h, rain, 0.9h);
                else if (kind > 0.1h)
                {
                    // Gravel and dust between the road and the verge
                    half stones = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, float2(z, pos.x) * 1.6).a * 2.0h;
                    albedo = _GroundColor.rgb * lerp(1.0h, stones, 1.0h) * grain;
                }
                else
                {
                    // Cast concrete: panels of slightly different age, joints, rain marks from the top, dirt and tyre scuffs at the bottom
                    float panel = floor(z / _JointSpacing), j = z - (floor(z / _JointSpacing + 0.5)) * _JointSpacing;
                    half age = (half)(0.93 + 0.12 * frac(sin(panel * 12.9898 + floor(pos.z / 120.0) * 4.1 + step(0.0, pos.x) * 7.7) * 43758.5453));
                    half high = (half)saturate(pos.y * 1.2);
                    albedo = tex.rgb * _BaseColor.rgb * age * lerp(1.0h, rain, 0.35h + 0.55h * high);
                    half scuff = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, float2(z * 0.05, pos.y * 1.1 + 0.2)).a * 2.0h;
                    half band = (half)(saturate(pos.y * 9.0) * saturate((0.52 - pos.y) * 5.0));
                    albedo *= 1.0h - saturate((scuff - 1.02h) * 4.0h) * band * 0.42h;
                    albedo = lerp(albedo * half3(0.62h, 0.58h, 0.52h), albedo, (half)smoothstep(-0.02, 0.17, pos.y + (grain - 1.0) * 0.12));
                    albedo *= (half)(1.0 - 0.72 * LineCover(j, 0.009, pxZ) - 0.16 * saturate(1.0 - abs(j) / 0.10) * (2.0 - rain));
                    // Relief from the same texture, close to the eye only
                    float relief = saturate(1.3 - camDist * 0.07);
                    if (relief > 0.0) N = normalize(N + float3(0.0, 0.0, (grain - 1.0) * 0.25 * relief));
                }
                albedo *= IN.color.g;

                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);
                half3 sun = (half3)mainLight.color;
                float ndotl = saturate(dot(N, L));
                half3 ambient = SampleSH(N) * 0.62h + _EnvSkyHorizonColor.rgb * 0.18h;
                ambient = lerp(ambient, dot(ambient, half3(0.35h, 0.45h, 0.20h)), 0.35h);
                half3 col = albedo * (1.0h - metal * 0.55h) * (ambient * (0.55h + 0.45h * (half)saturate(N.y + 1.0)) + sun * (half)(ndotl * 0.85));

                // Bare zinc mirrors the sky above and the road below, softly
                float3 R = reflect(-V, N);
                half3 sky = lerp(_EnvSkyHorizonColor.rgb, _EnvSkyZenithColor.rgb, (half)saturate(R.y * 1.4));
                half3 env = lerp(half3(0.10h, 0.10h, 0.10h) * (sun * 0.6h + _EnvSkyHorizonColor.rgb * 0.5h), sky, (half)smoothstep(-0.25, 0.25, R.y));
                env = lerp(env, dot(env, half3(0.30h, 0.50h, 0.20h)), 0.6h); // dull zinc takes little colour from the sky
                float fresnel = pow(1.0 - saturate(dot(N, V)), 5.0);
                col += env * (metal * 0.55h * _SteelColor.rgb * 1.2h * lerp(1.0h, rain, 0.5h) + (half)(fresnel * 0.10 * gloss)) * IN.color.g;
                float3 H = normalize(L + V);
                float3 nDdx = ddx(N), nDdy = ddy(N);
                float curve = saturate((dot(nDdx, nDdx) + dot(nDdy, nDdy)) * 1.4 + dot(fwidth(N), 1.0) * 1.2); // no sparkle where a bend is thinner than a pixel
                col += sun * (half)(pow(saturate(dot(N, H)), lerp(10.0, 46.0, gloss * (1.0 - curve))) * gloss * (0.10 + 0.9 * metal) * (1.0 - 0.80 * curve) * ndotl);
                // Street lamps at night: one every 40 m, 8.4 m up, reaching over the edge of the road
                float night = smoothstep(0.35, 0.95, _EnvNightFactor);
                if (night > 0.0)
                {
                    float dz = (frac((pos.z - 20.0) * 0.025 + 0.5) - 0.5) * 40.0;
                    float3 toLamp = normalize(float3(sign(pos.x) * 10.6 - pos.x, 8.4 - pos.y, -dz));
                    half lamp = (half)(night * exp(-dz * dz * 0.008) * (0.25 + 0.75 * saturate(dot(N, toLamp))));
                    half3 lampCol = lerp(half3(0.66h, 0.82h, 0.95h), half3(1.0h, 0.72h, 0.42h), (half)step(0.0, sin(pos.z * 0.0523599)));
                    col += lampCol * (albedo * lamp * 0.75h + metal * lamp * (half)pow(saturate(dot(N, normalize(toLamp + V))), 24.0) * 0.5h);
                }
                col += glow;

                float tunnelMask = smoothstep(0.0, _EnvTunnelBounds.z, pos.z - _EnvTunnelBounds.x)
                                 * smoothstep(0.0, _EnvTunnelBounds.z, _EnvTunnelBounds.y - pos.z)
                                 * _EnvTunnelBounds.w;
                if (tunnelMask > 0.001)
                {
                    float dzT = (frac(pos.z * 0.1) - 0.5) * 10.0;
                    float coveGlow = 0.08 + 0.18 * exp(-dzT * dzT * 0.024);
                    half3 tCol = albedo * (half3(0.08h, 0.09h, 0.11h) + half3(1.0h, 0.88h, 0.70h) * (half)coveGlow) * 1.5h + glow;
                    col = lerp(col, tCol, (half)tunnelMask);
                }

                half3 tunFogCol = lerp(unity_FogColor.rgb, half3(0.10h, 0.095h, 0.09h), (half)tunnelMask);
                // Per pixel: the faces are up to 120 m long
                float fogFactor = ComputeFogFactorZ0ToFar(max(0.0, -TransformWorldToView(pos).z));
                col = MixFogColor(col, tunFogCol, fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
