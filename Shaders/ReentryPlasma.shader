// THE GLOWING AIR OF A REENTRY (ReentryPlasma.cs): a blinding bow shock in front of the hull and smooth sheets of light that run off its edge into a long wake.
// The shape of the hull comes from HullShape.shader. The streaks and curls of the wake are the flow of WakeFlow.shader.
Shader "RaymarchedPlumeTrails/ReentryPlasma"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            // drawn into the mod's reduced-resolution smoke buffer: premultiplied colour, and (distance, weight) for the temporal upscaling
            Blend 0 One OneMinusSrcAlpha
            Blend 1 One One
            ZWrite Off
            ZTest Always
            Cull Front

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            #define STEPS 96
            #define SHOCK_STANDOFF 0.10    // radii that the shock stands in front of the hull
            #define SHOCK_WIDTH 0.85       // radii beside the hull where it lies down along the flow
            #define WAKE_OPENING 0.06      // m that the wake widens a metre
            // as in WakeFlow.shader: points along and across the shadow, slices, the slices side by side
            #define WAKE_CELLS float2(128.0, 64.0)
            #define WAKE_DEEP 64.0
            #define WAKE_TILES float2(8.0, 8.0)

            sampler2D_float _CameraDepthTexture;
            sampler2D _ReWakeBefore, _ReWakeNow, _ReShape;
            float4 _PlumeJitter;           // temporal upscaling: sub-pixel offset (xy) and dither seed (zw)
            float4 _ReHull;                // middle of the vessel (world), its thickness as a radius (m)
            float4 _ReAcross, _ReUp;       // the picture of its shape: x and y (world), half of its size (m)
            float4 _ReFlow;                // where the air goes, length of the wake (m)
            float4 _ReLook;                // brightness, thin air 0..1, part of the step of the flow that is over, 1 = all of it / 0 = the wake alone
            float4 _ReBox;                 // from the middle: the end of it all against the flow and along it, the front of the vessel; length of the vessel (m)

            float4 _ReHot, _ReWarm, _ReCool, _ReStreak, _ReShock;      // colours (ReentryLook): the hot air, further back, its outside, its streaks (a: how much all of it covers), the shock

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float4 scr : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.scr = ComputeScreenPos(o.pos);
                return o;
            }

            // the plasma flies with its vessel
            float4x4 _PlumeReprojView, _PlumeBefore;
            float2 ScreenStep(float3 now, float3 before)
            {
                float3 a = mul(UNITY_MATRIX_V, float4(now, 1.0)).xyz, b = mul(_PlumeReprojView, mul(UNITY_MATRIX_V, float4(before, 1.0))).xyz;
                if (max(a.z, b.z) > -0.05) return 9.0;
                return (b.xy / -b.z - a.xy / -a.z) * float2(unity_CameraProjection._11, unity_CameraProjection._22) * 0.5;
            }

            // a place in the flow round the hull
            struct Stream
            {
                float gap;          // m to the edge of the wake, below 0 inside
                float width;        // m, half of the thickness of the wake here
                float sheet;        // m, thickness of the glowing sheet on the edge
                float behind;       // m behind the hull, below 0 beside it or in front
                float shock;        // m to the shock, below 0 behind it
                float head;         // 1 = the air meets the shock head on, 0 = from the side
                float past;         // m from the shock along the flow
                float lead;         // 1 where the vessel meets the air first, less further back
                float room;         // 1, 0 at the end of the picture
            };

            // p = across, up, along the flow, from the middle of the vessel
            Stream StreamAt(float3 p)
            {
                float r = _ReHull.w; float2 half_ = float2(_ReAcross.w, _ReUp.w), at = p.xy / half_, out_ = max(abs(p.xy) - half_, 0.0);
                float4 hull = tex2Dlod(_ReShape, float4(0.5 + 0.5 * at, 0.0, 0.0));
                Stream s;
                // the paraboloids open for ever; the pressure behind the shock drops and it lies down along the flow
                float beside = max(hull.g + length(out_), 0.0) / (SHOCK_WIDTH * r), bend = beside * beside * beside, steep = sqrt(max(1.0 / (hull.a * hull.a) - 1.0, 0.0)) + 4.0 * bend / SHOCK_WIDTH;
                float front = hull.x + r * (bend * beside - SHOCK_STANDOFF);
                s.head = 1.0 / sqrt(1.0 + steep * steep); s.shock = (front - p.z) * s.head + length(out_); s.past = max(p.z - front, 0.0);
                s.lead = exp(-max(front + SHOCK_STANDOFF * r + _ReBox.z, 0.0) / (0.7 * _ReBox.w));
                float raw = p.z - hull.b, b = clamp(raw, 0.0, _ReFlow.w);
                s.behind = raw; s.width = r + WAKE_OPENING * b; s.sheet = 0.16 * r + 0.075 * b;
                s.gap = hull.g + length(out_) - WAKE_OPENING * b;
                float2 edge = smoothstep(0.75, 1.0, abs(at)); s.room = (1.0 - edge.x) * (1.0 - edge.y);
                return s;
            }

            float Slice(sampler2D wake, float2 cell, float n)
            {
                n = clamp(n, 0.0, WAKE_DEEP - 1.0);
                float row = floor((n + 0.5) / WAKE_TILES.x);
                return tex2Dlod(wake, float4((float2(n - row * WAKE_TILES.x, row) + cell) / WAKE_TILES, 0.0, 0.0)).r;
            }

            // the heat of the flow, about 1 in the streaks and 0 between them
            float FlowHeat(float2 across, float behind)
            {
                float2 place = across / (float2(_ReAcross.w, _ReUp.w) + WAKE_OPENING * behind);
                float2 cell = clamp(place * 0.5 + 0.5, 0.5 / WAKE_CELLS, 1.0 - 0.5 / WAKE_CELLS);
                // Follow the same parcel over the four slices of a WakeFlow step.
                float depth = behind / _ReFlow.w * (WAKE_DEEP - 5.0) - 4.0 * _ReLook.z, n = floor(depth), part = depth - n;
                float was = lerp(Slice(_ReWakeBefore, cell, n), Slice(_ReWakeBefore, cell, n + 1.0), part), is_ = lerp(Slice(_ReWakeNow, cell, n + 4.0), Slice(_ReWakeNow, cell, n + 5.0), part);
                return lerp(was, is_, _ReLook.z);
            }

            // light (rgb) and cover (a) a metre
            float4 PlasmaAt(float3 p, Stream s)
            {
                float r = _ReHull.w, size = _ReBox.w, behind = clamp(s.behind, 0.0, _ReFlow.w), torn = smoothstep(0.0, 2.5 * r, behind);
                float3 glow = 0.0; float cover = 0.0;
                if (_ReLook.w > 0.5)
                {
                    // the shock: a thin skin, sharp outside, fading inwards; hot where the air meets it head on
                    float inward = max(-s.shock, 0.0), outward = max(s.shock, 0.0) / r, depth = r * 0.09 + 0.035 * s.past;
                    float edge = exp(-outward / 0.02 - inward / depth - s.past / (0.35 * size + 1.5 * r)) * s.room / depth, power = s.head * s.head * (0.35 + 2.4 * s.lead * s.lead);
                    // The shock weakens beside the hull and behind it, or its rim follows the surface to the end of the box. No sudden end: that left horns.
                    float beside = max(s.gap, 0.0) / r, nose = exp(-0.9 * beside * beside) * (1.0 - smoothstep(0.0, 4.0 * r, behind));
                    float shock = edge * power * nose, rim = edge * 0.3 * s.head * nose;
                    float halo = exp(-outward / 0.35 - inward / depth) * power * nose / r;
                    glow = (_ReHot.rgb + 0.15) * (shock * 0.7) + lerp(_ReHot.rgb, _ReShock.rgb, 0.7) * (rim * 0.9) + _ReShock.rgb * (halo * 0.4);
                    // the air between the shock and the hull is hot too: without it there was a dark gap between the shock and the wake
                    float layer = (1.0 - exp(-inward / (0.12 * r))) * exp(-1.6 * beside * beside - s.past / (0.5 * size + 3.0 * r)) * (1.0 - smoothstep(0.0, 6.0 * r, behind)) * step(0.0, s.gap) * s.room / r;
                    glow += lerp(_ReHot.rgb, _ReWarm.rgb, saturate(s.past / (4.0 * r))) * (0.55 * layer);
                    cover = 0.12 * shock + 0.05 * layer;
                }
                // Beyond the hull only transported heat emits. A permanent
                // shell around the wake read as a second hollow cylinder.
                float side = s.gap / s.sheet;
                float sheet = exp(-side * side) / s.sheet;
                float plume = exp(-max(side, 0.0) * max(side, 0.0) * 0.5) / s.width;
                float veil = lerp(0.12 * sheet, 1.6 * plume, torn) * exp(-behind / (0.40 * _ReFlow.w));
                float heat = 0.0;
                if (torn > 0.0 && veil * r > 1e-4) heat = FlowHeat(p.xy, behind);
                // the flow is born on the outline of the hull; the hot core inside it closes behind the hull and only then breaks up into streaks
                heat = max(heat, 0.62 * exp(-behind / (0.16 * _ReFlow.w)) * smoothstep(0.35, -0.35, side));
                veil *= smoothstep(0.0, 0.1 * r, -s.shock);
                veil *= lerp(0.55 * _ReLook.w * s.head, 2.4 * heat * heat / (0.35 + heat), torn);
                // its outside has cooled first, and thin air glows in the colour of the outside
                float3 tone = lerp(_ReHot.rgb, _ReWarm.rgb, smoothstep(0.0, 0.15 * _ReFlow.w, behind));
                tone = lerp(tone, _ReCool.rgb, saturate(0.8 * smoothstep(0.0, 1.5, side) + 0.35 * _ReLook.y - 0.5 * saturate(heat - 0.5)));
                glow += (tone + _ReStreak.rgb * (0.8 * torn * saturate(1.3 * heat - 0.6) * smoothstep(-0.8, 0.6, side))) * (2.6 * veil);
                // Let the hot core break up before the end of the proxy.
                float fade = 1.0 - smoothstep(0.35, 0.95, behind / _ReFlow.w + 0.08 * (0.5 - saturate(heat)));
                return float4(glow, (cover + 0.18 * veil) * _ReStreak.a) * fade;
            }

            struct FragOut { fixed4 col : SV_Target0; float4 aux : SV_Target1; };

            FragOut frag (v2f i)
            {
                FragOut fo;
                float3 O = _WorldSpaceCameraPos, D = normalize(i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y - O);
                float r = _ReHull.w;
                // the ray in the frame of the picture, and in the box round it all
                float3x3 frame = float3x3(_ReAcross.xyz, _ReUp.xyz, _ReFlow.xyz); float3 o = mul(frame, O - _ReHull.xyz), d = mul(frame, D);
                float2 half_ = float2(_ReAcross.w, _ReUp.w) + WAKE_OPENING * _ReBox.y;
                float3 inv = 1.0 / (abs(d) > 1e-6 ? d : 1e-6), e0 = (float3(-half_, -_ReBox.x) - o) * inv, e1 = (float3(half_, _ReBox.y) - o) * inv, near = min(e0, e1), far = max(e0, e1);
                float at = max(max(near.x, near.y), max(near.z, 0.0)), end = min(min(far.x, far.y), far.z);
                // what stands in front of it hides it
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.scr.xy / i.scr.w);
                if (raw > 0.00001) end = min(end, LinearEyeDepth(raw) / max(dot(D, -UNITY_MATRIX_V[2].xyz), 1e-4));
                clip(end - at);

                float jit = frac(sin(dot(i.pos.xy + _PlumeJitter.zw, float2(12.9898, 78.233))) * 43758.5453);
                float3 light = 0.0; float through = 1.0, distAcc = 0.0, distW = 0.0;
                [loop]
                for (int k = 0; k < STEPS; k++)
                {
                    if (at >= end || through < 0.016) break;
                    Stream s = StreamAt(o + d * at);
                    // in front of the shock there is only its halo, and the wake alone reaches no further than its sheet
                    float empty = _ReLook.w > 0.5 ? s.shock - 1.5 * r : max(s.gap - 2.6 * s.sheet, -s.behind);
                    if (empty > 0.0) { at += max(0.7 * empty, 0.15 * r); continue; }
                    // small steps at the shock and in the sheet, longer ones between them
                    float stride = max(0.40 * s.sheet, 0.30 * abs(s.gap));
                    if (_ReLook.w > 0.5) stride = min(stride, 0.35 * abs(s.shock));
                    stride = min(max(stride, 0.05 * r + 0.006 * s.past) * (0.65 + 0.7 * frac(jit + 0.618 * k)), end - at);      // of uneven length, or the steps show as rings
                    float here = at + stride * (0.25 + 0.5 * jit);
                    float4 gas = _ReLook.x * PlasmaAt(o + d * here, s);
                    float3 dL = through * gas.rgb * stride; float left = through * exp(-gas.a * stride);
                    float w = dot(dL, 0.33) + through - left;
                    distAcc += here * w; distW += w;
                    light += dL; through = left; at += stride;
                }
                clip(distW - 1e-4);
                float3 seen = O + D * (distAcc / distW);
                fo.aux = float4(distAcc, distW, ScreenStep(seen, mul(_PlumeBefore, float4(seen, 1.0)).xyz) * distW);
                fo.col = fixed4(1.0 - exp(-light), 1.0 - through);      // the hot front goes over to white instead of clipping flat
                return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
