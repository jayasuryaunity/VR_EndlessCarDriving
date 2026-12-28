Shader "Hidden/EndlessCarDriving/TriangleId"
{
    // Editor only: writes "id of the first triangle of the draw + triangle index" as a colour. Used by CockpitVisibilityBaker.
    SubShader
    {
        CGINCLUDE
        #pragma target 4.5
        #pragma vertex vert
        #pragma fragment frag
        #include "UnityCG.cginc"

        float _IdBase;

        float4 vert(float4 pos : POSITION) : SV_POSITION { return UnityObjectToClipPos(pos); }

        float4 frag(uint prim : SV_PrimitiveID) : SV_Target
        {
            uint id = (uint)(_IdBase + 0.5) + prim + 1u;
            return float4(id & 255u, (id >> 8) & 255u, (id >> 16) & 255u, 255u) / 255.0;
        }
        ENDCG

        Pass { Cull Back ZWrite On ZTest LEqual CGPROGRAM ENDCG }
        Pass { Cull Off  ZWrite On ZTest LEqual CGPROGRAM ENDCG }
    }
}
