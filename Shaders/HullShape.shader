// THE SHAPE OF A VESSEL AS THE AIR MEETS IT (HullShape.cs): all its meshes seen along the flow, and from that one picture for ReentryPlasma.shader and WakeFlow.shader.
// Every point of the front pushes a small bow shock ahead of itself, a paraboloid; the shock of the vessel is the foremost of them all. This keeps the outline of flaps and
// noses, and a minimum over paraboloids can be taken along x and then along y. Lengths in metres from the middle of the vessel, along the flow.
Shader "RaymarchedPlumeTrails/HullShape"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        CGINCLUDE
        #pragma target 3.5
        #include "UnityCG.cginc"
        #define NONE 9000.0
        sampler2D _ShapeFrom;
        float4 _ShapeSize;             // points across and up, metres a point across and up
        float _ShapeBend;              // radius of the paraboloids at their tip (m)
        float4 From(float2 at) { return tex2Dlod(_ShapeFrom, float4(at / _ShapeSize.xy, 0.0, 0.0)); }
        ENDCG

        Pass   // 0: the meshes: -front, back
        {
            Blend One One
            BlendOp Max
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4x4 _ShapeFrame;      // world -> across, up (-1 .. 1), metres along the flow
            struct v2f { float4 pos : SV_POSITION; float along : TEXCOORD0; };
            v2f vert (float4 vertex : POSITION)
            {
                v2f o; float3 p = mul(_ShapeFrame, float4(mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0)).xyz, 1.0)).xyz;
                #if UNITY_UV_STARTS_AT_TOP
                o.pos = float4(p.x, -p.y, 0.5, 1.0);
                #else
                o.pos = float4(p.xy, 0.0, 1.0);
                #endif
                o.along = p.z; return o;
            }
            float4 frag (v2f i) : SV_Target { return float4(-i.along, i.along, 0.0, 0.0); }
            ENDCG
        }
        Pass   // 1: a quarter of the size, so that a fin seen edge on is not lost between the points
        {
            Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float2 first = floor(i.uv * _ShapeSize.xy) * 4.0 + 0.5; float4 most = -NONE * 1.2;
                [unroll] for (int k = 0; k < 16; k++) most = max(most, tex2Dlod(_ShapeFrom, float4((first + float2(k % 4, k / 4)) / (4.0 * _ShapeSize.xy), 0.0, 0.0)));
                return most;
            }
            ENDCG
        }
        Pass   // 2: along x: shock, square of the way to the hull and out of it, back of the nearest hull
        {
            Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float2 at = i.uv * _ShapeSize.xy; float4 best = float4(NONE, NONE, NONE, 0.0);
                [loop]
                for (float x = 0.5; x < _ShapeSize.x; x += 1.0)
                {
                    float2 hull = From(float2(x, at.y)).rg; float way = (x - at.x) * _ShapeSize.z; way *= way;
                    if (hull.x > -NONE) { best.x = min(best.x, way / (2.0 * _ShapeBend) - hull.x); if (way < best.y) { best.y = way; best.w = hull.y; } }
                    else best.z = min(best.z, way);
                }
                return best;
            }
            ENDCG
        }
        Pass   // 3: the same along y
        {
            Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float2 at = i.uv * _ShapeSize.xy; float4 best = float4(NONE, NONE, NONE, 0.0);
                [loop]
                for (float y = 0.5; y < _ShapeSize.y; y += 1.0)
                {
                    float4 row = From(float2(at.x, y)); float way = (y - at.y) * _ShapeSize.w; way *= way;
                    best.xz = min(best.xz, row.xz + float2(way / (2.0 * _ShapeBend), way));
                    if (row.y + way < best.y) { best.y = row.y + way; best.w = row.w; }
                }
                return best;
            }
            ENDCG
        }
        Pass   // 4: smoothed: shock, metres to the outline (below 0 inside), back of the hull, 1 = the shock stands across the flow / 0 = along it
        {
            Blend Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            float3 Smooth(float2 at)
            {
                float3 sum = 0.0;
                [unroll] for (int k = 0; k < 9; k++)
                {
                    float2 off = float2(k % 3, k / 3) - 1.0; float4 s = From(clamp(at + off, 0.5, _ShapeSize.xy - 0.5));
                    sum += float3(s.x, sqrt(s.y) - sqrt(s.z), s.w) * ((2.0 - abs(off.x)) * (2.0 - abs(off.y)) / 16.0);
                }
                return sum;
            }
            float4 frag (v2f_img i) : SV_Target
            {
                float2 at = i.uv * _ShapeSize.xy, e = float2(1.0, 0.0);
                float2 slope = float2(Smooth(at + e).x - Smooth(at - e).x, Smooth(at + e.yx).x - Smooth(at - e.yx).x) / (2.0 * _ShapeSize.zw);
                return float4(Smooth(at), 1.0 / sqrt(1.0 + dot(slope, slope)));
            }
            ENDCG
        }
    }
    FallBack Off
}
