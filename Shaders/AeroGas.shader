// THE GLOW OF THE AIR THAT AeroFlow.compute WORKS OUT
Shader "RaymarchedPlumeTrails/AeroGas"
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
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            #define STEPS 160
            sampler2D_float _CameraDepthTexture;
            Texture3D _AeroShow; SamplerState sampler_AeroShow;
            float4 _PlumeJitter;
            float4 _AeroAt, _AeroSide, _AeroOver, _AeroAlong;   // corner of the grid (world), its axes; w: metres a cell, half..
            float4 _AeroSize;                                    // cells, even cells along
            float4 _AeroMore;                                    // growth of the cells behind, length (m), brightness, the end of the vessel (m)
            float4 _ReHot, _ReWarm, _ReCool, _ReStreak;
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

            float ToCell(float z) { float h = _AeroAt.w, e = _AeroSize.w * h; return z <= e ? z / h : _AeroSize.w + log(1.0 + (z - e) * (_AeroMore.x - 1.0) / h) / log(_AeroMore.x); }

            // light (rgb) and cover (a) a metre, as many radii of the vessel as _AeroSide.w
            float4 GasAt(float3 p, float back, out float heat)
            {
                float4 g = _AeroShow.SampleLevel(sampler_AeroShow, float3(p.xy / _AeroAt.w, ToCell(p.z)) / _AeroSize.xyz, 0.0); heat = g.x;
                // further back only the hottest streams still glow: the end comes apart into tongues
                float cold = 0.16 + 0.40 * back * back; if (g.x < cold) return 0.0;
                float t = saturate((g.x - cold) / (1.0 - cold)), glow = 3.4 * t * t * pow(max(g.y, 1e-4), 0.62) * lerp(1.0, 0.25 + 2.6 * g.z * g.z, smoothstep(-1.0, 9.0, (p.z - _AeroMore.w) / _AeroSide.w));   // streaks only behind the vessel: beside it they looked painted on the hull
                float3 tone = lerp(_ReCool.rgb, _ReWarm.rgb, smoothstep(0.02, 0.25, t)); tone = lerp(tone, _ReHot.rgb, smoothstep(0.25, 0.75, t)); tone += _ReStreak.rgb * (0.4 * saturate(g.z - 0.6) * t);
                return float4(tone * glow * 1.3, 0.10 * glow * _ReStreak.a) / _AeroSide.w;
            }

            struct FragOut { fixed4 col : SV_Target0; float4 aux : SV_Target1; };
            FragOut frag (v2f i)
            {
                FragOut fo; float3 O = _WorldSpaceCameraPos, D = normalize(i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y - O);
                float3x3 frame = float3x3(_AeroSide.xyz, _AeroOver.xyz, _AeroAlong.xyz); float3 o = mul(frame, O - _AeroAt.xyz), d = mul(frame, D), size = float3(_AeroSize.xy * _AeroAt.w, _AeroMore.y);
                float3 inv = 1.0 / (abs(d) > 1e-6 ? d : 1e-6), e0 = -o * inv, e1 = (size - o) * inv, near = min(e0, e1), far = max(e0, e1);
                float at = max(max(near.x, near.y), max(near.z, 0.0)), end = min(min(far.x, far.y), far.z);
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.scr.xy / i.scr.w);
                bool solid = false; if (raw > 0.00001) { float wall = LinearEyeDepth(raw) / max(dot(D, -UNITY_MATRIX_V[2].xyz), 1e-4); solid = wall < end; end = min(end, wall); }
                clip(end - at);
                float jit = frac(sin(dot(i.pos.xy + _PlumeJitter.zw, float2(12.9898, 78.233))) * 43758.5453);
                float3 light = 0.0; float through = 1.0, distAcc = 0.0, distW = 0.0, h = _AeroAt.w; at += jit * h;
                [loop] for (int k = 0; k < STEPS; k++)
                {
                    if (at >= end || through < 0.016) break;
                    float3 p = o + d * at; float heat, back = saturate((p.z - _AeroSize.w * h) / (size.z - _AeroSize.w * h)); float4 gas = _AeroMore.z * GasAt(p, back, heat);
                    // the thin glow between the eye and the hull made the hull look like glass
                    if (solid) gas *= lerp(0.3, 1.0, heat * heat);
                    // cold air: the shock is at least a few cells away or not here at all
                    float cell = h * (1.0 + max(p.z - _AeroSize.w * h, 0.0) * (_AeroMore.x - 1.0) / h), stride = min((heat < 0.1 ? 2.2 : 1.1) * lerp(h, cell, 0.6), end - at);
                    gas *= exp(-2.6 * back) * smoothstep(0.0, 0.5, 1.0 - back); float2 rim = min(p.xy, size.xy - p.xy) / h; gas *= saturate(min(rim.x, rim.y) / 6.0);
                    float3 dL = through * gas.rgb * stride; float left = through * exp(-gas.a * stride), w = dot(dL, 0.33) + through - left;
                    distAcc += at * w; distW += w; light += dL; through = left; at += stride;
                }
                clip(distW - 1e-4); float3 seen = O + D * (distAcc / distW);
                fo.aux = float4(distAcc, distW, ScreenStep(seen, mul(_PlumeBefore, float4(seen, 1.0)).xyz) * distW);
                fo.col = fixed4(1.0 - exp(-light), 1.0 - through); return fo;
            }
            ENDCG
        }
    }
    FallBack Off
}
