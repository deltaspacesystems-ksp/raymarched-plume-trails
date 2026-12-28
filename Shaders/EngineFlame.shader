// THE REAL FLAME of a whole engine cluster as one raymarched volume (EngineFlame.cs, FlameShape.cs).
//   - its shape is a distance field: one jet per engine at the bells, melting into one column
//   - the edge is broken up by the billow noise of the trail, so flame and smoke have the same kind of edges
//   - the light is that of glowing soot: colour and brightness follow from the temperature
//   - in thin air it swells, cools, and what is left is a veil that only the sun lights
// Drawn into the smoke buffer (HalfResSmokeRenderer): premultiplied colour, and (distance, weight, screen motion) for the temporal upscaling.
Shader "RaymarchedPlumeTrails/EngineFlame"
{
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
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

            #define MAX_NOZZLES 9
            sampler3D _RaymarchedPlumeTrailsNoise;   // soft noise, 8 cells a tile
            sampler3D _TrWorleyNoise;                // billows, 3 cells a tile
            sampler2D_float _CameraDepthTexture;
            float4 _PlumeJitter;                     // sub-pixel offset (xy), dither seed (zw)
            float4x4 _PlumeReprojView;
            float4 _SmokeSunDir;                     // toward the sun
            float4 _SmokeBodyCentre;                 // planet centre, radius (0 = none)

            float4 _TfFrame;      // middle of the bell exits (world), drawn length
            float4 _TfAxis;       // exhaust direction, radius of the box
            float4 _TfRight;
            float4 _TfNoz[MAX_NOZZLES];
            int _TfCount;
            float4 _TfWidth;      // cluster radius, final radius, slope at the bells, widening by mixing
            float4 _TfHeat;       // length of the hot part, 0 thick air .. 1 thin air, oxygen, brightness
            float4 _TfNoise;      // size of the big eddies, of the lobes, of the fine lobes (m), seed
            float4 _TfPhase;      // how far each noise has been carried, bell radius
            float4 _TfMisc;       // steps, distance to the ground (0 = none), throttle, day
            float4 _TfMisc2;      // how far the threads have been carried, thrust for the size of the bells (1 = a booster)
            float4x4 _TfBefore;   // a place of the flame now -> where it was a frame ago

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

            float Soft(float3 p) { return tex3Dlod(_RaymarchedPlumeTrailsNoise, float4(p / 8.0, 0.0)).r; }
            float Billow(float3 p) { return tex3Dlod(_TrWorleyNoise, float4(p / 3.0, 0.0)).r; }

            // the radius of the column
            float Column(float x)
            {
                float rc = _TfWidth.x, g = max(_TfWidth.y - rc, 0.01);
                float R = rc + g * (1.0 - exp(-x * _TfWidth.z / g)) + _TfWidth.w * x;
                // it runs out sideways where it hits the ground
                if (_TfMisc.y > 0.0) R += rc * 1.9 * exp(-max(_TfMisc.y - x, 0.0) / (0.5 * rc));
                return R;
            }

            // light of glowing soot, temperature as a share of the hottest (2400 K): Wien's law at red, green and blue
            float3 Glow(float T) { return float3(1.0, 0.52, 0.19) * exp(-float3(9.5, 11.1, 13.0) * (1.0 / max(T, 0.3) - 1.0)); }

            void Field(float x, float2 p, float R, out float3 glow, out float sigma, out float veil)
            {
                glow = 0.0; sigma = 0.0; veil = 0.0;
                float rc = _TfWidth.x, hot = _TfHeat.x, thin = _TfHeat.y, bell = _TfPhase.w;
                float r = length(p), s = x / hot;
                float3 seed = float3(_TfNoise.w, _TfNoise.w * 1.7, _TfNoise.w * 0.6);

                float big = Soft(float3(x * 0.45 / _TfNoise.x - _TfPhase.x, p / _TfNoise.x) + seed);
                float thread = Soft(float3(x * 0.16 / _TfNoise.z - _TfMisc2.x, p / (0.55 * _TfNoise.z)) + seed * 2.1);
                float lobe = Billow(float3(x * 0.62 / _TfNoise.y - _TfPhase.y, p / _TfNoise.y) + seed);
                float fine = Billow(float3(x * 0.62 / _TfNoise.z - _TfPhase.z, p / _TfNoise.z) + seed * 1.3);

                // ---- the shape: distance to the surface, below 0 inside
                float d = r - R;
                float apart = 1.0 - smoothstep(0.5, lerp(3.0, 1.2, thin), x / rc);
                float knots = 0.0;
                if (apart > 0.001)
                {
                    float near = 0.0, best = 1e9, k = 9.0 / rc;
                    float rj = bell * 0.97 + x * (0.05 + _TfWidth.z);
                    for (int i = 0; i < _TfCount; i++)
                    {
                        float di = length(p - _TfNoz[i].xy);
                        best = min(best, di);
                        near += exp(-k * (di - rj));
                    }
                    d = lerp(d, -log(max(near, 1e-20)) / k, apart);
                    // faint shock diamonds inside every jet
                    float u = frac(x / (bell * lerp(2.5, 6.0, thin)));
                    knots = apart * exp(-pow(best / (0.55 * bell), 2.0)) * exp(-pow((u - 0.5) / 0.2, 2.0));
                }
                // the turbulence starts at the bells as ripples and tears the end apart
                float churn = smoothstep(0.0, 0.75, s);
                float lift = (lobe - 0.45) * lerp(0.10, 0.62, churn) + (fine - 0.45) * lerp(0.07, 0.26, churn) + (big - 0.5) * lerp(0.05, 0.95, churn);
                d -= R * lift * lerp(1.0, 0.55, thin);

                // ---- the hot part
                float depth = -d;
                float soft = lerp(R * lerp(0.13, 0.80, thin), bell * 0.22, apart * (1.0 - 0.6 * thin));
                float body = smoothstep(0.0, soft, depth);
                float tear = smoothstep(0.50, 1.12, s);
                body *= lerp(smoothstep(tear * 1.05 - 0.22, tear * 1.05 + 0.06, 0.6 * lobe + 0.4 * big + 0.12), 1.0 - smoothstep(0.1, 1.0, s), thin);
                float open = rc / R;
                if (body > 0.002)
                {
                    float T = 1.0 - lerp(0.24, 0.10, thin) * exp(-depth / (0.18 * R))         // the edge mixes with cold air
                                  - 0.17 * tear                                               // and so does the end
                                  + (0.13 * (fine - 0.5) + 0.12 * (lobe - 0.5) + 0.34 * (thread - 0.5) * (1.0 - 0.75 * churn) * (1.0 - thin)) * (1.0 - 0.6 * thin) + 0.13 * knots
                                  - 0.13 * exp(-x / (0.45 * rc));                             // just out of the bell it does not burn with the air yet
                    T *= pow(open, lerp(0.04, 0.20, thin));                                   // it cools as it swells
                    float dens = body * pow(open, 1.5);
                    // soot glows far more than it hides: with more of it the cooler edge was a brown outline on a day sky
                    sigma = dens * 0.75 / rc;
                    glow = Glow(T) * (dens / rc * 17.0 * _TfHeat.w * lerp(0.75, 1.0, _TfHeat.z));
                }

                // ---- the veil: cooled exhaust that only scatters light. Thin air carries it far, at the ground it is a wisp round the end
                float q = r / R;
                float far = x / _TfFrame.w;
                float streak = Soft(float3(p / R * 3.2, log2(1.0 + x / (2.0 * rc)) * 1.3 - _TfPhase.x) + seed);
                float edge = q - ((lobe - 0.45) * 0.35 + (big - 0.5) * 0.5 * far) * (1.0 - 0.75 * thin);
                float ray = Soft(float3(p / max(r, 0.01) * 2.3, q * 1.5 + 3.0) + seed);
                float across = 0.80 * exp(-3.4 * q * q) + 0.20 * exp(-pow((q - 0.72) / 0.22, 2.0));
                across *= 1.0 - smoothstep(0.70, 1.35, edge);
                float high = across * (0.95 * pow(open, 1.25) + 3.0 * open * open) * (0.55 + 0.45 * streak + 0.45 * (ray - 0.5) * smoothstep(0.2, 0.7, q)) * smoothstep(0.2 * rc, 2.0 * rc, x) * thin;
                float low = (1.0 - thin) * 0.10 * smoothstep(0.45, 1.0, s) * (1.0 - smoothstep(0.7, 1.45, edge)) * saturate(lobe * 2.0 - 0.5);
                veil = (high * 1.5 * lerp(0.35, 1.0, saturate(_TfMisc2.y)) + low) / rc;

                float end = lerp(1.0 - smoothstep(0.80, 1.0, far), pow(saturate(1.0 - far), 1.8), smoothstep(0.0, 0.5, thin));
                if (_TfMisc.y > 0.0) end = 1.0;
                glow *= end; sigma *= end; veil *= end;
            }

            float SunSeen(float3 w)
            {
                if (_SmokeBodyCentre.w <= 0.0) return 1.0;
                float3 c = w - _SmokeBodyCentre.xyz; float b = dot(c, _SmokeSunDir.xyz);
                if (b >= 0.0) return 1.0;
                return saturate((sqrt(max(dot(c, c) - b * b, 0.0)) - _SmokeBodyCentre.w) / 8000.0 + 0.5);
            }

            float2 ScreenStep(float3 now, float3 before)
            {
                float3 a = mul(UNITY_MATRIX_V, float4(now, 1.0)).xyz, b = mul(_PlumeReprojView, mul(UNITY_MATRIX_V, float4(before, 1.0))).xyz;
                if (max(a.z, b.z) > -0.05) return 9.0;
                return (b.xy / -b.z - a.xy / -a.z) * float2(unity_CameraProjection._11, unity_CameraProjection._22) * 0.5;
            }

            struct FragOut { float4 col : SV_Target0; float4 aux : SV_Target1; };

            FragOut frag (v2f i)
            {
                FragOut fo; fo.col = 0.0; fo.aux = 0.0;
                float3 O = _WorldSpaceCameraPos;
                float3 D = normalize(i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y - O);
                float3 ax = _TfAxis.xyz, rt = _TfRight.xyz, sd = cross(ax, rt), rel = O - _TfFrame.xyz;
                float3 o = float3(dot(rel, ax), dot(rel, rt), dot(rel, sd)), d = float3(dot(D, ax), dot(D, rt), dot(D, sd));
                float len = _TfFrame.w, rMax = _TfAxis.w, rc = _TfWidth.x;

                float a = dot(d.yz, d.yz), b = dot(o.yz, d.yz), c = dot(o.yz, o.yz) - rMax * rMax, t0 = 0.0, t1 = 1e9;
                if (a > 1e-8)
                {
                    float disc = b * b - a * c;
                    if (disc < 0.0) discard;
                    float q = sqrt(disc); t0 = (-b - q) / a; t1 = (-b + q) / a;
                }
                else if (c > 0.0) discard;
                if (abs(d.x) > 1e-6)
                {
                    float ta = -o.x / d.x, tb = (len - o.x) / d.x;
                    t0 = max(t0, min(ta, tb)); t1 = min(t1, max(ta, tb));
                }
                else if (o.x < 0.0 || o.x > len) discard;
                t0 = max(t0, 0.0);
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.scr.xy / i.scr.w);
                if (raw > 0.00001) t1 = min(t1, LinearEyeDepth(raw) / max(dot(D, -UNITY_MATRIX_V[2].xyz), 1e-4));
                if (t1 <= t0) discard;

                float jit = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))) + 0.61803399 * _PlumeJitter.z + 0.75487767 * _PlumeJitter.w);
                float T = 1.0, distAcc = 0.0, distW = 0.0, seen = 0.0, tt = t0, budget = _TfMisc.x, slope = 1.0 + _TfWidth.z;
                float3 L = 0.0;
                [loop]
                for (int k = 0; k < 220; k++)
                {
                    if (tt >= t1 || T < 0.015) break;
                    float3 p = o + d * tt;
                    float R = Column(max(p.x, 0.0));
                    float gap = length(p.yz) - R * 1.42;
                    if (gap > 0.0) { tt += max(gap / slope, 0.12 * R); continue; }      // straight to the flame
                    float ds = max(0.13 * R, (t1 - tt) / max(budget - k, 10.0));
                    ds = min(ds, 0.5 * R);
                    float at = tt + ds * jit;
                    float3 q = o + d * at;
                    float3 glow; float sigma, veil;
                    Field(max(q.x, 0.0), q.yz, Column(max(q.x, 0.0)), glow, sigma, veil);
                    float through = exp(-(sigma + veil) * ds);
                    // light made along the step and dimmed inside it
                    float share = (1.0 - through) / max((sigma + veil) * ds, 1e-4);
                    float3 dL = T * glow * ds * share;
                    float cover = T * (1.0 - through), lit = cover * veil / max(sigma + veil, 1e-6);
                    seen += lit; L += dL;
                    float w = cover + dot(dL, 0.33);
                    distAcc += at * w; distW += w;
                    T *= through;
                    tt += ds;
                }

                float3 mid = O + D * (distAcc / max(distW, 1e-5));
                // the veil in the light of the sun, brighter looking toward it, and in that of the flame above it
                float mu = saturate(dot(D, _SmokeSunDir.xyz)), sun = SunSeen(mid) * _TfMisc.w;
                float along = saturate(dot(mid - _TfFrame.xyz, ax) / max(6.0 * rc, 0.1));
                float3 veilLight = float3(0.88, 0.92, 1.0) * (sun * (1.0 + 1.3 * mu * mu * mu * mu)) + float3(1.0, 0.55, 0.28) * (0.55 * _TfMisc.z * exp(-2.2 * along)) + 0.015;

                // THE GLOW of the air round the flame: from how close the ray passes to the hot part
                float tn = a > 1e-8 ? clamp(-b / a, t0, t1) : t0;
                float3 pn = o + d * tn;
                float miss = length(pn.yz), sn = pn.x / _TfHeat.x;
                float rim = saturate(1.0 - miss / rMax);
                float halo = exp(-miss / (0.8 * rc)) * rim * rim * smoothstep(0.0, 0.16, sn) * (1.0 - smoothstep(0.45, 1.2, sn)) * (1.0 - 0.85 * _TfHeat.y);
                L += float3(1.0, 0.44, 0.15) * (halo * 0.42 * _TfHeat.w * T);

                // film: every channel fills up by itself, which is what makes hot orange light white; then to the gamma the game works in
                float3 flame = pow(saturate(1.0 - exp(-L)), 1.0 / 1.7);
                float3 col = flame + (1.0 - flame) * veilLight * seen;
                // bright light covers what is behind it instead of adding to it (added to a day sky it bleached)
                float peak = max(flame.r, max(flame.g, flame.b));
                float alpha = 1.0 - T * (1.0 - 0.92 * peak);
                fo.col = float4(col, alpha);
                float weight = max(distW, 0.0);
                fo.aux = float4(distAcc, weight, ScreenStep(mid, mul(_TfBefore, float4(mid, 1.0)).xyz) * weight);
                return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
