// THE FLOW OF THE HOT AIR BEHIND A VESSEL THAT ENTERS AN ATMOSPHERE (WakeFlow.cs): it makes the streaks and curls of the wake (ReentryPlasma.shader).
// The wake is cut into slices across the flight, which lie side by side in one picture. Each is born at the hull, falls behind and swirls within itself, so a flat
// incompressible flow in every slice will do ("2D + time", as for the flow round slender bodies). Solved after Stam: carry everything along, then take the divergence out.
// Lengths in radii of the hull. State: heat, speed (xy).
Shader "RaymarchedPlumeTrails/WakeFlow"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always Blend Off
        CGINCLUDE
        #pragma target 3.5
        #pragma vertex vert_img
        #include "UnityCG.cginc"

        // as in WakeFlow.cs and ReentryPlasma.shader
        #define CELLS float2(128.0, 64.0)
        #define TILES float2(8.0, 8.0)
        #define SHELL 0.26             // thickness of the hot layer
        #define SWIRL 0.34             // strength of the swirls
        #define PAIR 0.30              // the two vortices that roll up behind a body on either side of it, turning against each other
        #define SHED 0.42              // ... and how much they break off by turns, left and right

        sampler2D _FlowState, _FlowPressure;       // heat, speed; pressure, divergence
        sampler2D _FlowShape;                      // HullShape.shader
        float4 _FlowStep;                          // half of the picture (radii), age of the flow (s), radius (m)

        float2 Cell() { return 2.0 * _FlowStep.xy / CELLS; }
        // the point (0.5 .. CELLS - 0.5) of a slice, and the slice
        float3 Here(float2 uv) { float2 at = uv * TILES, tile = floor(at); return float3((at - tile) * CELLS, tile.y * TILES.x + tile.x); }
        float2 There(float2 p, float slice) { float row = floor((slice + 0.5) / TILES.x); return (float2(slice - row * TILES.x, row) + clamp(p, 0.5, CELLS - 0.5) / CELLS) / TILES; }
        float4 State(float2 p, float slice) { return tex2Dlod(_FlowState, float4(There(p, slice), 0.0, 0.0)); }
        float2 Press(float2 p, float slice) { return tex2Dlod(_FlowPressure, float4(There(p, slice), 0.0, 0.0)).rg; }
        float Inside(float2 p) { return all(p > 1.0 && p < CELLS - 1.0) ? 1.0 : 0.0; }

        // the disturbances at birth, about -1 .. 1: slow broad ones and quick fine ones
        // Four slices travel downstream per solve. Give the new slices
        // different birth times so they don't form repeating bands.
        static float birth;
        float Wave(float2 p)
        {
            float sum = 0.0, t = birth;
            [unroll]
            for (int i = 0; i < 14; i++)
            {
                float4 h = frac(sin((i + 1.0) * float4(12.9898, 78.233, 37.719, 4.581)) * 43758.5453);
                sum += sin((0.3 + 2.4 * h.x) * (i % 2 == 0 ? 1.0 : -1.0) * p.x + (0.4 + 2.2 * h.y) * p.y + (0.6 + 4.0 * h.z) * t + 6.2832 * h.w);
            }
            return sum / 2.65;
        }
        float Away(float2 p) { return tex2Dlod(_FlowShape, float4(0.5 + 0.5 * p / _FlowStep.xy, 0.0, 0.0)).g / _FlowStep.w; }
        float Stream(float2 p) { float a = Away(p); return exp(-a * a / (4.0 * SHELL * SHELL)) * (SWIRL * Wave(p) + PAIR * p.y * cos(1.1 * p.x) + SHED * sin(3.6 * birth + 0.9 * p.x) * (1.0 - 0.4 * p.y * p.y)); }
        ENDCG

        Pass   // 0: every slice becomes the next one, a step older; the first is born, a hot layer round the shadow of the hull
        {
            CGPROGRAM
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float3 at = Here(i.uv); float2 cell = Cell();
                if (at.z > 3.5)
                {
                    float2 speed = State(at.xy, at.z - 4.0).yz;
                    // The swirls grow behind the hull. At full strength from the first step they tore the layer apart at once: a hard edge across the wake there.
                    return State(at.xy - 2.0 * smoothstep(-4.0, 30.0, at.z) * speed / cell, at.z - 4.0) * Inside(at.xy);
                }
                birth = _FlowStep.z - at.z / 40.0;
                float2 p = (at.xy - 0.5 * CELLS) * cell; float a = Away(p); float2 far = float2(0.7, 0.0);
                // the tips of flaps and noses heat the air most and trail streamers: there the outline bends away on all sides
                float tip = saturate(1.6 * (0.25 * (Away(p + far) + Away(p - far) + Away(p + far.yx) + Away(p - far.yx)) - a));
                float heat = exp(-a * a / (SHELL * SHELL)) * (0.65 + 1.3 * tip) * clamp(0.85 + 0.45 * Wave(p), 0.1, 1.5);
                // out of a stream function: no divergence to begin with
                float2 e = float2(0.5 * cell.y, 0.0);
                return float4(heat, (Stream(p + e.yx) - Stream(p - e.yx)) / (2.0 * e.x), (Stream(p - e.xy) - Stream(p + e.xy)) / (2.0 * e.x), 0.0);
            }
            ENDCG
        }
        Pass   // 1: how much air the flow makes or loses
        {
            CGPROGRAM
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float3 at = Here(i.uv); float2 cell = Cell(), e = float2(1.0, 0.0);
                float loss = (State(at.xy + e, at.z).y - State(at.xy - e, at.z).y) / (2.0 * cell.x) + (State(at.xy + e.yx, at.z).z - State(at.xy - e.yx, at.z).z) / (2.0 * cell.y);
                return float4(0.0, loss * Inside(at.xy), 0.0, 0.0);
            }
            ENDCG
        }
        Pass   // 2: the pressure that evens it out, one turn of Jacobi
        {
            CGPROGRAM
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float3 at = Here(i.uv); float2 cell = Cell(), k = 1.0 / (cell * cell), e = float2(1.0, 0.0);
                float loss = Press(at.xy, at.z).y;
                float even = ((Press(at.xy + e, at.z).x + Press(at.xy - e, at.z).x) * k.x + (Press(at.xy + e.yx, at.z).x + Press(at.xy - e.yx, at.z).x) * k.y - loss) / (2.0 * (k.x + k.y));
                return float4(even * Inside(at.xy), loss, 0.0, 0.0);
            }
            ENDCG
        }
        Pass   // 3: the flow without what the pressure takes away
        {
            CGPROGRAM
            #pragma fragment frag
            float4 frag (v2f_img i) : SV_Target
            {
                float3 at = Here(i.uv); float2 cell = Cell(), e = float2(1.0, 0.0);
                float4 s = State(at.xy, at.z);
                s.yz -= float2(Press(at.xy + e, at.z).x - Press(at.xy - e, at.z).x, Press(at.xy + e.yx, at.z).x - Press(at.xy - e.yx, at.z).x) / (2.0 * cell);
                return s;
            }
            ENDCG
        }
    }
    FallBack Off
}
