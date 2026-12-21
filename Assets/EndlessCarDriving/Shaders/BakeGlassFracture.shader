Shader "Hidden/EndlessCarDriving/BakeGlassFracture"
{
    Properties
    {
        _WaveMin ("Wave Min Normalized Radius", Float) = 0.0
        _WaveMax ("Wave Max Normalized Radius", Float) = 1.0
        _Seed ("Random Seed", Float) = 1.0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" }
        Cull Off
        ZWrite Off
        ZTest Always

        // Pass 0: Accumulate crisp fracture ridges, dark TIR seams, and laminated PVB frost via BlendOp Max
        Pass
        {
            Name "BakeGlassData"
            BlendOp Max
            Blend One One

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0; // x: cross [-1..1] for lines / subparam, y: type (0=line, 1=shard, 2=frostCore)
                float2 uv1        : TEXCOORD1; // x: rNorm [0..1], y: bevelSign (-1 or +1)
                float4 color      : COLOR;     // r: crack, g: tirDark, b: frost, a: strengthScale
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float4 color      : COLOR;
                float2 bakeUV     : TEXCOORD2;
            };

            float _WaveMin;
            float _WaveMax;
            float _Seed;

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21) + _Seed * 0.0173);
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.bakeUV = input.positionOS.xy;
                output.positionCS = mul(UNITY_MATRIX_VP, float4(input.positionOS.xy, 0.0, 1.0));
                output.uv0 = input.uv0;
                output.uv1 = input.uv1;
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                clip(_WaveMax - input.uv1.x + 0.001);

                float kind = input.uv0.y;
                float2 buv = input.bakeUV;
                float microNoise = ValueNoise(buv * 140.0);
                float ultraNoise = ValueNoise(buv * 340.0);
                float coarseNoise = ValueNoise(buv * 34.0 + 7.3);

                if (kind < 0.5)
                {
                    // Ultra-crisp razor hairline cleavage ridge + high-contrast adjacent dark TIR wall
                    float edgeJitter = (microNoise - 0.5) * 0.16 + (coarseNoise - 0.5) * 0.09;
                    float s = input.uv0.x + edgeJitter;
                    float bevelSign = input.uv1.y >= 0.0 ? 1.0 : -1.0;

                    float brightCore = exp(-s * s * 8.5);
                    float razorSpark = exp(-s * s * 16.0);
                    float crackVal = saturate((brightCore * 0.80 + razorSpark * 0.50) * input.color.r * (0.84 + 0.24 * ultraNoise));

                    float sDark = s - 0.34 * bevelSign;
                    float tirWall = exp(-sDark * sDark * 9.0) * input.color.g * (0.84 + 0.22 * microNoise);

                    float marginFrost = exp(-s * s * 3.8) * input.color.b * (0.28 + 0.80 * coarseNoise);
                    float maskVal = saturate(max(max(crackVal, tirWall), marginFrost) * 1.18);

                    return half4((half)crackVal, (half)tirWall, (half)marginFrost, (half)maskVal);
                }
                else if (kind < 1.5)
                {
                    // Inner fractured stress zone holds crystalline crazing density while outer shards remain glass-clear
                    float radial = input.uv0.x;
                    float shardGranular = microNoise * 0.55 + ultraNoise * 0.45;
                    float crush = input.color.b * saturate(1.0 - radial * 0.40) * (0.25 + 0.85 * shardGranular);
                    crush = smoothstep(0.18, 0.74, crush) * input.color.a;
                    return half4((half)(crush * 0.28 * ultraNoise), 0.0h, (half)crush, (half)saturate(max(crush, input.color.a * 0.22)));
                }
                else
                {
                    // Pulverized white/aqua laminated star core crater with dense micro-crystal sparkle
                    float rLocal = saturate(input.uv0.x);
                    float starNoise = ValueNoise(buv * 110.0) * 0.50 + coarseNoise * 0.50;
                    float density = (1.0 - smoothstep(0.06, 1.0, rLocal + (starNoise - 0.5) * 0.48));
                    float frostCore = saturate(density * input.color.b * (0.62 + 0.58 * ultraNoise));
                    float microCrack = saturate(density * input.color.r * (0.34 + 0.90 * pow(ultraNoise, 1.45)));
                    float darkPit = saturate(smoothstep(0.40, 0.86, density) * input.color.g * (1.0 - ultraNoise * 0.45));
                    return half4((half)microCrack, (half)darkPit, (half)frostCore, (half)max(frostCore, microCrack));
                }
            }
            ENDHLSL
        }

        // Pass 1: Accumulate per-shard planar normal tilts & fracture edge bevel normals into NormRT
        Pass
        {
            Name "BakeGlassNormals"
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float4 color      : COLOR;     // rg = encoded tangent tilt (0..1 around 0.5), b = strength, a = writeAlpha
                float3 normalOS   : NORMAL;    // xy = tangent tilt vector (-1..+1)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv0        : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float4 color      : COLOR;
                float2 tiltXY     : TEXCOORD2;
            };

            float _WaveMin;
            float _WaveMax;

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = mul(UNITY_MATRIX_VP, float4(input.positionOS.xy, 0.0, 1.0));
                output.uv0 = input.uv0;
                output.uv1 = input.uv1;
                output.color = input.color;
                output.tiltXY = input.normalOS.xy;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                clip(_WaveMax - input.uv1.x + 0.001);
                clip(input.uv1.x - _WaveMin + 0.0005);

                float kind = input.uv0.y;
                if (kind < 0.5)
                {
                    // Line bevel sharp normal ridge across crack width
                    float s = input.uv0.x;
                    float ridge = exp(-s * s * 6.5) * (-s);
                    float2 nXY = clamp(input.tiltXY * (ridge * 2.2), -0.92, 0.92);
                    float alpha = saturate(exp(-s * s * 5.0) * input.color.a);
                    return half4((half)(nXY.x * 0.5 + 0.5), (half)(nXY.y * 0.5 + 0.5), 1.0h, (half)alpha);
                }
                else
                {
                    // Planar broken shard polygon tilt
                    float2 nXY = clamp(input.tiltXY, -0.85, 0.85);
                    float alpha = saturate(input.color.a);
                    return half4((half)(nXY.x * 0.5 + 0.5), (half)(nXY.y * 0.5 + 0.5), 1.0h, (half)alpha);
                }
            }
            ENDHLSL
        }
    }
}
