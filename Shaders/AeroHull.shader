// THE SURFACE OF A VESSEL FOR AeroFlow.compute: every triangle of its meshes, drawn along the three axes of the grid, leaves its nearest point in each cell it passes.
Shader "RaymarchedPlumeTrails/AeroHull"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            ColorMask 0
            CGPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4x4 _AeroGrid;        // world -> cells
            float4 _AeroCells;         // cells across, up, along (the even part)
            int _AeroAxis;
            RWStructuredBuffer<uint> _AeroNear : register(u1);
            struct v2f { float4 pos : SV_POSITION; float3 at : TEXCOORD0; };
            v2f vert (float4 vertex : POSITION)
            {
                v2f o; o.at = mul(_AeroGrid, float4(mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0)).xyz, 1.0)).xyz;
                float3 p = o.at / _AeroCells.xyz * 2.0 - 1.0; float2 q = _AeroAxis == 0 ? p.yz : _AeroAxis == 1 ? p.xz : p.xy;
                o.pos = float4(q, 0.5, 1.0); return o;
            }
            float4 frag (v2f i) : SV_Target
            {
                // each triangle only from the side where it is seen broadest
                float3 n = abs(cross(ddx(i.at), ddy(i.at))); float mine = _AeroAxis == 0 ? n.x : _AeroAxis == 1 ? n.y : n.z;
                if (mine < max(n.x, max(n.y, n.z)) * 0.999 || any(i.at < 0.0) || any(i.at >= _AeroCells.xyz)) discard;
                float3 cell = floor(i.at), in_ = i.at - cell; uint3 q = (uint3)min(in_ * 128.0, 127.0);
                uint key = ((uint)min(length(in_ - 0.5) * 1100.0, 1023.0) << 21) | (q.x << 14) | (q.y << 7) | q.z;
                InterlockedMin(_AeroNear[(uint)(cell.x + _AeroCells.x * (cell.y + _AeroCells.y * cell.z))], key);
                return 0.0;
            }
            ENDCG
        }
    }
}
