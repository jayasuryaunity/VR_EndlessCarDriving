Shader "EndlessCarDriving/URP_CabinAmbientStrip"
{
    // The LED lines of the cabin. The same shader draws the solid light guide and, with _Halo = 1, the soft glow around it:
    // a ribbon that always faces the eye. The project renders without HDR and bloom, so the glow is part of the mesh.
    Properties
    {
        [Toggle] _Halo ("Glow Ribbon (0/1)", Float) = 0
        _HaloWidth ("Glow Half Width (m)", Range(0.005, 0.08)) = 0.034
        _HaloStrength ("Glow Strength", Range(0, 2)) = 0.95
        _CoreWhite ("White In The Middle", Range(0, 1)) = 0.9
        [HideInInspector] _DstBlend ("Destination Blend", Float) = 0
        [HideInInspector] _ZWrite ("Z Write", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off
        ZWrite [_ZWrite]
        ZTest LEqual
        Blend One [_DstBlend]

        Pass
        {
            Name "CabinAmbientStrip"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 alongOS    : NORMAL;     // direction of the line, not a surface normal
                float4 uv         : TEXCOORD0;  // x = across -1..1, y = along 0..1, z = brightness at this point
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half3  uv         : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                float _Halo;
                float _HaloWidth;
                float _HaloStrength;
                float _CoreWhite;
                float _DstBlend;
                float _ZWrite;
            CBUFFER_END

            half4 _CabinAmbientColor;   // rgb = colour, a = level 0..1
            float _CabinAmbientReveal;  // 0..1.2, the light runs along the lines when it switches on

            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 ws = TransformObjectToWorld(IN.positionOS.xyz);
                if (_Halo > 0.5)
                {
                    float3 toEye = GetCameraPositionWS() - ws;
                    float dist = max(length(toEye), 0.05);
                    toEye /= dist;
                    float3 along = TransformObjectToWorldDir(IN.alongOS);
                    float3 side = cross(along, toEye);
                    side /= max(length(side), 0.15);
                    ws += side * (IN.uv.x * _HaloWidth);
                    // Closer to this eye along its own view ray: same place on screen, but not cut off by the panel below
                    ws += toEye * min(0.03, dist * 0.25);
                }
                OUT.positionCS = TransformWorldToHClip(ws);
                half on = (half)saturate((_CabinAmbientReveal - IN.uv.y) * 6.0);
                OUT.uv = half3(IN.uv.x, on, IN.uv.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                half level = IN.uv.y * IN.uv.z * _CabinAmbientColor.a;
                half x = abs(IN.uv.x);
                half3 tint = _CabinAmbientColor.rgb;
                if (_Halo > 0.5)
                {
                    half r = 1.0h - x;
                    half glow = r * r * (0.35h + 0.65h * r * r);
                    return half4(tint * (glow * level * (half)_HaloStrength), 0.0h);
                }
                half3 hot = lerp(tint, half3(0.52h, 0.90h, 1.0h), (half)_CoreWhite * (1.0h - x * x * x));
                // The unlit light guide looks like dark plastic
                return half4(lerp(half3(0.012h, 0.013h, 0.016h), hot, level), 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
