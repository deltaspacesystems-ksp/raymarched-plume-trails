// The mist a liquid engine blooms into in thin air (AltitudeMist.cs): a body of revolution around the exhaust axis, marched per ray.
// No glow of its own - it is smoke-like mist, lit by the sun (dark in the planet's shadow), by the planet below and by its engine's flame.
//
// The radius comes from the thrust and the pressures (AltitudeMist.Shape): a cone at the lip angle up to x1, then the boundary pushed on
// by the exhaust against the air until the pressures are equal.
// Inside: a dense column that carries the flame on and thins out as it widens, a veil around it, and a denser skin where the exhaust piles up
// against the air. Across the flight the airflow bends it.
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
            float4 _MistShape;         // r0 (radius of the flame), tan of the lip angle, x0 (flame end), x1 (end of the cone)
            float4 _MistCurve;         // r1 (radius at x1), a, b, a / b: r^2 = r1^2 + 2 a d - b d^2 behind x1
            float4 _MistLook;          // strength, seed, phase of the flow, steps
            float _MistWall;           // 1 = evenly filled; less = thinner inside and a denser, thinner skin
            float _MistIce;            // 0..1: how much of the mist is ice crystals
            float _MistGlow;           // 0..1: how far the mist has opened: a little more sunlit
            float4 _MistSide;          // xyz = across the exhaust, turns with the engine: the streaks turn with it
            float4 _MistBend;          // xyz: the axis is pushed aside by this * x^2; w = the slope of that at the end
            float4 _MistSun;           // rgb = colour of the sunlight at the nozzle
            float4 _MistPlanet;        // rgb = colour of the light the planet throws back (colour * albedo)
            float4x4 _MistBefore;      // from a place of the mist now to where it was a frame ago: it flies with its engine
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
                float x1 = _MistShape.w;
                if (x < x1) return max(_MistCurve.x - (x1 - x) * _MistShape.y, 0.05);
                float d = min(x - x1, _MistCurve.w);
                return sqrt(max(_MistCurve.x * _MistCurve.x + 2.0 * _MistCurve.y * d - _MistCurve.z * d * d, 0.0025));
            }

            // optical depth straight across the middle, before the noise: the same gas round a wider ring (mass says 1 / R; 0.55 so that it is still seen)
            float Column(float R) { return 1.05 * _MistLook.x * pow(min(_MistShape.x / R, 1.0), 0.55); }

            // extinction per metre at x along the (straightened) axis, `across` = the offset from it
            float Density(float x, float3 across, float R)
            {
                float r0 = _MistShape.x, x0 = _MistShape.z, L = _MistFrame.w;
                float r = length(across), q = r / R;
                if (q >= 1.25) return 0.0;
                // STREAKS along the stream lines, in the frame of the engine. The place along the axis is the travel time of the gas (longer streaks
                // further out), and the flow is taken off that: divided by the radius it wound up over the flight and the streaks blurred away.
                float2 disc = float2(dot(across, _MistSide.xyz), dot(across, cross(_MistAxis.xyz, _MistSide.xyz))) / R;
                float along = 1.7 * log2(1.0 + x / (3.0 * _MistCurve.x)) - _MistLook.z;
                float streak = Nz(float3(disc * 3.0, along) + _MistLook.y);
                float fine = Nz(float3(disc * 8.0, along * 1.5) + _MistLook.y + 3.7);
                float n = 0.6 * streak + 0.4 * fine;
                float far = saturate(x / L);

                // the noise eats into the outside, more and more towards the end
                float edge = q + (n - 0.5) * lerp(0.25, 0.9, far);
                float skinWidth = lerp(0.09, 0.3, _MistWall);
                float skin = (edge - 0.86) / skinWidth;
                skin = exp(-skin * skin);
                float veil = lerp(0.35, 1.0, _MistWall) * (1.0 - smoothstep(0.55, 1.05, edge));
                // the column: as wide as the flame, opening slower than the boundary
                float rc = r0 + 0.38 * max(R - r0, 0.0);
                float core = exp(-r * r / (rc * rc)) * 1.6 / (1.0 + x / (3.0 * _MistCurve.x + x0));
                float body = (veil + 0.9 * skin * (1.0 - 0.6 * far) + core) * (1.0 - smoothstep(1.0, 1.25, q));

                // from the nozzle on around the flame, but not over it: the flame is drawn by the game
                float overFlame = (1.0 - smoothstep(0.6 * x0, 1.3 * x0, x)) * (1.0 - smoothstep(0.7 * r0, 1.8 * r0, r));
                float fadeIn = smoothstep(0.0, 0.8 * x0, x) * (1.0 - overFlame);
                float fadeOut = 1.0 - smoothstep(0.15, 1.0, far);
                return Column(R) / (2.0 * R) * body * lerp(1.0, saturate(2.6 * n - 0.55) * 1.35, 0.8) * fadeIn * fadeOut;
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

            // How far a place of the smoke has moved on the screen since the last picture (uv), 'before' = where it was then, against the planet. 9 = it was behind
            // the camera: the temporal resolve (SmokeComposite) then has nothing to look up. _PlumeReprojView: HalfResSmokeRenderer
            float4x4 _PlumeReprojView;
            float2 ScreenStep(float3 now, float3 before)
            {
                float3 a = mul(UNITY_MATRIX_V, float4(now, 1.0)).xyz, b = mul(_PlumeReprojView, mul(UNITY_MATRIX_V, float4(before, 1.0))).xyz;
                if (max(a.z, b.z) > -0.05) return 9.0;
                return (b.xy / -b.z - a.xy / -a.z) * float2(unity_CameraProjection._11, unity_CameraProjection._22) * 0.5;
            }

            struct FragOut { fixed4 col : SV_Target0; float4 aux : SV_Target1; };

            FragOut frag (v2f i)
            {
                FragOut fo; fo.col = 0; fo.aux = 0;
                float3 O = _WorldSpaceCameraPos;
                float3 wpj = i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y;
                float3 D = normalize(wpj - O);
                float3 ax = _MistAxis.xyz;
                float len = _MistFrame.w, rMax = _MistAxis.w;      // rMax has room for the bend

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
                float T = 1.0, distAcc = 0.0, distW = 0.0, sunAcc = 0.0, flameAcc = 0.0;
                float3 sunAcross = _SmokeSunDir.xyz - ax * dot(_SmokeSunDir.xyz, ax);
                float sunSin = max(length(sunAcross), 0.3);
                sunAcross /= max(length(sunAcross), 1e-4);
                float slope = 1.0 + 1.25 * _MistShape.y + _MistBend.w;
                float reach2 = max(_MistFlame.w * _MistFlame.w, 1.0);
                [loop]
                for (int k = 0; k < 192; k++)
                {
                    if (t >= t1 || T < 0.03 || k >= budget) break;
                    float3 p = o + D * t;
                    float x = dot(p, ax);
                    float R = Radius(x);
                    // the skip towards the mist must not land inside it (the radius grows along a slanted ray, by up to the lip's slope, and the axis
                    // bends): a long step with its sample in the dense part is a white dot
                    float ds = max(0.14 * R, (length(p - ax * x - _MistBend.xyz * (x * x)) - 1.25 * R) / slope);
                    ds = max(ds, k < 0.5 * budget ? min(finest, 0.2 * R) : (t1 - t) / max(budget - k, 1.0));      // never coarser than the mist is narrow (a fan's box is huge)
                    ds = min(ds, t1 - t);
                    float ts = t + ds * jit;
                    p = o + D * ts;
                    x = dot(p, ax);
                    R = Radius(x);
                    float3 across = p - ax * x - _MistBend.xyz * (x * x);
                    float sg = Density(x, across, R);
                    t += ds;
                    if (sg <= 0.0) continue;
                    float w = T * (1.0 - exp(-sg * min(ds, 0.5 * R)));      // one sample never stands for more than the mist is wide
                    // SELF-SHADOW: the way out of the round body towards the sun, through its mean density: the far side of a dense mist is darker
                    float toSun = dot(across, sunAcross);
                    float way = (sqrt(max(R * R - dot(across, across) + toSun * toSun, 0.0)) - toSun) / sunSin;
                    sunAcc += w * (0.3 + 0.7 * exp(-Column(R) * max(way, 0.0) / R));
                    float3 df = p - ax * min(x, 0.8 * _MistShape.z);          // the flame lights what is around it, along its whole length
                    float fl = 1.0 / (1.0 + dot(df, df) / reach2);
                    flameAcc += w * fl * fl;
                    distAcc += ts * w; distW += w;
                    T -= w;
                }
                float alpha = 1.0 - T;
                if (alpha <= 0.0) discard;

                float3 mid = O + D * (distAcc / max(distW, 1e-5));
                float mu = saturate(dot(D, _SmokeSunDir.xyz));
                // mist scatters forward: brighter against the sun, ice crystals much more so
                float3 light = _MistSun.rgb * (SunVisible(mid) * (sunAcc / max(distW, 1e-5)) * (0.95 + (0.55 + 1.2 * _MistIce) * mu * mu * mu * mu) * (1.0 + 0.5 * _MistGlow)) + 0.03;
                // PLANETSHINE: the lit planet below, as large as it looks from here; none over the night side
                if (_SmokeBodyCentre.w > 0.0)
                {
                    float3 c = mid - _SmokeBodyCentre.xyz;
                    float dist = max(length(c), _SmokeBodyCentre.w);
                    float sky = _SmokeBodyCentre.w / dist;
                    light += _MistPlanet.rgb * (sky * sky * saturate(dot(c / dist, _SmokeSunDir.xyz) * 0.85 + 0.15));
                }
                light += _MistFlame.rgb * (0.6 * flameAcc / max(distW, 1e-5));
                fo.col = fixed4(lerp(float3(0.90, 0.92, 0.96), float3(0.92, 0.97, 1.05), _MistIce) * light * alpha, alpha);
                fo.aux = float4(distAcc, distW, ScreenStep(mid, mul(_MistBefore, float4(mid, 1.0)).xyz) * distW);
                return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
