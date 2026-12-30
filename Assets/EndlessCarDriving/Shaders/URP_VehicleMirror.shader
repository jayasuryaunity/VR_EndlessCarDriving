Shader "EndlessCarDriving/URP_VehicleMirror"
{
    Properties
    {
        _MirrorTex ("Mirror Reflection RT", 2D) = "black" {}
        _MirrorTint ("Mirror Tint", Color) = (0.94, 0.97, 1.0, 1.0)
        _Brightness ("Night Exposure Boost", Range(0.5, 4.0)) = 1.08
        _FresnelStrength ("Glass Fresnel Sheen", Range(0.0, 1.0)) = 0.22
        _AxisUOS ("Local U Axis", Vector) = (1, 0, 0, 0)
        _OffsetU ("Local U Offset", Float) = 0.5
        _AxisVOS ("Local V Axis", Vector) = (0, 1, 0, 0)
        _OffsetV ("Local V Offset", Float) = 0.5
        _FlipX ("Flip Mirror X", Float) = 0.0
        _FlipY ("Flip Mirror Y", Float) = 0.0
        _ViewRect ("Part Of The Mirror Texture (offset, size)", Vector) = (0, 0, 1, 1)
        _CrackAmount ("Crash Mirror Crack", Range(0.0, 1.0)) = 0.0
        [NoScaleOffset] _MirrorDataTex ("Mirror Shatter Data", 2D) = "black" {}
        [NoScaleOffset] _MirrorNormTex ("Mirror Shatter Normal", 2D) = "bump" {}
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "VehicleMirrorForward"
            Cull Back
            ZWrite On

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
                float2 mirrorUV   : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 viewDirWS  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_MirrorTex);      SAMPLER(sampler_MirrorTex);
            TEXTURE2D(_MirrorDataTex);  SAMPLER(sampler_MirrorDataTex);
            TEXTURE2D(_MirrorNormTex);  SAMPLER(sampler_MirrorNormTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MirrorTex_ST;
                half4 _MirrorTint;
                half _Brightness;
                half _FresnelStrength;
                float4 _AxisUOS;
                float _OffsetU;
                float4 _AxisVOS;
                float _OffsetV;
                float _FlipX;
                float _FlipY;
                float4 _ViewRect;
                float _CrackAmount;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vpi = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vpi.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(vpi.positionWS);

                float u = saturate(dot(input.positionOS.xyz, _AxisUOS.xyz) + _OffsetU);
                float v = saturate(dot(input.positionOS.xyz, _AxisVOS.xyz) + _OffsetV);

                u = _FlipX > 0.5 ? (1.0 - u) : u;
                v = _FlipY > 0.5 ? (1.0 - v) : v;
                output.mirrorUV = float2(u, v);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 sampleUV = input.mirrorUV;
                half4 dat = half4(0, 0, 0, 0);
                float3 tNorm = float3(0, 0, 1);
                float prog = 0.0;

                if (_CrackAmount > 0.002)
                {
                    dat = SAMPLE_TEXTURE2D(_MirrorDataTex, sampler_MirrorDataTex, input.mirrorUV);
                    half3 nEnc = SAMPLE_TEXTURE2D(_MirrorNormTex, sampler_MirrorNormTex, input.mirrorUV).rgb;
                    tNorm = float3(nEnc.x * 2.0 - 1.0, nEnc.y * 2.0 - 1.0, max(0.05, nEnc.z * 2.0 - 1.0));
                    float t = saturate(_CrackAmount);
                    prog = 1.0 - smoothstep(t * 1.18 - 0.14, t * 1.18 + 0.03, 1.0 - dat.a);
                    if (t >= 0.995) prog = 1.0;

                    // Optical per-shard mirror tilt splits reflected cars behind!
                    sampleUV = saturate(input.mirrorUV + tNorm.xy * (0.030 * prog));
                }

                // The three mirrors share one wide rear view, each shows its own part of it
                sampleUV = _ViewRect.xy + sampleUV * _ViewRect.zw;

                // 4-tap rotated-grid subpixel filter stops distant road dashes & guardrails from shimmering across stereo head motion
                float2 uvDx = ddx(sampleUV) * 0.45;
                float2 uvDy = ddy(sampleUV) * 0.45;
                half3 c0 = SAMPLE_TEXTURE2D(_MirrorTex, sampler_MirrorTex, sampleUV + uvDx * 0.75 + uvDy * 0.25).rgb;
                half3 c1 = SAMPLE_TEXTURE2D(_MirrorTex, sampler_MirrorTex, sampleUV - uvDx * 0.75 - uvDy * 0.25).rgb;
                half3 c2 = SAMPLE_TEXTURE2D(_MirrorTex, sampler_MirrorTex, sampleUV - uvDx * 0.25 + uvDy * 0.75).rgb;
                half3 c3 = SAMPLE_TEXTURE2D(_MirrorTex, sampler_MirrorTex, sampleUV + uvDx * 0.25 - uvDy * 0.75).rgb;
                half3 texCol = (c0 + c1 + c2 + c3) * 0.25h;
                half3 litMirror = min(texCol * _MirrorTint.rgb * _Brightness, 2.4h);

                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                float3 dndx = ddx(n);
                float3 dndy = ddy(n);
                float nVar = saturate((dot(dndx, dndx) + dot(dndy, dndy)) * 1.15);
                float ndotv = saturate(dot(n, v));
                half fresnel = pow(1.0h - (half)ndotv, 3.2h) * _FresnelStrength * (half)(1.0 - nVar * 0.75);
                litMirror += half3(0.45h, 0.58h, 0.72h) * fresnel;

                float2 edgeDist = min(input.mirrorUV, 1.0 - input.mirrorUV);
                half edgeMask = smoothstep(0.0h, 0.045h, (half)min(edgeDist.x, edgeDist.y));
                litMirror *= lerp(0.55h, 1.0h, edgeMask);

                if (prog > 0.002)
                {
                    float crack = smoothstep(0.08, 0.72, dat.r * prog);
                    float dark = smoothstep(0.10, 0.68, dat.g * prog);
                    float frost = dat.b * prog;

                    // Per-shard slight luminance shift + razor-sharp dark silver-backing split + icy specular glint
                    litMirror *= lerp(1.0h, (half)saturate(0.88 + tNorm.x * 0.24 + tNorm.y * 0.20), (half)prog);
                    litMirror = lerp(litMirror, half3(0.015h, 0.03h, 0.04h), saturate((half)dark * 0.94h));
                    Light mainLight = GetMainLight();
                    float spec = pow(saturate(dot(normalize(n + tNorm * 0.55), normalize(mainLight.direction + v))), 64.0);
                    litMirror = lerp(litMirror, half3(0.86h, 0.96h, 0.98h) * saturate(0.46h + (half)spec * 1.15h), saturate((half)crack * 0.88h));
                    litMirror = lerp(litMirror, half3(0.78h, 0.88h, 0.90h), saturate((half)frost * 0.72h));
                }

                return half4(litMirror, 1.0h);
            }
            ENDHLSL
        }
    }
}
