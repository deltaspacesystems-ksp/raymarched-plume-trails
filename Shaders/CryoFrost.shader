// RIME ON A TANK OF COLD PROPELLANT, laid over the part's own meshes (a second renderer with the same mesh, CryoTank.cs). It reaches as high as the propellant does:
// the metal above it is warm. Everything is worked out in metres of the part's own frame, so it is the same grain on every mesh and does not swim when the world moves.
Shader "RaymarchedPlumeTrails/CryoFrost"
{
    SubShader
    {
        Tags { "Queue" = "Geometry+450" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Offset 0, -4                   // no slope factor: from afar it would come through the heat shield, whose tiles stand 3 cm off the hull
        CGPROGRAM
        // a decal: lit like the hull (sun, sky, shadows, lamps) and blended over it, in the forward and in the deferred path
        #pragma surface surf Lambert vertex:vert decal:blend
        #pragma target 3.0

        float4x4 _MeshToPart;          // of this renderer
        float4 _FrostTank[4];          // bottom, top of the rime (m along the axis of the part), its thickness 0..1, radius of the tank (m)
        int _FrostTanks;
        float _FrostSeed;

        struct Input { float3 part; };
        void vert(inout appdata_full v, out Input o) { UNITY_INITIALIZE_OUTPUT(Input, o); o.part = mul(_MeshToPart, float4(v.vertex.xyz, 1.0)).xyz; }

        float Hash(float3 p) { p = frac(p * float3(0.1031, 0.1030, 0.0973)); p += dot(p, p.yxz + 33.33); return frac((p.x + p.y) * p.z); }
        float Noise(float3 p)
        {
            float3 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x), lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                        lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x), lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            float3 p = IN.part, q = p + _FrostSeed;
            // patches, streaks where it slid down the wall, and the grain (gone before it is finer than a pixel)
            float pixel = length(fwidth(p));
            float patches = 0.6 * Noise(q * 0.9) + 0.4 * Noise(q * 2.3);
            float streaks = Noise(q * float3(5.0, 0.35, 5.0));
            float grain = lerp(Noise(q * 28.0), 0.5, saturate(pixel * 14.0));
            float gnaw = 0.45 * patches + 0.3 * streaks + 0.25 * lerp(Noise(q * 7.0), 0.5, saturate(pixel * 3.5));
            float cover = 0.0;
            for (int i = 0; i < _FrostTanks; i++)
            {
                float4 tank = _FrostTank[i];
                // the last metre under the surface of the propellant is thinner and ragged, and so is the lower rim
                float edge = min(1.0, 0.25 * (tank.y - tank.x));
                float inside = saturate((tank.y - p.y) / max(edge, 0.05)) * saturate((p.y - tank.x) / max(0.4 * edge, 0.05));
                float thick = tank.z * inside;
                cover = max(cover, saturate((1.45 * thick - gnaw) / 0.42));
            }
            clip(cover - 0.004);
            o.Albedo = float3(0.80, 0.85, 0.90) * (0.80 + 0.14 * grain + 0.10 * patches);
            o.Alpha = cover * (0.80 + 0.16 * grain);
        }
        ENDCG
    }
}
