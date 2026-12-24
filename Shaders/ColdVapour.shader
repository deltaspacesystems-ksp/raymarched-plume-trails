// THE WHITE VAPOUR OF COLD PROPELLANT AND THE DUST UNDER ENGINES (ColdVapour.cs): single soft puffs, each a stretched ball with its own noise that travels and widens with it, a few samples of
// it per ray. Not the shader of the trail: thin mist never stops a ray, so marching it cost ten times as much as a launch (measured: 50-110 ms a frame).
Shader "RaymarchedPlumeTrails/ColdVapour"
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
            Cull Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            #define PUFFS 512              // ColdVapour.Most
            sampler3D _RaymarchedPlumeTrailsNoise;
            float _NoiseTilePeriod;
            sampler2D_float _CameraDepthTexture;
            float4 _PlumeJitter;           // temporal upscaling: sub-pixel offset (xy) and dither seed (zw)
            float4 _SmokeSunDir;           // towards the sun (world)
            float4 _PuffAt[PUFFS];         // centre (world), radius
            float4 _PuffAlong[PUFFS];      // half of the way it is stretched over (world), optical depth through its middle
            float4 _PuffSeed[PUFFS];       // place in the noise (xyz), how far it is torn up 0..1
            float4 _PuffTint[PUFFS];       // rgb: its own colour (white vapour, dust of the ground)
            float4 _VapourSun, _VapourSky; // rgb: light of the sun, light of the sky
            float4 _VapourLamp[4], _VapourLampCol[4];      // the flames of the engines (EngineLights): place and range, colour * intensity

            struct appdata { float3 vertex : POSITION; };          // corner of the square (-1..1), number of the puff
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float4 scr : TEXCOORD1; nointerpolation float id : TEXCOORD2; nointerpolation float3 lamps : TEXCOORD3; };

            v2f vert (appdata v)
            {
                v2f o;
                int id = (int)(v.vertex.z + 0.5);
                float3 c = _PuffAt[id].xyz, along = _PuffAlong[id].xyz;
                // a square across the line of sight: along the puff as seen from here, and across it
                float3 look = c - _WorldSpaceCameraPos; float dist = max(length(look), 1e-3); look /= dist;
                float3 side = along - look * dot(along, look); float seen = length(side);
                float3 right = seen > 1e-3 ? side / seen : normalize(cross(look, abs(look.y) > 0.9 ? float3(1, 0, 0) : float3(0, 1, 0)));
                float3 upward = cross(look, right);
                // seen from near, a ball covers more than its own width; from inside, the whole view
                float r = _PuffAt[id].w, reach = r + length(along);
                float grow = dist > 1.05 * reach ? dist / sqrt(dist * dist - reach * reach) : 4.0;
                float3 at = dist > 1.05 * reach ? c : _WorldSpaceCameraPos + look * max(r, 2.0 * _ProjectionParams.y);
                float2 size = dist > 1.05 * reach ? float2(r + seen, r) * grow : float2(4.0, 4.0) * max(r, 2.0 * _ProjectionParams.y);
                o.wpos = at + right * (v.vertex.x * size.x) + upward * (v.vertex.y * size.y);
                o.pos = mul(UNITY_MATRIX_VP, float4(o.wpos, 1.0));
                o.scr = ComputeScreenPos(o.pos);
                o.id = id;
                o.lamps = 0.0;
                [unroll]
                for (int l = 0; l < 4; l++)
                {
                    float3 to = c - _VapourLamp[l].xyz; float d2 = dot(to, to), x2 = d2 / max(_VapourLamp[l].w * _VapourLamp[l].w, 1.0);
                    o.lamps += _VapourLampCol[l].rgb * (saturate((1.0 - x2) * 5.0) / (1.0 + 0.01 * d2));
                }
                o.lamps *= 0.6; o.lamps *= 2.6 / (2.6 + max(o.lamps.r, max(o.lamps.g, o.lamps.b))); o.lamps = 1.5 * (1.0 - exp(-o.lamps));      // as the trail does it
                return o;
            }

            // the second mip: samples scattered over the finest one (16 MB) miss the cache of the card, and took most of the time
            float Nz(float3 p) { return tex3Dlod(_RaymarchedPlumeTrailsNoise, float4(p / _NoiseTilePeriod, 1.0)).r; }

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
                FragOut fo;
                int id = (int)(i.id + 0.5);
                float r = _PuffAt[id].w, len = length(_PuffAlong[id].xyz);
                float3 axis = len > 1e-3 ? _PuffAlong[id].xyz / len : float3(0, 1, 0);
                float squeeze = r / (r + len) - 1.0;
                float3 O = _WorldSpaceCameraPos;
                float3 D = normalize(i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y - O);
                // in the frame of the puff it is a ball of radius 1
                float3 o = O - _PuffAt[id].xyz, d = D;
                o = (o + axis * (dot(o, axis) * squeeze)) / r; d = (d + axis * (dot(d, axis) * squeeze)) / r;
                float dd = dot(d, d), near = -dot(o, d) / dd, miss = 1.0 - dot(o + d * near, o + d * near);
                clip(miss);
                float halfWay = sqrt(max(miss, 0.0) / dd), t0 = max(near - halfWay, 0.0), t1 = near + halfWay;
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.scr.xy / i.scr.w);
                if (raw > 0.00001) t1 = min(t1, LinearEyeDepth(raw) / max(dot(D, -UNITY_MATRIX_V[2].xyz), 1e-4));
                clip(t1 - t0);
                // the most this ray can meet, without the noise: the wide thin edges and the last seconds of a puff are most of its pixels and show nothing
                clip(_PuffAlong[id].w * miss * miss * (t1 - t0) / (1.07 * r) - 0.006);

                const int N = 5;
                float jit = frac(sin(dot(i.pos.xy + _PlumeJitter.zw + id * 7.3, float2(12.9898, 78.233))) * 43758.5453);
                float ds = (t1 - t0) / N, depth = 0.0, sunny = 0.0;
                float3 sun = _SmokeSunDir.xyz, toSun = sun + axis * (dot(sun, axis) * squeeze);
                toSun /= max(length(toSun), 1e-3);
                float old = _PuffSeed[id].w, thick = _PuffAlong[id].w;
                // The fine noise once for the whole ray, where it passes the middle: along the ray it would only average out. The coarse one bends it, so it is drawn out
                // into threads and curls instead of grains.
                float3 mid = o + d * max(near, 0.0);
                float bend = Nz(mid * 0.8 + _PuffSeed[id].zxy) - 0.5;
                float fine = 0.26 * Nz(mid * 3.1 + _PuffSeed[id].yzx + 0.9 * bend) + 0.18 * Nz(mid * 7.3 + _PuffSeed[id].zxy - 1.4 * bend);
                [unroll]
                for (int k = 0; k < N; k++)
                {
                    float3 q = o + d * (t0 + ds * (k + jit));
                    float ball = saturate(1.0 - dot(q, q)); ball *= ball;
                    float n = 0.56 * Nz(q * 1.4 + _PuffSeed[id].xyz + 0.5 * bend) + fine;
                    // the noise eats the thin outside first, and more of it the older the puff is
                    float body = ball * saturate((ball + 5.0 * (n - 0.5) + 0.25 - 0.9 * old) * 1.8);
                    // its own shadow: how much of it lies between here and the sun, by one look half a radius that way
                    float3 lit = q + 0.5 * toSun;
                    float cover = saturate(1.0 - dot(lit, lit)); cover *= saturate((cover + 5.0 * (0.56 * Nz(lit * 1.4 + _PuffSeed[id].xyz + 0.5 * bend) + fine - 0.5) + 0.25 - 0.9 * old) * 1.8);
                    depth += body; sunny += body * (0.42 + 0.72 * exp(-0.9 * thick * cover));
                }
                clip(depth - 1e-4);
                sunny /= depth;
                // 1.07: the way through the middle of the profile (1 - q^2)^2, in radii
                float alpha = 1.0 - exp(-thick * depth * ds / (1.07 * r));
                float mu = saturate(dot(D, sun));
                float3 light = _VapourSun.rgb * (sunny * (0.85 + 0.6 * mu * mu * mu * mu * (1.0 - 0.8 * alpha))) + _VapourSky.rgb + i.lamps;
                fo.col = fixed4(_PuffTint[id].rgb * light * alpha, alpha);
                float away = near > 0.0 ? near : t0;
                fo.aux = float4(away, 1.0, ScreenStep(O + D * away, O + D * away)) * alpha;
                return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
