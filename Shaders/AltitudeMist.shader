// The mist a liquid engine blooms into in thin air (AltitudeMist.cs): a body of revolution around the exhaust axis, marched per ray.
// No glow of its own - it is smoke-like mist, lit by the sun (dark in the planet's shadow), by the planet below and by its engine's flame.
//
//   radius      flame           flare              tail
//     rb |                       ______________-------------
//        |                     /
//        |                   /
//     r0 |_______________ _/
//        0               x0              x0 + lb                       L
Shader "RaymarchedPlumeTrails/AltitudeMist"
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

            sampler3D _RaymarchedPlumeTrailsNoise;
            float _NoiseTilePeriod;
            sampler2D_float _CameraDepthTexture;

            float4 _PlumeJitter;       // temporal upscaling: sub-pixel offset (xy) and dither seed (zw)
            float4 _SmokeSunDir;       // towards the sun (world)
            float4 _SmokeBodyCentre;   // planet centre (world), w = radius (0 = no planet shadow)
            float4 _MistFrame;         // xyz = nozzle (world), w = length L
            float4 _MistAxis;          // xyz = exhaust direction, w = bounding radius
            float4 _MistShape;         // r0 (radius at the flame end), rb (bloom radius), x0 (flame end), lb (flare length)
            float4 _MistLook;          // strength, seed, time, steps
            float _MistWall;           // thickness of the skin as a share of the radius; 1 = filled, less = hollow inside
            float _MistIce;            // 0..1: how much of the mist is ice crystals
            float _MistSlope;          // how fast the radius still grows behind the flare (m per m)
            float _MistGlow;           // 0..1: more sunlight (the upper-atmosphere fan)
            float4 _MistSun;           // rgb = colour of the sunlight at the nozzle
            float4 _MistPlanet;        // rgb = colour of the light the planet throws back (colour * albedo)
            float4 _MistFlame;         // rgb = colour * strength of the flame's light, w = its reach (m)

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

            float Nz(float3 p) { return tex3Dlod(_RaymarchedPlumeTrailsNoise, float4(p / _NoiseTilePeriod, 0.0)).r; }

            float Radius(float x)
            {
                float r0 = _MistShape.x, rb = _MistShape.y, x0 = _MistShape.z, lb = _MistShape.w;
                float t = saturate((x - x0) / lb), d = max(0.0, x - x0 - 0.4 * lb);
                return lerp(r0, rb, t * t * (3.0 - 2.0 * t)) + _MistSlope * d * d / (d + 0.4 * lb + 1e-3);      // eased in: no crease where the cone starts
            }

            // extinction per metre at x along the axis, (y, z) across it
            float Density(float x, float3 across)
            {
                float r0 = _MistShape.x, x0 = _MistShape.z, lb = _MistShape.w, L = _MistFrame.w;
                float R = Radius(x);
                float q = length(across) / R;
                if (q >= 1.25) return 0.0;
                // fibres drawn out along the flow, carried downstream
                // (across is perpendicular to the axis, so the sum is a 3D place whichever way the rocket points)
                float3 n = across * (2.2 / R) + _MistAxis.xyz * ((x - _MistLook.z) / (2.5 * R + 3.0)) + _MistLook.y;
                float fibre = Nz(n * 2.0);
                // the lumps only move the edge and the inside of a skin: well inside a filled mist the second lookup would change nothing
                float lumps = _MistWall < 1.0 || q > 0.38 ? Nz(n * 5.3 + 7.7) : 0.5;
                // a thin skin has a sharper outside and smaller lumps, or the noise would tear it apart
                float edge = q + 0.45 * lerp(0.4, 1.0, _MistWall) * (lumps - 0.5);
                float body = (1.0 - smoothstep(lerp(0.9, 0.6, _MistWall), lerp(1.05, 1.1, _MistWall), edge))
                             * (0.7 + 0.5 * saturate(q * q));                                              // a little denser towards the skin of the bloom
                // HOLLOW: nothing inside the skin; what is left is denser, so that a thin skin does not fade away
                float inner = 1.0 - _MistWall;
                if (inner > 0.001)
                {
                    float soft = min(0.08, inner);
                    body *= smoothstep(inner - soft, inner + soft, edge) / max(1.0 - inner * inner, 0.2);
                }
                float fadeIn = smoothstep(0.6 * x0, x0 + 0.15 * lb, x);                                   // out of the end of the flame
                float fadeOut = 1.0 - smoothstep(0.45 * L, L, x);
                float depth = 2.4 * sqrt(r0 / R);                                                        // optical depth across: thins as it spreads
                return _MistLook.x * depth / (2.0 * R) * body * saturate(0.25 + 1.5 * fibre) * fadeIn * fadeOut;
            }

            // 1 = the sun reaches p, 0 = the planet is in the way
            float SunVisible(float3 p)
            {
                if (_SmokeBodyCentre.w <= 0.0) return 1.0;
                float3 c = p - _SmokeBodyCentre.xyz;
                float b = dot(c, _SmokeSunDir.xyz);
                if (b >= 0.0) return 1.0;
                float miss = sqrt(max(dot(c, c) - b * b, 0.0)) - _SmokeBodyCentre.w;
                return saturate(miss / 8000.0 + 0.5);
            }

            struct FragOut { fixed4 col : SV_Target0; float4 aux : SV_Target1; };

            FragOut frag (v2f i)
            {
                FragOut fo; fo.col = 0; fo.aux = 0;
                float3 O = _WorldSpaceCameraPos;
                float3 wpj = i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y;
                float3 D = normalize(wpj - O);
                float3 ax = _MistAxis.xyz;
                float len = _MistFrame.w, rMax = _MistAxis.w;

                // ray against the bounding cylinder around the axis
                float3 o = O - _MistFrame.xyz;
                float ox = dot(o, ax), dx = dot(D, ax);
                float3 oc = o - ax * ox, dc = D - ax * dx;
                float a = dot(dc, dc), b = dot(oc, dc), c = dot(oc, oc) - rMax * rMax;
                float t0 = 0.0, t1 = 1e9;
                if (a > 1e-8)
                {
                    float disc = b * b - a * c;
                    if (disc < 0.0) discard;
                    float s = sqrt(disc);
                    t0 = (-b - s) / a; t1 = (-b + s) / a;
                }
                else if (c > 0.0) discard;
                if (abs(dx) > 1e-6)
                {
                    float ta = -ox / dx, tb = (len - ox) / dx;
                    t0 = max(t0, min(ta, tb)); t1 = min(t1, max(ta, tb));
                }
                else if (ox < 0.0 || ox > len) discard;
                t0 = max(t0, 0.0);

                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.scr.xy / i.scr.w);
                if (raw > 0.00001) t1 = min(t1, LinearEyeDepth(raw) / max(dot(D, -UNITY_MATRIX_V[2].xyz), 1e-4));
                if (t1 <= t0) discard;

                // SHORT STEPS where the mist is narrow (at the flame) or its skin thin, long ones outside it. Equal steps over the whole box were
                // wider than the mist at the nozzle and showed as grain. Past half of the budget the steps stretch so that the ray still ends.
                float budget = clamp(2.0 * _MistLook.w, 40.0, 192.0);
                float jit = frac(sin(dot(i.pos.xy + _PlumeJitter.zw, float2(12.9898, 78.233))) * 43758.5453);
                float t = t0, finest = (t1 - t0) / (3.0 * budget);
                float T = 1.0, distAcc = 0.0, distW = 0.0;
                [loop]
                for (int k = 0; k < 192; k++)
                {
                    if (t >= t1 || T < 0.03 || k >= budget) break;
                    float3 p = o + D * t;
                    float x = dot(p, ax);
                    float R = Radius(x);
                    float ds = max(0.22 * max(_MistWall, 0.3) * R, 0.7 * (length(p - ax * x) - 1.25 * R));
                    ds = max(ds, k < 0.5 * budget ? min(finest, 0.2 * R) : (t1 - t) / max(budget - k, 1.0));      // never coarser than the mist is narrow (a fan's box is huge)
                    ds = min(ds, t1 - t);
                    float ts = t + ds * jit;
                    p = o + D * ts;
                    x = dot(p, ax);
                    float sg = Density(x, p - ax * x);
                    float w = T * (1.0 - exp(-sg * ds));
                    distAcc += ts * w; distW += w;
                    T -= w;
                    t += ds;
                }
                float alpha = 1.0 - T;
                if (alpha <= 0.0) discard;

                float3 mid = O + D * (distAcc / max(distW, 1e-5));
                float mu = saturate(dot(D, _SmokeSunDir.xyz));
                // mist scatters forward: brighter against the sun, ice crystals much more so
                float3 light = _MistSun.rgb * (SunVisible(mid) * (0.62 + (0.55 + 1.2 * _MistIce) * mu * mu * mu * mu) * (1.0 + _MistGlow)) + 0.03;
                // PLANETSHINE: the lit planet below, as large as it looks from here; none over the night side
                if (_SmokeBodyCentre.w > 0.0)
                {
                    float3 c = mid - _SmokeBodyCentre.xyz;
                    float dist = max(length(c), _SmokeBodyCentre.w);
                    float sky = _SmokeBodyCentre.w / dist;
                    light += _MistPlanet.rgb * (sky * sky * saturate(dot(c / dist, _SmokeSunDir.xyz) * 0.85 + 0.15));
                }
                // THE FLAME: its light comes from the middle of the flame and dies with the distance
                float3 df = mid - (_MistFrame.xyz + ax * (0.5 * _MistShape.z));
                float fl = 1.0 / (1.0 + dot(df, df) / max(_MistFlame.w * _MistFlame.w, 1.0));
                light += _MistFlame.rgb * (fl * fl);
                fo.col = fixed4(lerp(float3(0.90, 0.92, 0.96), float3(0.92, 0.97, 1.05), _MistIce) * light * alpha, alpha);
                fo.aux = float4(distAcc, distW, 0.0, 0.0);
                return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
