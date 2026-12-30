// THE TRAIL AS A LIST OF CAPSULES (the new core of the smoke trail, drawn into the mod's reduced-resolution smoke buffer like PadFluid).
//
// Data: segments (capsules, two end points with their radii, the fade of their life and the density), in the frame of the trail (fixed to the body, so the
// floating origin and the rotation of the planet do not touch it). Three levels of bounds (blocks of 8 chunks of 8 segments) are tested by the ray, so a sample
// reads only the capsules that are near it.
//
// Look (own implementation of well known ideas: the horizon zero dawn erosion, Wrenninge's multiple scattering, the dark edge of the Nubis clouds):
//   - the profile of a capsule p = 1 - d / r is the LOW detail shape; a noise sample erodes it: density = clamp((n * depth + 1 - depth - (1 - p)) / (1 - sharp))
//     so the core is solid, the rim is ragged and the structure is never lost
//   - the scale of the noise is tied to the radius (the lobes of a wide plume are wide) and blended between two neighbouring octaves (no popping)
//   - the density falls as 1 / radius (the column of smoke is the same at any size, a plume thins out by its fade, not by being a different kind of smoke)
//   - light: beer toward the sun, a forward lobe for the direct light, a multiple scattering term with two wide lobes that is darker at the rim (dark edge),
//     the sky ambient occluded by the depth of the smoke itself
Shader "RaymarchedPlumeTrails/TrailCapsules"
{
    SubShader
    {
        // ======================================================================================================================================================
        // THE CLOUD SHADOW FROM EVE (shared by the passes): EVE's volumetric clouds keep a LIGHT VOLUME around the camera and set it as GLOBAL shader values
        // every frame (EVE release-5, LightVolume.cs): directLightVolume (direct part: z in [0, 0.5), the ambient part above), worldToParaboloid (world -> the
        // frame of the volume, z up), innerLightVolumeRadius / outerLightVolumeRadius (the cloud shell, from the planet centre), lightVolumeZClamp.
        // Read from a dump of the real texture (Kerbin, 224x224x32 direct slices): the texel holds the AMOUNT OF CLOUD BETWEEN THE POINT AND THE SUN (an optical
        // depth: ~0.006 in clear air, 0.1-0.4 under the clouds, 0 above them; the pattern of a lower slice is the one above moved away from the sun by the sun's
        // angle) - so sampling at the smoke point itself gives its cloud shadow, sun angle included. Mapping (checked: the slices line up in world space):
        // uv = d.xy / (1 + d.z) for the direction d from the volume's origin (it sits at the cloud base, the disc reaches to the horizon), slice = altitude
        // fraction in the shell, w = fraction * 0.5 clamped to lightVolumeZClamp. _TrEveMap still flips the axes (developer check; 0 = the found mapping).
        // ======================================================================================================================================================
        CGINCLUDE
        // The capsule payload _TrSeg: TR_SEG_STRIDE float4 per segment (the C# side: TrailGpuGeometry), read as
        //   + 0  A      xyz = the first end, w = its radius
        //   + 1  B      xyz = the second end, w = its radius
        //   + 2  M      (fade at A, fade at B, density, firmness of the edge)
        //   + 3  H      (heat at A, heat at B, density multiplier at A, at B)      heat: the hot exhaust next to the nozzle
        //   + 4  K      (soot at A, soot at B, speed at A, at B)                            soot: 0 = white smoke, 1 = black (what the engine type leaves)
        #define TR_SEG_STRIDE 5

        // Enumerate the intersected blocks in the same order as the full scan.
        int PopBlock(inout uint2 mask)
        {
            if (mask.x != 0u)
            {
                int b = firstbitlow(mask.x);
                mask.x &= mask.x - 1u;
                return b;
            }
            int b = firstbitlow(mask.y);
            mask.y &= mask.y - 1u;
            return b + 32;
        }

        StructuredBuffer<float4> _TrSpatial;    // (min.xyz, escape index), (max.xyz, leaf block ID or -1)
        int _TrSpatialCount;

        uint2 AllTrailBlocks(int count)
        {
            int high = max(count - 32, 0);
            return uint2(count >= 32 ? 0xffffffffu : (1u << count) - 1u,
                         high >= 32 ? 0xffffffffu : (1u << high) - 1u);
        }

        void AddTrailBlock(inout uint2 mask, int id)
        {
            if (id < 32) mask.x |= 1u << id;
            else mask.y |= 1u << (id - 32);
        }

        bool RayBoxOverlaps(float3 o, float3 d, float3 boxMin, float3 boxMax, float maxDistance)
        {
            float entry = 0.0, exit = maxDistance;
            [unroll] for (int axis = 0; axis < 3; axis++)
            {
                float direction = d[axis];
                if (abs(direction) < 1e-8)
                {
                    // Check the whole interval for almost parallel rays.
                    float last = o[axis] + direction * maxDistance;
                    if (max(o[axis], last) < boxMin[axis] || min(o[axis], last) > boxMax[axis]) return false;
                    continue;
                }
                float a = (boxMin[axis] - o[axis]) / direction;
                float b = (boxMax[axis] - o[axis]) / direction;
                entry = max(entry, min(a, b));
                exit = min(exit, max(a, b));
                if (entry > exit) return false;
            }
            return true;
        }

        uint2 TrailRayCandidates(float3 o, float3 d, float maxDistance, int blockCount)
        {
            if (_TrSpatialCount <= 0) return AllTrailBlocks(blockCount);
            uint2 mask = uint2(0u, 0u);
            int node = 0;
            [loop] while (node < _TrSpatialCount)
            {
                float4 lower = _TrSpatial[node * 2], upper = _TrSpatial[node * 2 + 1];
                if (!RayBoxOverlaps(o, d, lower.xyz, upper.xyz, maxDistance))
                {
                    node = (int)lower.w;
                    continue;
                }
                if (upper.w >= 0.0) AddTrailBlock(mask, (int)upper.w);
                node++;
            }
            return mask;
        }

        uint2 TrailLightCandidates(float3 p, float reach, int blockCount)
        {
            if (_TrSpatialCount <= 0) return AllTrailBlocks(blockCount);
            uint2 mask = uint2(0u, 0u);
            int node = 0;
            float reachSquared = reach * reach;
            [loop] while (node < _TrSpatialCount)
            {
                float4 lower = _TrSpatial[node * 2], upper = _TrSpatial[node * 2 + 1];
                float3 offset = p - clamp(p, lower.xyz, upper.xyz);
                if (dot(offset, offset) > reachSquared)
                {
                    node = (int)lower.w;
                    continue;
                }
                if (upper.w >= 0.0) AddTrailBlock(mask, (int)upper.w);
                node++;
            }
            return mask;
        }

        sampler3D directLightVolume;
        float4x4 worldToParaboloid;
        float innerLightVolumeRadius;
        float outerLightVolumeRadius;
        float4 lightVolumeZClamp;
        float4 _TrEve;              // x = strength (0 = off), yzw = the planet centre (world)
        float4 _TrEveMap;           // x = swap x/y, y = flip x, z = flip y, w = flip z (each 0 or 1)

        float4 ambientVolumeZClamp;

        // where the volume is read for the point wp: below the cloud base it holds nothing, the point is moved along dir up to the base
        // (the point is inside the inner sphere: the far root), the clouds are all ahead of it
        float3 EveShellPoint(float3 wp, float3 dir)
        {
            float3 rel = wp - _TrEve.yzw;
            if (length(rel) >= innerLightVolumeRadius) return wp;
            float b = dot(rel, dir);
            float q = dot(rel, rel) - innerLightVolumeRadius * innerLightVolumeRadius;
            return wp + dir * (-b + sqrt(max(b * b - q, 0.0)));
        }

        // the place of a point in EVE's light volume: uv on the paraboloid disc, h = the height in the cloud shell (0..1),
        // cover = 0 where nothing is stored (below the horizontal plane of the origin of the volume)
        void EveVolumeCoord(float3 p, out float2 uv, out float h, out float cover)
        {
            float3 l = mul(worldToParaboloid, float4(p, 1.0)).xyz;
            if (_TrEveMap.x > 0.5) l.xy = l.yx;
            if (_TrEveMap.y > 0.5) l.x = -l.x;
            if (_TrEveMap.z > 0.5) l.y = -l.y;
            if (_TrEveMap.w > 0.5) l.z = -l.z;
            float3 d = normalize(l);
            // low and far points sit near the rim of the disc - that is where the smoke and the ground are, so the rim is used
            cover = saturate(d.z * 200.0);
            uv = d.xy / (1.0 + max(d.z, 0.0)) * 0.5 + 0.5;
            h = saturate((length(p - _TrEve.yzw) - innerLightVolumeRadius) / (outerLightVolumeRadius - innerLightVolumeRadius));
        }

        // the share of the sun light that gets through EVE's clouds to the world point wp (1 = no cloud / outside the volume)
        float EveCloudLight(float3 wp, float3 sunW)
        {
            if (_TrEve.x <= 0.0 || outerLightVolumeRadius <= innerLightVolumeRadius) return 1.0;
            if (length(wp - _TrEve.yzw) > outerLightVolumeRadius) return 1.0;                   // above the clouds
            float2 uv; float h, cover;
            EveVolumeCoord(EveShellPoint(wp, sunW), uv, h, cover);
            if (cover <= 0.0) return 1.0;
            float w = clamp(h * 0.5, lightVolumeZClamp.x, lightVolumeZClamp.y);
            float od = max(tex3Dlod(directLightVolume, float4(uv, w, 0.0)).r, 0.0);
            // the optical depth to the sun -> transmittance; 14 makes the core of a cumulus shadow (od ~0.15) let through ~1/8 of the sun
            float tr = exp(-od * 14.0 * _TrEve.x);
            return lerp(1.0, tr, cover);
        }

        // ======================================================================================================================================================
        // THE TRAIL SHADOW MAP (cascades, our own design in the spirit of the shadow cascades of the KSA trail renderer): built by the pass "TrailShadowMap" (see below)
        // every frame, read by the ground shadow, by anything the trail shades, and by the light march of the trail itself (the smoke far toward the sun).
        // Three square cascades around the camera, orthographic along the sun (the texel is a column of air toward the sun). Overlapping capsules of one tube must not be
        // ADDED (a tube is made of tens of overlapping capsules; the sum would be many times too dark), so the map holds, per texel and with MAX blending:
        //   x = the strongest mean extinction (per metre) of any capsule that covers the texel,
        //   y = zMax - the nearest entry,  z = the farthest exit   (depths along the sun, in metres from the camera, biased so they are positive)
        // The smoke on that column is read as ONE SLAB of that extinction between entry and exit: the optical depth from a point to the sun is x * (exit - max(point, entry)).
        // It is exact for one capsule, never negative, never rings, and degrades softly when several clouds stand on the same column.
        // ======================================================================================================================================================
        sampler2D _TrSm0, _TrSm1, _TrSm2;
        float4 _TrSmC0, _TrSmC1, _TrSmC2;      // per cascade: x, y = the centre in the lateral plane (m, from the camera), z = half extent (m), w = texels per side
        float4 _TrSmCam, _TrSmEx, _TrSmEy, _TrSmEz;       // the camera (world) and the basis of the shadow space (ez = toward the sun)
        float _TrSmOn;                         // 1 = the maps were built this frame
        float _TrSmFar;                        // how much of the smoke far toward the sun (from the maps) the light march of the trail feels
        static const float kSmBias = 200000.0; // depths are stored as metres + this: smoke farther behind the camera than this has a depth below 0, the cleared map kept its 0, and
                                               // the gap counted as smoke (at 20 km a trail 25 km away was black)

        float SmTexelTau(sampler2D tex, float res, float2 ij, float s)
        {
            ij = clamp(ij, 0.0, res - 1.0);
            float4 v = tex2Dlod(tex, float4((ij + 0.5) / res, 0.0, 0.0));
            if (v.x <= 0.0 || s <= 0.0) return 0.0;
            float lo = 2.0 * kSmBias - v.y;
            return v.x * max(v.z - max(s, lo), 0.0);
        }

        float SmCascadeTau(sampler2D tex, float4 c, float2 xy, float s)
        {
            float res = c.w;
            float2 t = (xy / (2.0 * c.z) + 0.5) * res - 0.5;
            float2 i0 = floor(t);
            float2 f = t - i0;
            // the four texels are read one by one (a texel that holds no smoke has no depths to blend): the optical depth is what is interpolated
            float a = SmTexelTau(tex, res, i0, s);
            float b = SmTexelTau(tex, res, i0 + float2(1.0, 0.0), s);
            float c2 = SmTexelTau(tex, res, i0 + float2(0.0, 1.0), s);
            float d = SmTexelTau(tex, res, i0 + float2(1.0, 1.0), s);
            return lerp(lerp(a, b, f.x), lerp(c2, d, f.x), f.y);
        }

        float SmEdge(float4 c, float2 xy)
        {
            float2 q = abs(xy) / (2.0 * c.z);
            return 0.5 - max(q.x, q.y);
        }

        // the optical depth between the world point wp and the sun that the maps hold (0 = clear / no map)
        float TrailMapTau(float3 wp)
        {
            if (_TrSmOn < 0.5) return 0.0;
            float3 rel = wp - _TrSmCam.xyz;
            float2 uv = float2(dot(rel, _TrSmEx.xyz), dot(rel, _TrSmEy.xyz));
            float s = dot(rel, _TrSmEz.xyz) + kSmBias;
            float remaining = 1.0, tau = 0.0;
            // the finest cascade that holds the point; near its border it fades into the next one
            float2 x0 = uv - _TrSmC0.xy;
            float w0 = saturate((SmEdge(_TrSmC0, x0) - 0.03) / 0.07);
            if (w0 > 0.0) { tau += w0 * SmCascadeTau(_TrSm0, _TrSmC0, x0, s); remaining -= w0; }
            if (remaining > 0.001)
            {
                float2 x1 = uv - _TrSmC1.xy;
                float w1 = saturate((SmEdge(_TrSmC1, x1) - 0.03) / 0.07) * remaining;
                if (w1 > 0.0) { tau += w1 * SmCascadeTau(_TrSm1, _TrSmC1, x1, s); remaining -= w1; }
            }
            if (remaining > 0.001)
            {
                float2 x2 = uv - _TrSmC2.xy;
                float w2 = saturate((SmEdge(_TrSmC2, x2) - 0.03) / 0.07) * remaining;
                if (w2 > 0.0) tau += w2 * SmCascadeTau(_TrSm2, _TrSmC2, x2, s);
            }
            return tau;
        }
            // Pad parcels use the segment bounds but have no cylindrical section.
            // A and B bound the extra axial extent beyond a sphere of radius r.
            float ParcelKernel(float3 pa, float3 ab, float l2, float r)
            {
                float3 d = pa - 0.5 * ab;
                float axial2 = dot(d, ab) * dot(d, ab) / max(l2, 1e-8);
                float major = r + 0.5 * sqrt(l2);
                float u = saturate(1.0 - max(0.0, dot(d,d) - axial2) / (r*r) - axial2 / (major*major));
                return u * u * u;
            }

        ENDCG

        Tags { "Queue" = "Transparent+4" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "TrailCapsules"
            Blend 0 One OneMinusSrcAlpha
            Blend 1 One One
            ZWrite Off
            ZTest Always
            Cull Front

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local __ RPT_TRAIL_PHYSICAL RPT_TRAIL_PHYSICAL_SINGLE_BLOCK
            #include "UnityCG.cginc"

            sampler3D _RaymarchedPlumeTrailsNoise;
            sampler3D _TrWorleyNoise;              // inverted worley fbm, baked by AssetLoader (the noise of the trail)
            sampler2D_float _CameraDepthTexture;
            float4 _PlumeJitter;
            float4 _SmokeBodyCentre;               // the middle of the planet (world)
            float _SmokeSeaClip;                   // distance from it to the surface of the sea, 0 = no sea here
            float4 _SmokeSunDir;
            float4 _SmokeUpDir;

            StructuredBuffer<float4> _TrSeg;       // TR_SEG_STRIDE per segment: see the layout at the top
            StructuredBuffer<float4> _TrMotion;  // two endpoint records per segment: old minus current position, old radius ratio
            float _TrMotionEnabled;
            StructuredBuffer<float4> _TrChunk;     // bounding spheres of 8 segments
            StructuredBuffer<float4> _TrBlock;     // bounding spheres of 8 chunks
            int _TrSegCount, _TrChunkCount, _TrBlockCount;
            float4 _TrAnchorW;                     // world position of the origin of the trail frame
            float4x4 _TrW2L;                       // rotation: world -> trail frame
            float4 _TrLook;                        // x = density constant K (column of smoke), y = erosion depth, z = edge sharpness, w = noise base frequency at the reference radius
            float4 _TrLook2;                       // x = sun intensity, y = ambient, z = dark edge minimum, w = exposure
            float4 _TrAmbSky, _TrAmbGnd, _TrSunC, _TrShadowC;
            float4 _TrLook3;                       // x = inflation of the capsules (the bulges of the billows reach out of the capsule), y = amplitude of the billows, z = frequency of the billows relative to the erosion noise
            float4 _TrSunRaw;                      // the colour of the sun at the smoke, WITH its tint (the light that shines THROUGH the smoke keeps it: warm at a low sun)
            float4 _TrDusk;                        // x = 1: day and sun colour per point (by height), y = 1 / top height of _TrSunH
            float4 _TrSunH[8];                     // _TrSunRaw at the heights top * (i/7)^2
            float4 _TrLook5;                       // x = gain of the light that shines through the thin parts of the smoke (silver lining), unclamped
            float4 _TrAerial;                      // inverse haze distance, strength, inverse scale height, body radius
            float4 _TrHaze;                        // rgb = colour of the haze (the sky at the horizon)
            float4 _TrLamp[4];                     // the lights of the flames (EngineLights): xyz = place (trail frame), w = range (m)
            float4 _TrLampCol[4];                  // rgb = colour * intensity, zero = no lamp
            float4 _TrKsa;                         // x = 1: physical lighting (sun scattering + sky light, added, not a palette blend), y = sun brightness, z = sky brightness, w = dark edge
            float _TrGlow;                         // strength of the glow of the smoke that has just left the flame (the heat of the segments)
            float4 _TrLook6;                       // x = the inner fill: from this profile inward the smoke is solid, not eroded (0 = off)
            float4 _TrTone;                        // physical light only: x = exposure of the film curve (0 = off), y = gamma of the screen
            float4 _TrLook4;                       // x = how much of the extinction the light feels (the light goes deeper than the view ray)
            float4 _TrQuality;                    // view budget, near/full sun samples, lighting reuse interval
            float _TrLightReuseT;                  // the light of a sample may be reused only once the ray lets through less than this (above 1 = reuse always)
            float4 _TrNoiseMip;                    // x = sharpening of the noise mip (0 = off: always the finest level), y = texels of the noise volume per side, z = the coarsest mip
            float4 _TrFlow;                        // the pattern of the smoke travels with a standing jet (the speeds in K): x = the period (s, 0 = no such jet), y = phase 0..1, z, w = the numbers of the two cycles
            float _TrLod;                          // level of detail of the march: 0 = off, 1 = the step grows and the detail drops with the distance from the camera
            float _TrCostView;
            float _TrLightRayCulling;
            static uint gCandidateTests;
            static uint gNoiseEvaluations;
            float _TrDebug;                        // 1 = no bounding tests (to tell a culling bug from a shape bug)
            float4 _TrTint;                        // rgb = colour of the smoke, a = unused

            // The common path specializes physical lighting and compiles out the debug views.
            #if defined(RPT_TRAIL_PHYSICAL) || defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
            #define RPT_USE_PHYSICAL_LIGHT
            #define TRAIL_PHYSICAL 1.0
            #define _TrDebug 0.0
            #define _TrCostView 0.0
            #else
            #define TRAIL_PHYSICAL _TrKsa.x
            #endif

            #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
            #define _TrBlockCount 1
            #endif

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

            // the noise lookup: the coordinate is turned by an irrational rotation first, so the repetition of the tiled texture does not line up with the axis of the trail (no diagonal hatching)
            // the mip of the noise for a sample that stands for a step of `foot` metres, when the noise repeats every 1 / scale metres: one repetition is _TrNoiseMip.y texels, so the
            // footprint covers foot * scale * dim texels of the finest level (the level where the noise is as fine as the step can show; finer detail only aliases into sparkle).
            // The same idea as the noise mip of the KSA trail renderer, written here for our own noise volumes.
            float NoiseMip(float scale, float foot)
            {
                if (_TrNoiseMip.x <= 0.0) return 0.0;
                return clamp(log2(max(foot * scale * _TrNoiseMip.y * _TrNoiseMip.x, 1e-4)), 0.0, _TrNoiseMip.z);
            }

            float Nz1(float3 p, float mip)
            {
                float3 q = float3(0.80 * p.x + 0.36 * p.y + 0.48 * p.z, -0.48 * p.x + 0.86 * p.y + 0.17 * p.z, -0.36 * p.x - 0.36 * p.y + 0.86 * p.z);
                // _TrLook5.w = 0: the old fbm (stringy: its contours read as terraces and wood grain); 1 = the inverted worley fbm (round, billowy lobes,
                // like KSA's trail and cloud renderers); above 1 the excess is added to it (fuller lobes, less eroded)
                if (_TrLook5.w <= 0.0) return tex3Dlod(_RaymarchedPlumeTrailsNoise, float4(q, mip)).r;
                float w = tex3Dlod(_TrWorleyNoise, float4(q, mip)).r;
                if (_TrLook5.w >= 1.0) return w + (_TrLook5.w - 1.0);
                return lerp(tex3Dlod(_RaymarchedPlumeTrailsNoise, float4(q, mip)).r, w + max(_TrLook5.w - 1.0, 0.0), saturate(_TrLook5.w));
            }

            float HG(float c, float g) { float g2 = g * g; return (1.0 - g2) / (4.0 * 3.14159265 * pow(max(1.0 + g2 - 2.0 * g * c, 1e-3), 1.5)); }
            float BeerMS(float d) { return 1.0 / (1.0 + 0.35 * d + 0.065 * d * d); }

            // the ray against a sphere: the interval of the distance along the ray
            bool RaySphere(float3 o, float3 d, float4 s, out float t0, out float t1)
            {
                float3 oc = o - s.xyz;
                float b = dot(oc, d);
                float c = dot(oc, oc) - s.w * s.w;
                float disc = b * b - c;
                t0 = 0.0; t1 = 0.0;
                if (disc < 0.0) return false;
                float sq = sqrt(disc);
                t0 = -b - sq; t1 = -b + sq;
                return t1 > 0.0;
            }

            // the smoke at a point: the low-detail profile and the properties of the capsules that cover it
            // returns the profile (0 = none); radius = weighted radius, dmul = density multiplier
            // where the material at a point was ONE FRAME AGO relative to now (the radius of the capsules grows: the point moved outward with it), for the motion vectors of the
            // temporal upscaling; set by Profile, read right after the main density call
            static float3 gPrevDisp;
            static float3 gFlow;                   // how fast the smoke runs along its jet at the point (m/s), set by Profile
            static float gFull;                    // the most the smoke at the point can weigh (1 / m), before the noise takes from it, set by Density
            static float gFirm;                    // how crisp the smoke at the point is (1; less where the wind has pulled it apart), set by Profile
            static float gHeat;                    // the heat at the point (the hot exhaust next to the nozzle glows), set by Profile like gPrevDisp
            static float gSoot;                    // the soot at the point (0 = white smoke, 1 = black), set by Profile like gHeat
            // THE EMPTY SKIN of a capsule: so close to its rim that the noise takes away everything (Density), a share of the radius; x = of a thin one, y = from 11 m on.
            // The view ray jumps over it, but only with few capsules: in a long trail finding the skin costs more than it saves. Worked out from the look settings for noise values that 1 % of the round lobes exceed; the other laws of density get none.
            // Tools/test_march_steps.py reads this expression and checks it against the density.
            static float2 gSkin;
            float2 EmptySkin()
            {
                #if !defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                return float2(0.0, 0.0);
                #endif
                if (_TrLook5.w != 1.0 || _TrLook6.x > 0.0 || _TrLook6.w > 0.5 || _TrFlow.x > 0.0) return float2(0.0, 0.0);      // (the smoke of a pad is hardly eroded)
                return saturate(float2(0.06 + 0.066 * _TrLook.y, 0.06 + 0.221 * _TrLook.y - 0.24 * (_TrLook3.y + _TrLook5.y))) * float2(1.0, 0.0);      // (a wide trail has none: a high lobe of its noise reaches the hull)
            }

            float _TrFlowReach;                    // how far the pattern is carried in one cycle at most, in radii of the smoke (PadJet.FlowReach)
            static float gLobe;                    // the cauliflower noise at the point, set by Density: the tongues of the fire of a flame trench
            float _TrSootDark;                     // how dark full soot is: the smoke keeps 1 - this of its light (SmokeTuning.TrailSootDarkness)

            // the ray against the capsule s: the stretch of the ray that can lie in it (a little too long, never too short)
            bool RayCapsule(float3 o, float3 d, int s, float from, float to, out float2 stretch)
            {
                float4 a = _TrSeg[s * TR_SEG_STRIDE], b = _TrSeg[s * TR_SEG_STRIDE + 1];
                float3 rel = a.xyz - o, along = b.xyz - a.xyz;
                float radius = max(a.w, b.w) * _TrLook3.x + max(0.10, max(abs(rel.x), max(abs(rel.y), abs(rel.z))) * 2e-6);
                float ta = dot(rel, d), tb = ta + dot(along, d);
                stretch = float2(min(ta, tb) - radius, max(ta, tb) + radius);
                if (stretch.y < from || stretch.x > to) return false;
                // the capsule seen along the ray: a flat stick with round ends, the ray is the point 0
                float3 offset = cross(rel, d), axis = cross(along, d);
                float3 nearest = offset + saturate(-dot(offset, axis) / max(dot(axis, axis), 1e-12)) * axis;
                if (dot(nearest, nearest) > radius * radius) return false;
                float2 fade = _TrSeg[s * TR_SEG_STRIDE + 2].xy;
                return max(fade.x, fade.y) > 0.0;
            }

            #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
            // Few capsules (one block, at most 64), but wide and lying in one another: their bounding spheres leave out nothing, so every sample tested them all, and
            // that was most of the time. A ray finds out once which capsules it can touch at all, one bit each; its samples test only those.
            static uint2 gViewSegments;            // for the view ray of the pixel
            static uint2 gSunSegments;             // for the light ray of the present sample

            uint2 SegmentsOnRay(float3 o, float3 d, float from, float to, out float entry, out float exit)
            {
                uint2 found = uint2(0u, 0u);
                entry = to; exit = from;
                [loop] for (int j = 0; j < _TrSegCount; j++)
                {
                    float2 stretch;
                    if (!RayCapsule(o, d, j, from, to, stretch)) continue;
                    if (j < 32) found.x |= 1u << j; else found.y |= 1u << (j - 32);
                    entry = min(entry, max(stretch.x, from)); exit = max(exit, min(stretch.y, to));
                }
                return found;
            }
            #else
            // A long trail: thin, so the bounding spheres of its chunks are mostly empty, and with the strands of many nozzles side by side every sample tested hundreds of
            // capsules. A ray finds out once which ones it touches and from where to where; its samples test only those.
            // An entry of the list stands for a chunk (8 neighbours): x = its number * 256 + one bit for each capsule on the view ray, y = from where to where,
            // z = two chunks on the light ray of the present sample (nothing may be lost there, its shadow would flash), 16 bits each: the number * 128 + bit 0, 2, 4 or 6
            // for each pair of capsules (512 chunks = CapsuleTrail.MaxSegments). Every pixel pays for the size of the list, also one without smoke: 1 KB took 4.5 ms at 1080p.
            #define RAY_CHUNKS 32
            static uint3 gList[RAY_CHUNKS];
            static int gViewCount, gLightCount;
            static float gAlong;                           // how far along the view ray the present sample lies

            // two distances in one word, as 16 bit floats in units of 256 m (up to 16 000 km), rounded outwards
            uint PackStretch(float2 stretch) { return f32tof16(max(stretch.x, 0.0) * (0.999 / 256.0)) | (f32tof16(stretch.y * (1.001 / 256.0)) << 16); }
            float2 UnpackStretch(uint packed) { return float2(f16tof32(packed), f16tof32(packed >> 16)) * 256.0; }

            uint TouchedCapsules(float3 o, float3 d, int chunk, float from, float to, out float2 stretch)
            {
                uint touched = 0u;
                stretch = float2(1e9, 0.0);
                float t0, t1;
                [branch] if (RaySphere(o, d, _TrChunk[chunk], t0, t1) && t0 <= to && t1 >= from)
                    [loop] for (int i = 0; i < min(8, _TrSegCount - chunk * 8); i++)
                    {
                        if (_TrCostView > 0.5) gCandidateTests++;
                        float2 one;
                        if (!RayCapsule(o, d, chunk * 8 + i, from, to, one)) continue;
                        touched |= 1u << i;
                        stretch = float2(min(stretch.x, one.x), max(stretch.y, one.y));
                    }
                return touched;
            }

            // Returns how far along the ray the list is complete: when it is full only the nearest chunks stay, and the march looks again from there.
            // entry, exit = where the smoke on the ray begins and ends, also that which found no room.
            float FindViewCapsules(float3 o, float3 d, float from, float to, out float entry, out float exit)
            {
                float complete = to;
                entry = to; exit = from;
                gViewCount = 0;
                uint2 blocks = TrailRayCandidates(o, d, to, _TrBlockCount);
                [loop] while (any(blocks != 0u))
                {
                    int b = PopBlock(blocks);
                    [loop] for (int c = b * 8; c < min(b * 8 + 8, _TrChunkCount); c++)
                    {
                        float2 stretch;
                        uint touched = TouchedCapsules(o, d, c, from, to, stretch);
                        if (touched == 0u) continue;
                        entry = min(entry, max(stretch.x, from)); exit = max(exit, min(stretch.y, to));
                        if (stretch.x > complete) continue;
                        int slot = gViewCount;
                        if (slot < RAY_CHUNKS) gViewCount++;
                        else
                        {
                            slot = 0;
                            float last = -1.0;
                            [loop] for (int j = 0; j < RAY_CHUNKS; j++)
                            {
                                float start = UnpackStretch(gList[j].y).x;
                                if (start > last) { last = start; slot = j; }
                            }
                            complete = min(complete, max(stretch.x, last));
                            if (stretch.x >= last) continue;
                        }
                        gList[slot].xy = uint2(uint(c) * 256u + touched, PackStretch(stretch));
                    }
                }
                return max(complete, min(from + 2.0, to));      // more of them than fit in one place: they lie in one another there, the rest adds next to nothing
            }

            void FindLightCapsules(float3 p, float3 direction, float reach, uint2 blocks)
            {
                gLightCount = 0;
                [loop] while (any(blocks != 0u))
                {
                    int b = PopBlock(blocks);
                    [loop] for (int c = b * 8; c < min(b * 8 + 8, _TrChunkCount) && gLightCount < 2 * RAY_CHUNKS; c++)
                    {
                        float2 stretch;
                        uint touched = TouchedCapsules(p, direction, c, 0.0, reach, stretch);
                        if (touched == 0u) continue;
                        uint light = uint(c) * 128u + ((touched | touched >> 1) & 0x55u), slot = uint(gLightCount) >> 1;
                        gList[slot].z = (gLightCount & 1) == 0 ? light : gList[slot].z | light << 16;
                        gLightCount++;
                    }
                }
            }
            #endif

            bool LightRayTouchesBlock(float3 offset, float3 direction, float reach, float radiusSquared)
            {
                float along = clamp(-dot(offset, direction), 0.0, reach);
                float3 nearest = offset + direction * along;
                return dot(nearest, nearest) <= radiusSquared;
            }

            void LightBlocksInReach(float3 p, float3 sunDir, float sunReach, float3 skyDir, float skyReach,
                out uint2 sunMask, out uint2 skyMask)
            {
                #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                // Light rays start at a contributing sample, already inside the only block.
                sunMask = skyMask = uint2(1u, 0u);
                #else
                sunMask = uint2(0u, 0u);
                skyMask = uint2(0u, 0u);
                float reach = max(sunReach, skyReach);
                if (reach <= 0.0) return;
                uint2 candidates = TrailLightCandidates(p, reach, _TrBlockCount);
                bool directional = _TrLightRayCulling > 0.5 && _TrDebug <= 1.5;
                [loop] while (any(candidates != 0u))
                {
                    int b = PopBlock(candidates);
                    float4 bound = _TrBlock[b];
                    float3 offset = p - bound.xyz;
                    float broadRadius = bound.w + reach;
                    if (dot(offset, offset) > broadRadius * broadRadius) continue;
                    // Pad the direction filter around grazing intersections.
                    float radius = bound.w + max(0.02, bound.w * 0.0001);
                    float r2 = radius * radius;
                    if (sunReach > 0.0 && (!directional || LightRayTouchesBlock(offset, sunDir, sunReach, r2)))
                        AddTrailBlock(sunMask, b);
                    if (skyReach > 0.0 && (!directional || LightRayTouchesBlock(offset, skyDir, skyReach, r2)))
                        AddTrailBlock(skyMask, b);
                }
                #endif
            }

            // How much one capsule counts among those that cover a point: its length against its radius. Counted alike, two short pieces weighed twice as much as the one
            // piece that takes their place when a node goes, and with the firm edge that little change made whole lumps of smoke jump into the picture.
            float LengthShare(float l2, float r) { return min(sqrt(l2) / r + 0.05, 1.0); }

            // Minimize distance-to-axis divided by the local radius. Projection onto
            // the bare axis misses smoke from the wide end of a tapered segment.
            float TaperProfileParam(float3 pa, float3 ab, float l2, float ra, float rb)
            {
                float along = dot(pa, ab);
                if (abs(rb - ra) < 1e-5) return saturate(along / max(l2, 1e-6));

                float fromA = dot(pa, pa);
                float dr = rb - ra;
                float denom = ra * l2 + dr * along;
                if (denom > 0.0) return saturate((ra * along + dr * fromA) / denom);

                float3 toB = pa - ab;
                return dot(toB, toB) * ra * ra < fromA * rb * rb ? 1.0 : 0.0;
            }

            float Profile(float3 p, bool viewRay, float axisMotionWeight, out float radius, out float dmul, out float gap, out float samplingRadius)
            {
                float prof = 0.0, sumW = 0.0, sumWr = 0.0, sumP = 0.0;
                float3 sumWd = float3(0.0, 0.0, 0.0), sumWv = float3(0.0, 0.0, 0.0);
                gFlow = float3(0.0, 0.0, 0.0);
                gPrevDisp = float3(0.0, 0.0, 0.0);
                gHeat = 0.0; gSoot = 0.0;
                float sumWh = 0.0, sumWf = 0.0, sumWs = 0.0, field = 0.0;
                gFirm = 1.0;
                gap = 1e9; radius = 0.0;
                float closestSurface = 1e9;
                samplingRadius = 0.0;
                if (_TrDebug > 1.5)
                {
                    for (int s2 = 0; s2 < _TrSegCount; s2++)
                    {
                        float4 A = _TrSeg[s2 * TR_SEG_STRIDE], B = _TrSeg[s2 * TR_SEG_STRIDE + 1], M = _TrSeg[s2 * TR_SEG_STRIDE + 2];
                        if (max(M.x, M.y) <= 0.0) continue;
                        float3 ab = B.xyz - A.xyz; float l2 = dot(ab, ab); float3 pa = p - A.xyz;
                        float h = l2 > 1e-6 ? saturate(dot(pa, ab) / l2) : (B.w > A.w ? 1.0 : 0.0); float3 q = pa - ab * h;
                        float r = lerp(A.w, B.w, h) * _TrLook3.x; float d2 = dot(q, q);
                        if (d2 >= r * r) continue;
                        float pr = (1.0 - sqrt(d2) / r) * lerp(M.x, M.y, h);
                        float weight = pr * LengthShare(l2, r);
                        float w = weight * M.z * _TrLook.x / r;
                        prof = max(prof, pr);
                        sumP += weight; sumW += w; sumWr += w * r;
                        gap = 0.0;
                    }
                    radius = sumW > 0.0 ? sumWr / sumW : radius; dmul = sumP > 0.0 ? sumW / sumP : 0.0;
                    return prof;
                }
                #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                uint2 segments = viewRay ? gViewSegments : gSunSegments;
                [loop] while (any(segments != 0u))
                {
                    {
                        {
                            int s = PopBlock(segments);
                #else
                int found = viewRay ? gViewCount : gLightCount;
                [loop] for (int j = 0; j < found; j++)
                {
                    uint3 item = gList[viewRay ? j : j >> 1];
                    uint light = (j & 1) == 0 ? item.z & 0xffffu : item.z >> 16;
                    uint chunk = viewRay ? item.x >> 8 : light >> 7, touched = viewRay ? item.x & 255u : (light & 0x55u) * 3u;
                    if (viewRay)
                    {
                        float2 stretch = UnpackStretch(item.y);
                        if (gAlong < stretch.x) { gap = min(gap, stretch.x - gAlong); continue; }
                        if (gAlong > stretch.y) continue;
                    }
                    {
                        [loop] while (touched != 0u)
                        {
                            int s = int(chunk) * 8 + firstbitlow(touched);
                            touched &= touched - 1u;
                            if (_TrCostView > 0.5) gCandidateTests++;
                #endif
                            float4 A = _TrSeg[s * TR_SEG_STRIDE], B = _TrSeg[s * TR_SEG_STRIDE + 1], M = _TrSeg[s * TR_SEG_STRIDE + 2];
                            if (max(M.x, M.y) <= 0.0) continue;
                            float3 ab = B.xyz - A.xyz;
                            float l2 = dot(ab, ab);
                            float3 pa = p - A.xyz;
                            float h = l2 > 1e-6 ? saturate(dot(pa, ab) / l2) : (B.w > A.w ? 1.0 : 0.0);
                            float3 q = pa - ab * h;
                            float r = lerp(A.w, B.w, h) * _TrLook3.x;
                            float d2 = dot(q, q);
                            float cone = 1.0;
                            float axisDistance = viewRay ? sqrt(d2) : 0.0;
                            if (viewRay)
                            {
                                float surface = abs(axisDistance - r);
                                if (surface < closestSurface)
                                {
                                    closestSurface = surface;
                                    samplingRadius = r;
                                }
                            }
                            if (d2 >= r * r)
                            {
                                // the cone between two segments shows at the nozzle; it fades out as the smoke grows from 6 to 10 m (a hard limit was a step in the plume)
                                bool mature = min(A.w, B.w) >= 10.0;
                                if (!viewRay && mature) continue;
                                float taperH = TaperProfileParam(pa, ab, l2, A.w, B.w);
                                float3 taperQ = pa - ab * taperH;
                                float taperR = lerp(A.w, B.w, taperH) * _TrLook3.x;
                                float taperD2 = dot(taperQ, taperQ);
                                if (taperD2 >= taperR * taperR || mature)
                                {
                                    if (viewRay)
                                    {
                                        // Only the view ray consumes an empty-space distance.
                                        float clearance = max(0.0, sqrt(taperD2) / taperR - 1.0) + lerp(gSkin.x, gSkin.y, saturate(taperR / 11.0));
                                        gap = min(gap, clearance * min(A.w, B.w) * _TrLook3.x);
                                        radius = max(radius, r);
                                    }
                                    continue;
                                }
                                cone = 1.0 - smoothstep(6.0, 10.0, lerp(A.w, B.w, taperH));
                                if (cone <= 0.0) continue;
                                h = taperH;
                                q = taperQ;
                                r = taperR;
                                d2 = taperD2;
                                if (viewRay)
                                {
                                    axisDistance = sqrt(d2);
                                    float surface = abs(axisDistance - r);
                                    if (surface < closestSurface) { closestSurface = surface; samplingRadius = r; }
                                }
                            }
                            float nd = (viewRay ? axisDistance : sqrt(d2)) / r;
                            if (viewRay) gap = min(gap, max(0.0, nd - 1.0 + lerp(gSkin.x, gSkin.y, saturate(r / 11.0))) * r);
                            float fade = lerp(M.x, M.y, h) * cone;
                            float pr = (1.0 - nd) * fade;
                            if (pr <= 0.0) continue;
                            float4 H = _TrSeg[s * TR_SEG_STRIDE + 3];
                            // M.w above 3 identifies an independent pad volume.
                            // Accumulate before erosion so adjacent parcels have one surface.
                            bool parcel = M.w > 3.0;
                            float weight = parcel ? ParcelKernel(pa, ab, l2, r) * M.x : pr * LengthShare(l2, r);
                            if (parcel) field += weight;
                            float w = weight * M.z * lerp(H.z, H.w, h) * _TrLook.x / r;      // the density of this capsule: constant column of smoke / radius
                            if (!parcel) prof = max(prof, pr);
                            sumP += weight; sumW += w; sumWr += w * r;
                            sumWf += w * (parcel ? M.w - 2.0 : M.w);
                            [branch] if (axisMotionWeight >= 0.0)
                            {
                                float4 ma = _TrMotion[s * 2], mb = _TrMotion[s * 2 + 1];
                                float radiusRatio = lerp(A.w * ma.w, B.w * mb.w, h) / max(lerp(A.w, B.w, h), 0.01);
                                float3 axisShift = lerp(ma.xyz, mb.xyz, h) * axisMotionWeight;
                                sumWd += w * (axisShift + q * (radiusRatio - 1.0));
                            }
                            [branch] if (_TrFlow.x > 0.0)
                            {
                                float2 speeds = _TrSeg[s * TR_SEG_STRIDE + 4].zw;
                                sumWv -= w * lerp(speeds.x, speeds.y, h) * ab / sqrt(max(l2, 1e-6));      // A is the older end: the smoke runs from B to A
                            }
                            if (viewRay)
                            {
                                float4 K = _TrSeg[s * TR_SEG_STRIDE + 4];
                                sumWh += w * lerp(H.x, H.y, h);
                                sumWs += w * lerp(K.x, K.y, h);
                            }
                        }
                    }
                }
                radius = sumW > 0.0 ? sumWr / sumW : radius;
                if (viewRay && sumW > 0.0) { gPrevDisp = sumWd / sumW; gHeat = sumWh / sumW; gSoot = sumWs / sumW; }
                dmul = sumP > 0.0 ? sumW / sumP : 0.0;
                if (sumW > 0.0) { gFirm = sumWf / sumW; gFlow = sumWv / sumW; }
                return max(prof, saturate(field));
            }

            // THE DITHERED STEP. The samples of a ray stand on an even ladder, shifted by k (0..1, different per pixel and frame) of the CURRENT step. When the step
            // changes, the old shift is taken back and the new one put on, so the samples stay spread over the whole step however it changes: neighbouring rays never
            // line up in layers. step = the plain step to the next sample, carried = the step whose shift the ray holds now (0 = none: the start, or just after a jump).
            // Tools/test_ray_dither.py reads the expression below and checks it.
            float DitheredAdvance(float step, float k, inout float carried)
            {
                float advance = max(step * (1.0 + k) - carried * k, 0.25 * step);
                carried = step;
                return advance;
            }

            // the lobes of the smoke of a pad (gFirm 2) are finer than those of a trail that is hundreds of metres wide
            float PadWhole() { return saturate(2.0 * gFirm - 2.0); }          // 1 = the smoke of a pad: in a trench (PadJet.Whole) and along the ground (PadJet.WholeLow)
            float PadLow() { return PadWhole() * saturate(4.0 - 2.0 * gFirm); }          // 1 = along the ground
            float LobeFreq() { return lerp(_TrLook.w, max(_TrLook.w, lerp(0.012, 0.022, PadLow())), PadWhole()); }

            // the noise, its scale tied to the radius and blended over two octaves (no popping when the plume grows)
            float ErodeNoise(float3 p, float radius, float foot)
            {
                float f = LobeFreq() * 80.0 / max(radius, 0.2);                 // frequency in 1 / m
                float lg = log2(f);
                float lo = exp2(floor(lg));
                float bl = frac(lg);
                return lerp(Nz1(p * lo, NoiseMip(lo, foot)), Nz1(p * lo * 2.0, NoiseMip(lo * 2.0, foot)), bl);
            }

            // A WIDE TRAIL (not the smoke of a pad, not the thin fresh jet) has a law of its own, from TRAIL_BROAD metres of radius on, fully at 3 x this: ONE noise
            // cuts the profile from outside inward, as in the trails of KSA. Its octaves already hold lobes of every size; a second layer of small lobes on top
            // of it had one size, and the smoke looked like balls stuck together. The axis always stays whole: the cut is less deep than the profile is high there.
            #define TRAIL_BROAD 8.0
            #define TRAIL_CELL 0.8            // the size of the largest lobes, in radii
            #define TRAIL_EDGE 0.05           // the depth over which the smoke gets dense
            #define TRAIL_LIGHT_EDGE 0.12     // ... and the same for the light: as sharp as for the eye, a valley was one flat grey patch with a hard border
            #define TRAIL_SKY 0.8             // how much of the depth below the hull the sky light feels
            #define TRAIL_FOOT 0.35           // finer noise for the same step
            #define TRAIL_SHADE 2.0           // deeper shadows between the lobes
            #define TRAIL_NOOK 2.5            // the sky light differs from lobe to lobe, so the lobes show in the shadow too
            #define TRAIL_SKY_DEPTH 3.5       // how fast the sky light fades inward (6 elsewhere): the shaded side was nearly black
            #define TRAIL_BACK 0.25           // how much of the sky is taken away looking toward the sun (0.55 elsewhere), for the same reason
            #define TRAIL_SUN 1.20            // ... and the sun that makes up for them
            #define TRAIL_RIM 0.4             // the least multiple scattering at the rim: a crest is a rim, and it was darker than the valley
            static float gBroad;              // set by Density
            float Broad(float radius) { return _TrLook6.w > 0.5 ? 0.0 : smoothstep(TRAIL_BROAD, 3.0 * TRAIL_BROAD, radius) * (1.0 - PadWhole()); }
            float TrailNoise(float3 p, float radius, float foot)
            {
                // three cells of the worley noise fit in one repetition of its texture (AssetLoader.WorleyCells); 0.005 is the default of the noise slider
                float f = _TrLook.w / 0.005 / (3.0 * TRAIL_CELL * max(radius, 0.2)), lg = log2(f), lo = exp2(floor(lg));
                return lerp(Nz1(p * lo, NoiseMip(lo, foot)), Nz1(p * lo * 2.0, NoiseMip(lo * 2.0, foot)), frac(lg));
            }

            // the three noises of the smoke at a point: x = the erosion, y = the billows, z = the cauliflower
            float3 Lobes(float3 p, float radius, float foot, bool lite)
            {
                float n = ErodeNoise(p, radius, foot);
                // the billows: a slow noise moves the edge of the shape by a good part of the radius (big lobes, not only fine grain)
                float fb = LobeFreq() * 80.0 / max(radius, 0.2) * _TrLook3.z;
                float lgb = log2(fb); float lob = exp2(floor(lgb));
                float bn = 0.5;
                [branch] if (_TrLook3.y > 0.0 || gFirm > 1.0)
                    bn = lerp(Nz1(p * lob + 7.7, NoiseMip(lob, foot)), Nz1(p * lob * 2.0 + 7.7, NoiseMip(lob * 2.0, foot)), frac(lgb));
                // the cauliflower: a second, smaller scale of lobes on top of the big ones, stronger toward the rim (the core stays solid)
                float bn2 = 0.5;
                [branch] if (!lite && (_TrLook5.y > 0.0 || gFirm > 1.0))
                {
                    bn2 = lerp(Nz1(p * lob * 3.1 + 13.3, NoiseMip(lob * 3.1, foot)), Nz1(p * lob * 6.2 + 13.3, NoiseMip(lob * 6.2, foot)), frac(lgb));
                }
                return float3(n, bn, bn2);
            }

            // A STANDING JET (the flame trench of a pad): its shape stays where it is, so with a pattern fixed in the world the smoke looked frozen. Here the pattern
            // runs with the smoke. Carried on for ever it would be drawn out into threads (the jet slows down on its way), so there are two of them, each carried for one
            // period and starting anew somewhere else in the noise while it is faded out. Slow smoke keeps the fixed pattern, as in every trail.
            float3 FlowingLobes(float3 p, float radius, float foot, bool lite, float3 fixedLobes, float share)
            {
                float2 phase = float2(_TrFlow.y, frac(_TrFlow.y + 0.5));
                float a = 1.0 - abs(2.0 * phase.x - 1.0), b = 1.0 - a;
                float3 jump = float3(37.3, 71.9, 53.7);
                // no further than a few lobes in one cycle: where the jet is thin and slows down fast, a longer way squeezed the pattern into stripes across it
                // (the history of the temporal upscale is carried at the same speed: CapsuleTrail.Carried)
                float3 way = gFlow * _TrFlow.x;
                way *= min(1.0, _TrFlowReach * radius / length(way));
                float3 la = Lobes(p - way * (phase.x - 0.5) + jump * _TrFlow.z, radius, foot, lite);
                float3 lb = Lobes(p - way * (phase.y - 0.5) + jump * _TrFlow.w, radius, foot, lite);
                float3 mixed = 0.5 + (la * a + lb * b - 0.5) / sqrt(a * a + b * b);      // the mean of two patterns is flatter than one: the contrast is given back
                return lerp(fixedLobes, mixed, share);
            }

            // Pad jets need a broken outline even at small radii. Displace the
            // surface around the median of the Worley noise, keeping the core
            // connected without putting a smooth skin over the valleys.
            float PadProfile(float prof, float3 lobes, float low)
            {
                float3 noise = saturate(lobes) - 0.43;
                float relief = noise.y * lerp(max(_TrLook3.y, 1.35), 1.05, low)
                             + noise.z * max(_TrLook5.y, 0.50);
                float erosion = saturate(_TrLook.y);
                float offset = relief + noise.x * erosion;
                float edge = prof - (0.18 + 0.14 * erosion);
                // Limit protrusions at the capsule boundary and keep the
                // deepest valleys out of the central third of the jet.
                // At low erosion, limit both peaks and valleys. Otherwise a
                // protrusion can stand clear of the next recessed sample.
                float displaced = edge + clamp(offset, -0.29, 0.24) * smoothstep(0.0, 0.32, prof)
                                      * lerp(0.22, 1.0, smoothstep(0.2, 0.8, erosion));
                return lerp(displaced, edge, smoothstep(0.46, 0.78, prof));
            }

            float Density(float3 p, out float prof, out float radius, out float noiseProf, out float gap, out float samplingRadius, bool lite, bool viewRay, float axisMotionWeight, float foot)
            {
                float dmul;
                prof = Profile(p, viewRay, axisMotionWeight, radius, dmul, gap, samplingRadius);
                noiseProf = 0.0; gFull = dmul;
                if (viewRay && gap > 0.0) prof = 0.0;          // in the empty skin of every capsule here
                if (prof <= 0.0) return 0.0;
                // A long step through empty space says nothing about the scale
                // of the first billows on the surface of a pad jet.
                if (gFirm > 1.0) foot = min(foot, (viewRay ? 0.04 : 0.08) * radius);
                if (_TrCostView > 0.5) gNoiseEvaluations++;
                gBroad = Broad(radius);
                foot *= lerp(1.0, TRAIL_FOOT, gBroad);
                float flowShare = _TrFlow.x > 0.0 ? smoothstep(3.0, 9.0, length(gFlow)) : 0.0;
                float3 lobes = float3(0.5, 0.5, 0.5);
                [branch] if (flowShare < 1.0 && gBroad < 1.0) lobes = Lobes(p, radius, foot, lite);
                [branch] if (flowShare > 0.0) lobes = FlowingLobes(p, radius, foot, lite, lobes, flowShare);
                float n = lobes.x, bn = lobes.y, bn2 = lobes.z;
                gLobe = bn2;
                // young, thin smoke is a smooth column: the lobes grow with the radius (otherwise a thread of radius 5 m is a string of beads)
                // the smoke of a pad always has its billows: with a trail set to be smooth it came as two bare balls
                float whole = PadWhole(), low = PadLow();
                float young = smoothstep(0.0, lerp(18.0, 5.0, whole), radius);
                float lobe = (bn - 0.5) * lerp(max(_TrLook3.y, 1.8 * whole), 1.0, low) * young + (bn2 - 0.5) * max(_TrLook5.y, 0.4 * whole) * young * (1.0 - 0.6 * prof);
                // a lobe grows out of the body: far out on the rim, where none is left, it was a torn piece on its own, ahead of the cloud that filled in after it
                if (lobe > 0.0) lobe *= saturate(3.0 * prof);
                // THE SMOKE OF A PAD IS ONE CLOUD (PadJet.Whole): the noise makes hills and valleys on it, but no hole goes through to its middle
                lobe = max(lobe, -prof * lerp(lerp(1.0, 0.68, whole), 0.45, low));      // (a deep valley in the low cloud was a black pit)
                float shape = saturate(prof + lobe - 0.06);
                // the erosion is weaker on a thin young jet (a few metres): the noise is tied to the radius, so a full erosion there broke it into beads
                // Keep the existing edge erosion, but leave more continuous fog in
                // the core. Otherwise the widening smoke exposes the full noise contrast.
                float interior = smoothstep(0.20, 0.80, prof);
                float ero = max(_TrLook.y, 0.8 * whole) * lerp(0.3, 1.0, smoothstep(0.0, 11.0, radius));
                bool softLaw = _TrLook6.w > 0.5;          // the soft density law of build 12 (off = the classic one: the density control is the extinction, a firm edge)
                if (softLaw) ero *= lerp(1.0, 0.48, interior);
                ero = lerp(ero * 0.85, ero, min(gFirm, 1.0)) * lerp(1.0, 0.62, whole);      // pulled apart by the wind: a wide veil, the noise bites less (else it shrank to separate tufts)
                float hd = n * ero + (1.0 - ero);
                float eroded = hd - (1.0 - shape);
                noiseProf = eroded;
                float profIn = prof;
                if (softLaw) eroded = max(eroded, smoothstep(0.35, 0.8, profIn) * (1.0 - young));
                if (whole > 0.0)
                {
                    float pad = PadProfile(profIn, lobes, low);
                    eroded = lerp(eroded, pad, whole);
                    noiseProf = lerp(noiseProf, pad, whole);
                }
                float broad = gBroad;
                [branch] if (broad > 0.0)
                {
                    n = TrailNoise(p, radius, foot);
                    gLobe = lerp(gLobe, n, broad);
                    eroded = lerp(eroded, profIn - min(_TrLook.y, 0.9) * (1.0 - n), broad);
                    noiseProf = eroded;
                }
                // how deep a point lies: on a wide trail below the hull, not below the lobe, so the valleys between the lobes get less of the sky
                prof = lerp(shape, profIn * TRAIL_SKY, broad);
                // the LIGHT feels a softer edge than the eye: with a sharp edge the self-shadow turns binary (full light / full shadow with a crisp border) and the
                // sunlit lobes read as flat plates torn like paper, most of all looking toward the sun; a soft edge for the light march gives a penumbra
                float sharpEff = (lite && _TrLook6.z > 0.0) ? min(_TrLook.z, _TrLook6.z) : _TrLook.z;
                sharpEff = lerp(min(sharpEff, 0.5), sharpEff, min(gFirm, 1.0));            // ... and the edge turns hazy
                // A gradual density ramp lets sight rays cross the wispy edge before
                // they reach the body of the smoke. High sharpness still keeps detail.
                float feather = lerp(0.98, 0.60, saturate(sharpEff));
                float core = (softLaw ? smoothstep(0.0, feather, eroded) : saturate(eroded / max(1.0 - sharpEff, 0.02))) * dmul;
                // The linear ramp leaves a veil of weak extinction on long
                // grazing rays. Start the pad ramp with zero slope instead.
                float padWidth = softLaw ? feather : lerp(0.46, 0.13, saturate(sharpEff));
                core = lerp(core, smoothstep(0.0, lerp(padWidth, lite ? TRAIL_LIGHT_EDGE : TRAIL_EDGE, broad), eroded) * dmul, max(whole, broad));
                // THE INNER FILL: the noise shapes the surface, not the inside. Eroded deep inside, the thin smoke showed the contours of the noise through
                // itself (plates and terraces); from the fill profile inward it fades to a solid core
                if (_TrLook6.x > 0.0) core = max(core, smoothstep(_TrLook6.x, min(_TrLook6.x + 0.3, 1.0), profIn + (n - 0.5) * _TrLook6.y) * dmul);      // its edge is moved by the noise too: a smooth fill edge showed as a straight band where the lobes were eroded
                return core;
            }

            float AerialDensity(float3 fromCenter)
            {
                float height = max(0.0, length(fromCenter) - _TrAerial.w);
                return exp(-height * _TrAerial.z);
            }

            float3 ApplyTrailAerial(float3 radiance, float opacity, float3 eye, float3 ray, float distance)
            {
                float3 fromCenter = eye - _TrEve.yzw;
                float3 path = ray * distance;
                // Approximate the air column between the eye and density-weighted
                // smoke position. Horizon haze thins naturally as the camera climbs.
                float meanDensity = (AerialDensity(fromCenter) +
                    4.0 * AerialDensity(fromCenter + 0.5 * path) + AerialDensity(fromCenter + path)) / 6.0;
                float opticalDepth = max(0.0, _TrAerial.y) * _TrAerial.x * distance * meanDensity;
                float airTransmission = exp(-opticalDepth);
                return radiance * airTransmission + _TrHaze.rgb * opacity * (1.0 - airTransmission);
            }

            // THE SUN AT A POINT: day is measured from the horizon seen from that height (it dips the higher the point is), so at dusk the foot of a trail is in the
            // shadow of the planet while its top is still lit; the colour comes from the table by height. Centre of the body: _TrEve.yzw, its radius: _TrAerial.w
            void SunAt(float3 p, float3x3 R, float3 sunWorld, float dayTrail, out float day, out float3 col)
            {
                day = dayTrail; col = _TrSunRaw.rgb;
                if (_TrDusk.x < 0.5) return;
                float3 q = mul(p, R) + _TrAnchorW.xyz - _TrEve.yzw;
                float r = max(length(q), 1.0);
                float h = max(r - _TrAerial.w, 0.0);
                float k = _TrAerial.w / max(_TrAerial.w + h, 1.0);
                day = smoothstep(-0.12, 0.18, dot(q / r, sunWorld) + sqrt(saturate(1.0 - k * k)));
                float x = sqrt(saturate(h * _TrDusk.y)) * 7.0;
                int i = min((int)x, 6);
                col = lerp(_TrSunH[i].rgb, _TrSunH[i + 1].rgb, x - i);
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
                FragOut fo; fo.aux = float4(0.0, 0.0, 0.0, 0.0);
                gCandidateTests = 0u;
                gNoiseEvaluations = 0u;
                float3 Ow = _WorldSpaceCameraPos;
                float3 wpj = i.wpos + ddx(i.wpos) * _PlumeJitter.x + ddy(i.wpos) * _PlumeJitter.y;
                float3 Dw = normalize(wpj - Ow);
                float3x3 R = (float3x3)_TrW2L;
                float3 o = mul(R, Ow - _TrAnchorW.xyz);
                float3 d = mul(R, Dw);
                float3 sunL = normalize(mul(R, dot(_SmokeSunDir.xyz, _SmokeSunDir.xyz) > 0.0001 ? normalize(_SmokeSunDir.xyz) : normalize(float3(0.3, 0.8, 0.4))));
                float3 upL = normalize(mul(R, _SmokeUpDir.xyz));
                float3 sunWorld = dot(_SmokeSunDir.xyz, _SmokeSunDir.xyz) > 0.0001 ? normalize(_SmokeSunDir.xyz) : normalize(float3(0.3, 0.8, 0.4));

                float2 suv = i.scr.xy / i.scr.w;
                // Match the depth sample to the subpixel displacement of the smoke ray.
                suv += ddx(suv) * _PlumeJitter.x + ddy(suv) * _PlumeJitter.y;
                float raw0 = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, suv);
                float eye = LinearEyeDepth(raw0);
                float3 camFwd = -UNITY_MATRIX_V[2].xyz;
                float tScene = raw0 > 0.0 ? eye / max(dot(Dw, camFwd), 1e-4) : 1e9;
                // the sea leaves no depth: seen from above it, nothing is drawn under its surface
                if (_SmokeSeaClip > 0.0)
                {
                    float3 fromMiddle = _WorldSpaceCameraPos - _SmokeBodyCentre.xyz; float high = length(fromMiddle) - _SmokeSeaClip, falls = -dot(fromMiddle, Dw), below = high * (high + 2.0 * _SmokeSeaClip), hit = falls * falls - below;
                    if (high > 0.0 && falls > 0.0 && hit > 0.0) tScene = min(tScene, below / (falls + sqrt(hit)));
                }

                float tmin = tScene, tmax = 0.0;
                #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                [loop] for (int c = 0; c < min(8, _TrChunkCount); c++)
                {
                    float t0, t1;
                    if (!RaySphere(o, d, _TrChunk[c], t0, t1) || t0 >= tScene) continue;
                    tmin = min(tmin, max(t0, 0.0));
                    tmax = max(tmax, t1);
                }
                tmax = min(tmax, tScene);
                if (tmax <= tmin) discard;
                float entry, exit;
                gViewSegments = SegmentsOnRay(o, d, tmin, tmax, entry, exit);
                if (!any(gViewSegments != 0u)) discard;
                tmin = entry; tmax = exit;
                #else
                float complete = FindViewCapsules(o, d, 0.0, tScene, tmin, tmax);
                tmax = min(tmax, tScene);
                if (tmax <= tmin) discard;
                #endif
                float cosS = dot(d, sunL);
                float directPh = 0.2 * HG(cosS, 0.8);
                float indirectPh = 2.5 * HG(cosS, 0.2) + 0.7 * HG(cosS, -0.4);
                float dayTrail = smoothstep(-0.12, 0.18, dot(sunL, upL));

                gSkin = EmptySkin();
                float T = 1.0;
                float3 L = float3(0.0, 0.0, 0.0);
                float distAcc = 0.0, distW = 0.0, dbgA = 0.0, dbgB = 0.0;
                float3 dispAcc = float3(0.0, 0.0, 0.0);
                float3 litCache = float3(0.7, 0.7, 0.7); float dlCache = 0.0, litRun = 0.0; int litTick = 0;
                float ds = 2.0;
                // interleaved gradient noise (low discrepancy, no clumps) plus the golden ratio per frame: the grain is spread evenly and the temporal accumulation removes it
                // faster than white noise would (a hash of the pixel looks like sandpaper)
                float ign = frac(52.9829189 * frac(dot(i.pos.xy, float2(0.06711056, 0.00583715))));
                float ditherK = frac(ign + 0.61803398875 * _PlumeJitter.z + 0.7548776662 * _PlumeJitter.w);
                // Rapidly expanding pad smoke has little usable history. Limit
                // the offset so neighbouring rays cannot skip opposite sides of its rim.
                if (_TrFlow.x > 0.0) ditherK = lerp(0.5, ditherK, 0.18);
                // The first sample stays at the start of the ray (a two metre dither here jumped past a newborn sub-metre root); the steps after it are dithered.
                float tt = tmin + 0.05 * ditherK;
                float lightJit = frac(ign * 1.7 + 0.3247179572 * _PlumeJitter.z);

                int maxSteps = clamp((int)_TrQuality.x, 96, 750);
                int iters = 0, denseN = 0;
                float carried = 0.0;                    // see DitheredAdvance
                [loop]
                for (int k = 0; k < maxSteps; k++)
                {
                    if (tt >= tmax || T < 0.02) break;
                    #if !defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                    [branch] if (tt >= complete)
                    {
                        float entry, exit;
                        complete = FindViewCapsules(o, d, tt, tScene, entry, exit);
                        if (gViewCount == 0) break;
                    }
                    gAlong = tt;
                    #endif
                    iters++;
                    float3 p = o + d * tt;
                    float prof, rad, nprof, gap, samplingRadius;
                    float lodF = 1.0 + _TrLod * 3.0 * saturate((tt - 1500.0) / 6000.0);      // far from the camera: the light is refreshed less often, no fine detail
                    // Light rays do not contribute motion. On the primary ray, damp
                    // axial translation close to the eye while retaining radial motion.
                    float axisMotionWeight = _TrMotionEnabled > 0.5 ? smoothstep(0.0, 18.0, tt) : -1.0;
                    float den = Density(p, prof, rad, nprof, gap, samplingRadius,
                        false, true, axisMotionWeight, max(ds, 0.1));
                    float3 pdisp = gPrevDisp;
                    float heat = gHeat;
                    float soot = gSoot;
                    float broad = gBroad;
                    float lobe = gLobe;
                    float full = gFull;
                    // the step: 0.075 of the radius here + 0.002 of the distance (the longer the further, like the trail renderer of KSA), longer by up to 2x while the ray is
                    // nearly opaque (what lies behind barely shows); the level of detail slider raises the distance share
                    float stepDistanceScale = 0.002 * (1.0 + _TrLod);
                    float lowT = min(1.0 / max(T, 1.0 / 255.0), 2.0);
                    float stepRadius = samplingRadius > 0.0 ? min(rad, samplingRadius) : rad;
                    // Close to the camera no step is longer than a share of the way to it: a shred of the firm smoke is thinner than a step made for the whole cloud, neighbouring
                    // rays hit it or missed it, and the rim came apart into dots. Ends to matter some 20 m away
                    float nearStep = 0.2 + 0.07 * tt;
                    if (prof <= 0.0)
                    {
                        // empty: the step is the distance to the nearest bound (the sphere or the capsule): never over a piece of smoke.
                        // In the eroded shell of a capsule the shape is 0 but the point is INSIDE the capsule (gap 0): a normal step there - the jump by the distance
                        // to the other bounds went straight through the smoke (cuts and holes at every joint of the capsules)
                        // outside every capsule: jump to the nearest bound, but never less than the normal step of this place (a skim along many bounds crept on in steps of centimetres)
                        float normalStep = clamp((0.075 * stepRadius + tt * stepDistanceScale) * lowT, 0.1, 80.0);
                        bool jump = gap * 0.85 > normalStep;
                        ds = jump ? min(gap * 0.85, 400.0) : normalStep;
                        // Skimming along many bounds must not eat the whole budget (it used to: holes), so a short step is lengthened toward what the steps left can cover - but
                        // never a jump (it ends just before the smoke) and never past a third of the radius here: how far the ray goes on says nothing about how thin the smoke is
                        if (!jump) ds = max(ds, min((tmax - tt) / float(max(maxSteps - k, 1)), max(stepRadius * 0.35, 1.0)));
                        if (!jump) ds = min(ds, nearStep);
                        litTick = 0;                           // no gas here: the light of the last sample belongs to another piece of smoke
                        if (jump)
                        {
                            // A jump is not dithered (nothing is integrated over it), the dither starts again where it lands. Only a jump stops where the list of capsules ends
                            carried = 0.0;
                            #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                            tt += ds;
                            #else
                            tt = tt < complete ? min(tt + ds, complete) : tt + ds;
                            #endif
                        }
                        else tt += DitheredAdvance(ds, ditherK, carried);
                        continue;
                    }
                    // Sample thin roots by their local radius. A global remaining-distance
                    // minimum skipped them and produced camera-dependent separated blobs.
                    ds = max(clamp((0.075 * stepRadius + tt * stepDistanceScale) * lowT, 0.1, 80.0), min((tmax - tt) / float(max(maxSteps - k, 1)), stepRadius * 0.35));
                    // No smoke here yet: the more the noise takes away (nprof), the farther the next smoke
                    // THIN SMOKE (the old cloud of a pad) lets the ray through to its end, and cost the most though it shows the least: a step there covers a set share of what
                    // the smoke can hide. By the most it can weigh here, not by the density of the sample: the rim of firm smoke keeps its short steps
                    ds = max(ds, min(0.08 / max(full, 1e-5), 0.2 * stepRadius));
                    if (den <= 0.0005) ds = max(ds, stepRadius * min(-0.35 * nprof, 0.2));
                    if (gFirm > 1.0 && T > 0.5) ds *= 0.65;
                    float whole = ds;
                    ds = min(ds, nearStep);
                    // This sample stands for the stretch to the next one. NOT cut where the list of capsules ends (the next sample takes a new one): cut there, the
                    // samples of neighbouring rays met at one depth. The last stretch ends where the ray ends (the scene behind the smoke)
                    float advance = DitheredAdvance(ds, ditherK, carried);
                    float stretch = min(advance, tmax - tt);
                    if (den > 0.0005)
                    {
                        denseN++;
                        float day; float3 sunCol;
                        SunAt(p, R, sunWorld, dayTrail, day, sunCol);
                        // While the ray is still see-through every sample gets a light of its own: in firm smoke two or three samples make the whole pixel, and a light carried from
                        // one to the next showed as flat plates. Once little of the ray is left it is computed only every 2nd (4th) sample: what lies behind barely shows
                        int lightInterval = max((int)_TrQuality.w, 1);
                        if (lodF > 2.5) lightInterval = max(lightInterval, 4);
                        bool freshLight = litTick == 0 || T > _TrLightReuseT || (litTick % lightInterval) == 0;
                        // (the short steps next to the camera take the light of the sample before: it changes over a whole step, not over a shred)
                        if (litTick > 0 && litRun < 0.7 * whole && ds < whole) freshLight = false;
                        litRun = freshLight ? advance : litRun + advance;
                        litTick++;
                        [branch] if (freshLight)
                        {
                        // toward the sun: a few samples over the length of the local radius
                        float dl = 0.0;
                        float Ls = max(rad * _TrLook4.z, 2.0);
                        bool sampleSky = TRAIL_PHYSICAL < 0.5 && _TrLook4.w > 0.0;
                        // Keep the sun march for the light-depth debug view at night.
                        bool sampleSun = day > 0.0 || _TrDebug > 3.5;
                        uint2 sunMask, skyMask;
                        // THE LIGHT OF THE FLAMES (EngineLights; the scene itself is not lit by this mod): the smoke near a burning engine takes its colour, by day
                        // and by night. The intensity is the light at 10 m (LaunchSmokeController) and falls with the square of the distance; the range only ends it
                        // (the first slot is the first one filled: dark there = no flame burns, nothing to add up)
                        float3 lamps = float3(0.0, 0.0, 0.0), toLamps = float3(0.0, 0.0, 0.0);
                        [branch] if (any(_TrLampCol[0].rgb > 0.0))
                            for (int li = 0; li < 4; li++)
                            {
                                float3 toLamp = _TrLamp[li].xyz - p;
                                float d2 = dot(toLamp, toLamp), x2 = d2 / max(_TrLamp[li].w * _TrLamp[li].w, 1.0);
                                float3 one = _TrLampCol[li].rgb * (saturate((1.0 - x2) * 5.0) / (1.0 + 0.01 * d2));
                                lamps += one; toLamps += toLamp * (max(one.r, one.g) / sqrt(max(d2, 0.01)));
                            }
                        bool sampleLamps = TRAIL_PHYSICAL > 0.5 && max(lamps.r, lamps.g) > 0.02;
                        float lampReach = Ls * 0.3;
                        float3 lampL = sampleLamps ? toLamps / max(length(toLamps), 1e-4) : upL;
                        LightBlocksInReach(p, sunL, sampleSun ? Ls : 0.0,
                            lampL, sampleSky ? Ls * 0.4 : sampleLamps ? lampReach : 0.0, sunMask, skyMask);      // the palette light looks up, the physical one to the flames
                        #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                        float sunEntry, sunExit;
                        gSunSegments = sampleSun ? SegmentsOnRay(p, sunL, 0.0, Ls, sunEntry, sunExit) : uint2(0u, 0u);
                        #else
                        FindLightCapsules(p, sunL, Ls, sunMask);
                        #endif
                        int sunSamples = clamp((int)(tt < 250.0 ? _TrQuality.y : _TrQuality.z), 1, 6);
                        #if defined(RPT_USE_PHYSICAL_LIGHT)
                        // Dither the light budget for distant, wide smoke. The view march still samples its full density profile.
                        float matureLightLod = saturate(_TrLod) * smoothstep(850.0, 2600.0, tt) * smoothstep(50.0, 125.0, rad);
                        float lightStepsToSave = max(0.0, min(float(sunSamples - 2), sunSamples >= 6 ? 2.0 : 1.0));
                        sunSamples -= (int)ceil(lightStepsToSave * matureLightLod - ditherK);
                        #endif
                        // smoke too thin to shade itself needs no long light march
                        sunSamples = min(sunSamples, max(2, (int)ceil(5.0 * full * Ls * _TrLook4.x)));
                        // a ray that is nearly opaque needs less of the light (its sample shows little): fewer steps, never under two
                        sunSamples = min(sunSamples, max(2, (int)ceil(float(sunSamples) * T * (2.0 - T))));
                        [branch] if (sampleSun && (any(sunMask != 0u) || _TrDebug > 1.5))
                        {
                            // THE STEPS OF THE LIGHT RAY (the way the trail renderer of KSA lays them): the boundaries sit at the length times the square of the step share, so the
                            // steps are short next to the sample, where most of the self-shadow is, and grow toward the sun. Each sample stands for its whole step and reads the noise at the
                            // mip of that step. The stretch from the view sample to the first one is the trapezoid from the density of the view sample, which is already known.
                            float stepUnit = Ls / float(sunSamples * sunSamples);
                            float firstDist = stepUnit * lightJit;
                            dl = 0.5 * firstDist * den;
                            for (int j = 0; j < sunSamples; j++)
                            {
                                float stepW = stepUnit * float(2 * j + 1);
                                float tj = stepUnit * float(j * j) + stepW * lightJit;
                                float sampleWeight = j == 0 ? stepW - 0.5 * firstDist : stepW;
                                float pr2, r2, np2, g2, sampleRadius;
                                dl += sampleWeight * Density(p + sunL * tj, pr2, r2, np2, g2, sampleRadius, true, false, -1.0, stepW);
                            }
                            lightJit = frac(lightJit + 0.61803398875);      // the next dithered offset (every light march gets its own)
                        }
                        // THE SMOKE FARTHER TOWARD THE SUN than this march reaches (the rest of the trail, another vessel's trail): from the shadow maps, read from the end of the march on
                        // so the stretch the march has just covered is not counted twice
                        [branch] if (sampleSun && _TrSmOn > 0.5 && _TrSmFar > 0.0)
                            dl += _TrSmFar * TrailMapTau(mul(p, R) + _TrAnchorW.xyz + sunWorld * Ls);
                        dl *= _TrLook4.x * lerp(1.0, TRAIL_SHADE, broad);      // the light is scattered forward and around: it goes much deeper than the extinction of the view ray says
                        float edge = lerp(_TrLook2.z, 1.0, saturate(prof));              // the dark edge: the rim gets little of the multiple scattering
                        // how much of the sun gets here: the direct beam (beer) and the multiple scattering (softer, goes deeper), the rim gets little of the latter (the dark edge);
                        // the forward lobe adds a silver lining when the smoke is between the eye and the sun
                        float sunReach = lerp(exp(-dl), BeerMS(dl) * edge, 0.55);
                        float scat = sunReach * (1.0 + 6.0 * directPh);
                        float skyF = saturate(0.5 + 0.5 * dot(-d, upL));
                        float3 amb = lerp(_TrAmbGnd.rgb, _TrAmbSky.rgb, skyF);
                        float occ = BeerMS(prof * 3.0);
                        // the colour from the palette of the old trail (the shadow colour and the colour of the sun at the smoke's place), by how lit the sample is:
                        // the same smoke, so the two read as one; the floor of the light is the ambient setting, the inside of the smoke gets less of it
                        // the sky light is blocked by the smoke ABOVE: undersides and valleys are darker, tops are bright (shading that does not need the sun at the side)
                        float dlu = 0.0;
                        // Physical lighting uses sky ambient directly: this occlusion is only consumed by the palette path.
                        [branch] if (sampleSky && (any(skyMask != 0u) || _TrDebug > 1.5))
                        {
                        #if !defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                        FindLightCapsules(p, upL, Ls * 0.4, skyMask);
                        #endif
                        for (int ju = 0; ju < 2; ju++)
                        {
                            float tu = Ls * 0.4 * (ju + 0.5) / 2.0;
                            float pu, ru, nu, gu, sampleRadius;
                            dlu += Density(p + upL * tu, pu, ru, nu, gu, sampleRadius, true, false, -1.0, Ls * 0.2) * (Ls * 0.4 / 2.0);
                        }
                        }
                        float skyOcc = exp(-dlu * _TrLook4.x);
                        float litness = lerp(_TrLook2.y, 1.0, pow(saturate(_TrLook2.x * scat * day * _TrLook3.w), _TrLook4.y));
                        litness *= lerp(0.72, 1.0, occ);
                        litness *= lerp(1.0, lerp(0.6, 1.0, skyOcc), _TrLook4.w);
                        float3 shadowTint = lerp(_TrShadowC.rgb, _TrShadowC.rgb * amb / max(dot(amb, float3(0.33, 0.33, 0.33)), 0.05), 0.35);
                        float3 lit = lerp(shadowTint, _TrSunC.rgb, saturate(litness));
                        if (TRAIL_PHYSICAL > 0.5)
                        {
                            // PHYSICAL LIGHT (the model of cloud renderers): the sun reaching this point through the smoke toward it, scattered toward the eye -
                            // a narrow forward lobe for the direct beam (exp) and a broad lobe for the light scattered many times (BeerMS: it goes deep, the
                            // smoke is soft and bright inside), the latter weaker at the rim (dark edge); PLUS the sky, blocked by the smoke around the point
                            // (the core gets less than the rim). The colours are the sun's and the sky's at the place of the smoke (Scatterer).
                            // the noise is part of the depth: the crest of every lobe is a rim of its own, so the lobes shade each other
                            float edgeK = lerp(max(_TrKsa.w, TRAIL_RIM * broad), 1.0, smoothstep(0.0, 1.0, saturate(prof + nprof)));
                            // An unresolved density peak should still receive broad scattered light.
                            float directT = exp(-dl);
                            // LOOKING TOWARD THE SUN the eye sees the shaded side: the flat sky light there drowned the shape of the billows. Only in this view
                            // the sun scattered deep gets through and the sky is dimmed where the sun is blocked; from the side and with the sun behind nothing changes.
                            float back = smoothstep(-0.1, 0.7, dot(d, sunL));
                            float sc = directT * directPh + (BeerMS(dl) + 0.5 * back * BeerMS(dl * 0.2)) * indirectPh * edgeK;          // dl: the depth the light feels (self-shadow depth setting)
                            float3 skyAmb = _TrAmbSky.rgb;
                            float skyL = dot(skyAmb, float3(0.3333, 0.3333, 0.3333));
                            skyAmb = max(lerp(float3(skyL, skyL, skyL), skyAmb, 1.5), 0.0);      // the shadows take the blue of the sky: with less of it steam looked like brown dust
                            sunCol = lerp(sunCol, dot(sunCol, float3(0.3, 0.6, 0.1)), 0.5);      // the eye takes sunlit steam for white even at a low sun
                            // the clouds of EVE above the smoke: the sun through them (the sky light dims a little under a cloud deck too)
                            float cloudT = EveCloudLight(mul(transpose(R), p) + _TrAnchorW.xyz, normalize(mul(transpose(R), sunL)));
                            // Broad sky light follows the smooth profile, not individual
                            // noise peaks that were producing bright and dark patches.
                            float skyDepth = prof * lerp(6.0, TRAIL_SKY_DEPTH, broad);             // at 3 the valleys between the lobes were as bright as their crests
                            // Under a cloud the smoke is grey, never black (KSP draws in gamma space: a small value is black on the screen): the cloud scatters
                            // part of the sun down, and the sky light stays for the most part
                            lit = sunCol * (sc * _TrKsa.y * lerp(1.0, TRAIL_SUN, broad) * day * lerp(0.15, 1.0, cloudT)) + skyAmb * (lerp(1.0 - lerp(0.55, TRAIL_BACK, broad) * back, 1.0, BeerMS(dl)) * BeerMS(skyDepth) * _TrKsa.z * lerp(0.7, 1.0, cloudT)) * max(1.0 + broad * TRAIL_NOOK * (lobe - 0.45), 0.4);
                        }
                        lit *= _TrTint.rgb;
                        [branch] if (max(lamps.r, lamps.g) > 0.0)
                        {
                            // the lobes shade each other from the flame too: without that its light lay flat over all of them
                            float dlLamp = 0.0;
                            [branch] if (sampleLamps && any(skyMask != 0u))
                            {
                                #if defined(RPT_TRAIL_PHYSICAL_SINGLE_BLOCK)
                                float lampEntry, lampExit;
                                gSunSegments = SegmentsOnRay(p, lampL, 0.0, lampReach, lampEntry, lampExit);
                                #else
                                FindLightCapsules(p, lampL, lampReach, skyMask);
                                #endif
                                for (int jl = 0; jl < 2; jl++)
                                {
                                    float pl, rl, nl, gl, sampleRadius;
                                    dlLamp += Density(p + lampL * (lampReach * (jl + lightJit) * 0.5), pl, rl, nl, gl, sampleRadius, true, false, -1.0, lampReach * 0.5) * (lampReach * 0.5);
                                }
                                dlLamp *= _TrLook4.x;
                            }
                            lamps *= 1.1 * lerp(0.4, 1.0, BeerMS(prof * 3.0));                     // the rim gets more of it than the core
                            lamps *= lerp(exp(-dlLamp), BeerMS(dlLamp), 0.8) * lerp(1.0, 0.2, day);      // next to the sun a flame lights little: in full it washed the lobes out
                            // a lamp can be 10 strong. Each colour fills up by itself, as on film: orange far from the flame, golden next to it (all three scaled
                            // alike it was a dull brown at night); the limit of 2.6 before that keeps the strongest from turning white
                            lamps *= 2.6 / (2.6 + max(lamps.r, max(lamps.g, lamps.b)));
                            lit += 1.5 * (1.0 - exp(-lamps));
                        }
                        litCache = lit; dlCache = dl;
                        }
                        float3 lit = litCache; float dl = dlCache;
                        // THE SUN SHINING THROUGH: toward the sun the thin parts (edges, wisps) pass the beam on and glow, brighter than the sunlit surface (not clamped:
                        // it is a light, not an albedo); the beam keeps the colour of the sun (red at a low sun) and dies in the thick parts (exp(-depth))
                        lit += sunCol * (exp(-dl * 1.6) * directPh * _TrLook5.x * day) * (1.0 - TRAIL_PHYSICAL);      // (the physical light has its own direct lobe)
                        float stepT = exp(-den * stretch);
                        float a = 1.0 - stepT;
                        // THE HOT EXHAUST GLOWS: light ADDED to the lit smoke, white-hot out of the flame and a warm cast further on. It never takes the place of the smoke's own
                        // light: orange mixed into the grey of unlit smoke read as sand. The edge and the crests of the lobes, which meet the air, cool first
                        float h2 = 0.0, sunless = 0.35;
                        float3 glow = float3(0.0, 0.0, 0.0);
                        [branch] if (heat > 0.001 && _TrGlow > 0.0)
                        {
                            float hot = saturate(1.2 * heat - 0.5 * lobe - 0.25 * (1.0 - saturate(prof * 2.0)));
                            glow = lerp(float3(0.55, 0.20, 0.05), float3(1.3, 1.05, 0.75), smoothstep(0.35, 0.95, hot)) * smoothstep(0.0, 0.7, hot) * _TrGlow;
                        }
                        // negative heat = the fire that a flame trench of a pad throws out: it has a colour of its own and breaks up into tongues at its end (the air
                        // cools it unevenly), and it burns even with the glow at the nozzle switched off
                        [branch] if (heat < 0.0)
                        {
                            float hot = saturate(0.7 - 1.1 * heat - 1.7 * lobe) * saturate(-6.0 * heat);
                            h2 = smoothstep(0.35 * day, 0.5 + 0.35 * day, hot); sunless = 0.95;      // next to sunlit steam the dying fire is not seen: it was a mustard stain
                            glow = lerp(float3(1.3, 0.62, 0.04), float3(2.7, 1.05, 0.17), hot * hot) * h2; glow = lerp(glow, 2.0 * glow + 0.24 * glow.r, day);      // orange where it dies, yellow at the opening. With less green it is a neon red at night
                        }
                        // hot gas scatters little sunlight (it is a thin, glowing gas, not yet soot and droplets): the glow takes over, the colour stays orange
                        // SOOT absorbs: the dark smoke of a fuel-rich engine returns less of the light that reaches it (the glow of the hot gas is its own light)
                        float3 dL = T * a * (lit * (1.0 - sunless * h2) * (1.0 - _TrSootDark * saturate(soot)) + glow);      // 0.85 left the hot gas next to the nozzle nearly black where its glow is weak
                        L += dL;
                        float wgt = T * a;
                        distAcc += tt * wgt; distW += wgt; dispAcc += wgt * pdisp;
                        dbgA += wgt * (_TrDebug > 3.5 ? saturate(dl * 0.3) : dot(litCache, float3(0.33, 0.33, 0.33))); dbgB += wgt;
                        T *= stepT;
                    }
                    else litTick = 0;                          // a gap in the gas: no light is carried across it
                    tt += advance;
                }
                // a ray that was stopped lets nothing through: the last 2 % of a flame many times brighter than white shone through the thickest smoke
                if (T < 0.02) { L /= 1.0 - T; T = 0.0; }
                [branch] if (_TrAerial.y > 0.0 && distW > 0.0)
                    L = ApplyTrailAerial(L, 1.0 - T, Ow, Dw, distAcc / distW);

                float3 Lc = L * _TrLook2.w;
                Lc = Lc / (1.0 + 0.12 * max(Lc - 1.0, 0.0));
                // FILM CURVE (physical light): the light is linear and goes far above 1 on the sunlit side; written as it was, the whole plume clipped to flat white.
                // The curve (the common ACES fit) keeps the highlights apart, the gamma brings the shadows back to what a screen shows. On the colour, not on the premultiplied one.
                [branch] if (TRAIL_PHYSICAL > 0.5 && _TrTone.x > 0.0)
                {
                    float op = max(1.0 - T, 1e-4);
                    float3 c = Lc / op * _TrTone.x;
                    c = saturate(c * (2.51 * c + 0.03) / (c * (2.43 * c + 0.59) + 0.14));
                    float dayPix; float3 unused;
                    SunAt(o + d * (distW > 1e-4 ? distAcc / distW : tmin), R, sunWorld, dayTrail, dayPix, unused);
                    Lc = lerp(Lc, pow(c, 1.0 / max(_TrTone.y, 1.0)) * op, dayPix);      // by day only: the lamps and the flame at night keep their look
                }
                // MOTION VECTORS for the temporal upscaling: the density-weighted point of the smoke on this pixel and where it was a frame ago (it moved with the growth of the
                // capsules), weighted like the distance (the resolve divides by the weight)
                float2 motionUv = float2(0.0, 0.0);
                if (_TrMotionEnabled > 0.5 && distW > 1e-4)
                {
                    float3 avgL = o + d * (distAcc / distW);
                    float3 dispL = dispAcc / distW;
                    float3x3 Ri = transpose(R);
                    motionUv = ScreenStep(mul(Ri, avgL) + _TrAnchorW.xyz, mul(Ri, avgL + dispL) + _TrAnchorW.xyz) * distW;
                }
                fo.aux = float4(distAcc, distW, motionUv);
                if (_TrCostView > 0.5)
                {
                    fo.col = fixed4(saturate(float3(iters / 250.0, gCandidateTests / 2500.0, gNoiseEvaluations / 400.0)), 1.0);
                    return fo;
                }
                if (_TrDebug > 4.5) { fo.col = fixed4(iters / 60.0, denseN / 30.0, 0.0, 1.0); return fo; }        // the cost: red = all steps / 60, green = dense steps / 30
                if (_TrDebug > 2.5) { float dv = dbgB > 0.0 ? dbgA / dbgB : 0.0; fo.col = fixed4(dv, dv, dv, 1.0 - T); return fo; }
                fo.col = fixed4(Lc, 1.0 - T);
                return fo;
            }
            ENDCG
        }

        // THE SHADOW THE TRAIL CASTS ON THE SCENE (pass 1, drawn by HalfResSmokeRenderer.BuildShadowCast with the same property block): for every pixel of the scene inside
        // the rectangle where a shadow can fall the position is rebuilt from the depth, and a ray toward the sun is walked through the capsules (only the coarse profile, no noise:
        // a shadow is soft); the more smoke the sun ray crosses, the darker the picture there. Most pixels miss every bounding sphere and leave at once.
        Pass
        {
            Name "TrailShadowCast"
            Blend DstColor Zero
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vertS
            #pragma fragment fragS
            #include "UnityCG.cginc"

            sampler2D_float _CameraDepthTexture;
            float4 _SmokeSunDir;
            float4 _SmokeUpDir;
            StructuredBuffer<float4> _TrSeg;
            StructuredBuffer<float4> _TrChunk;
            StructuredBuffer<float4> _TrBlock;
            int _TrSegCount, _TrChunkCount, _TrBlockCount;
            float4 _TrAnchorW;
            float4x4 _TrW2L;
            float4 _TrLook;
            float4 _CastRect;
            float _ShadowCastStrength;
            float _ShadowCastFloor;
            float _ShadowCastDensity;
            int _ShadowCastSteps;
            float _ShadowCastDistance;
            float _TrShadowOn;             // 0 = this trail casts no shadow on the scene (its own switch, next to the global strength)
            float _TrShadowDbg;            // > 0.5: developer test - tints the whole cast rectangle blue (the pass reaches the screen, whatever the shadow computes)

            struct appdata { float4 vertex : POSITION; };
            struct v2fS { float4 pos : SV_POSITION; float4 scr : TEXCOORD0; float3 ray : TEXCOORD1; };

            v2fS vertS (appdata v)
            {
                v2fS o;
                float2 ndc = lerp(_CastRect.xy, _CastRect.zw, v.vertex.xy * 0.5 + 0.5);
                o.pos = float4(ndc, UNITY_NEAR_CLIP_VALUE, 1.0);
                o.scr = ComputeScreenPos(o.pos);
                o.ray = float3((ndc.x + UNITY_MATRIX_P._m02) / UNITY_MATRIX_P._m00,
                               (ndc.y + UNITY_MATRIX_P._m12) / UNITY_MATRIX_P._m11, -1.0);
                return o;
            }

            bool RaySphereS(float3 o, float3 d, float4 s, out float t0, out float t1)
            {
                float3 oc = o - s.xyz;
                float b = dot(oc, d);
                float c = dot(oc, oc) - s.w * s.w;
                float disc = b * b - c;
                t0 = 0.0; t1 = 0.0;
                if (disc < 0.0) return false;
                float sq = sqrt(disc);
                t0 = -b - sq; t1 = -b + sq;
                return t1 > 0.0;
            }

            // the coarse density of the smoke at a point (the profile of the capsules, no noise) and the distance to the nearest bound (for the step)
            float CoarseDensity(float3 p, uint2 blockMask, out float gap, out float radius)
            {
                float best = 0.0, parcelDensity = 0.0;
                gap = 1e9; radius = 1e9;
                while (any(blockMask != 0u))
                {
                    int b = PopBlock(blockMask);
                    float4 bs = _TrBlock[b];
                    float3 bd = p - bs.xyz;
                    if (dot(bd, bd) > bs.w * bs.w) { gap = min(gap, sqrt(dot(bd, bd)) - bs.w); continue; }
                    for (int c = b * 8; c < b * 8 + 8 && c < _TrChunkCount; c++)
                    {
                        float4 cs = _TrChunk[c];
                        float3 cd = p - cs.xyz;
                        if (dot(cd, cd) > cs.w * cs.w) { gap = min(gap, sqrt(dot(cd, cd)) - cs.w); continue; }
                        for (int s = c * 8; s < c * 8 + 8 && s < _TrSegCount; s++)
                        {
                            float4 A = _TrSeg[s * TR_SEG_STRIDE], B = _TrSeg[s * TR_SEG_STRIDE + 1], M = _TrSeg[s * TR_SEG_STRIDE + 2];
                            float3 ab = B.xyz - A.xyz;
                            float l2 = dot(ab, ab);
                            float3 pa = p - A.xyz;
                            if (max(M.x, M.y) <= 0.0) continue;
                            float h = (l2 > 1e-6 ? saturate(dot(pa, ab) / l2) : (B.w > A.w ? 1.0 : 0.0));
                            float3 q = pa - ab * h;
                            float r = lerp(A.w, B.w, h) * 0.85;
                            float d2 = dot(q, q);
                            if (d2 >= r * r) { gap = min(gap, max(0.0, sqrt(d2) - max(A.w, B.w) * 0.85)); continue; }
                            // At the faded end of an active segment the density can
                            // be zero even though the ray is already inside its bound.
                            gap = 0.0;
                            radius = min(radius, r);
                            float pr = (1.0 - sqrt(d2) / r) * lerp(M.x, M.y, h);
                            float4 H = _TrSeg[s * TR_SEG_STRIDE + 3];
                            float density = saturate(pr * 2.2) * M.z * lerp(H.z, H.w, h) * _TrLook.x / max(r, 0.5);
                            if (M.w > 3.0)
                                parcelDensity += ParcelKernel(pa, ab, l2, r) * M.x * M.z * H.z * _TrLook.x / max(r, 0.5);
                            else best = max(best, density);
                        }
                    }
                }
                return max(best, parcelDensity);
            }

            float IGNs(float2 p) { return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715)))); }

            fixed4 fragS (v2fS i) : SV_Target
            {
                if (_TrShadowOn < 0.5) return fixed4(1, 1, 1, 1);
                if (_TrShadowDbg > 0.5) return fixed4(0.45, 0.65, 1.0, 1.0);
                float2 uv = i.scr.xy / i.scr.w;
                float raw = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                float4 zb = _ZBufferParams;
                if (1.0 / (zb.x * raw + zb.y) > 0.999) return fixed4(1, 1, 1, 1);          // Linear01Depth: the sky
                float eye = 1.0 / (zb.z * raw + zb.w);                                      // LinearEyeDepth
                float3 viewDir = i.ray / max(-i.ray.z, 1e-6);
                float3 worldDir = mul((float3x3)UNITY_MATRIX_I_V, viewDir);
                float3 worldPos = _WorldSpaceCameraPos + worldDir * eye;

                float3 sunW = dot(_SmokeSunDir.xyz, _SmokeSunDir.xyz) > 0.0001 ? normalize(_SmokeSunDir.xyz) : normalize(float3(0.3, 0.8, 0.4));
                if (dot(sunW, _SmokeUpDir.xyz) < -0.05) return fixed4(1, 1, 1, 1);          // the sun is down

                // THE SHADOW MAPS (when they were built this frame): one read of the column of air between the point and the sun - the same numbers the smoke itself is lit with
                if (_TrSmOn > 0.5)
                {
                    float tauMap = TrailMapTau(worldPos + sunW * 0.3);
                    float trMap = exp(-tauMap * 0.25 * max(_ShadowCastDensity, 0.05) * 2.0);
                    float shadeMap = lerp(1.0, max(trMap, _ShadowCastFloor), _ShadowCastStrength);
                    return fixed4(shadeMap, shadeMap, shadeMap, 1.0);
                }

                float3x3 R = (float3x3)_TrW2L;
                float3 o = mul(R, worldPos + sunW * 0.3 - _TrAnchorW.xyz);
                float3 d = normalize(mul(R, sunW));

                uint2 mask = uint2(0, 0);
                float tmin = 1e9, tmax = 0.0;
                uint2 rayCandidates = TrailRayCandidates(o, d, _ShadowCastDistance, _TrBlockCount);
                while (any(rayCandidates != 0u))
                {
                    int b = PopBlock(rayCandidates);
                    float t0, t1;
                    if (RaySphereS(o, d, _TrBlock[b], t0, t1))
                    {
                        if (b < 32) mask.x |= (1u << b); else mask.y |= (1u << (b - 32));
                        tmin = min(tmin, max(t0, 0.0)); tmax = max(tmax, t1);
                    }
                }
                tmax = min(tmax, _ShadowCastDistance);
                if (tmax <= tmin) return fixed4(1, 1, 1, 1);

                float tau = 0.0;
                float t = tmin + 0.1 * IGNs(i.pos.xy);
                int maxIter = max(_ShadowCastSteps * 3, 12);
                [loop]
                for (int k = 0; k < maxIter; k++)
                {
                    if (t >= tmax || tau > 4.0) break;
                    float gap, radius;
                    float dens = CoarseDensity(o + d * t, mask, gap, radius);
                    float stepL = dens > 0.0 ? clamp(radius * 0.4, 0.15, 25.0) : clamp(gap * 0.85, 0.15, 400.0);
                    stepL = min(stepL, tmax - t);
                    if (dens > 0.0) tau += dens * stepL;
                    t += stepL;
                }
                float transmittance = exp(-tau * 0.25 * max(_ShadowCastDensity, 0.05) * 2.0);
                float shade = lerp(1.0, max(transmittance, _ShadowCastFloor), _ShadowCastStrength);
                return fixed4(shade, shade, shade, 1.0);
            }
            ENDCG
        }

        // CALIBRATION (developer tool, pass 2): the cloud light EVE's volume gives at the ground for every pixel (the view ray against a sphere of the planet's
        // radius, _TrEveCalib.x), as grey - laid over the screen it is compared with the shadows EVE's clouds cast on the terrain to find the mapping.
        Pass
        {
            Name "EveCalib"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vertC
            #pragma fragment fragC
            #include "UnityCG.cginc"
            float4 _SmokeSunDir;
            float4 _TrEveCalib;          // x = ground radius, y = opacity of the overlay

            struct appdata { float4 vertex : POSITION; };
            struct v2fC { float4 pos : SV_POSITION; float3 ray : TEXCOORD0; };

            v2fC vertC (appdata v)
            {
                v2fC o;
                float2 ndc = v.vertex.xy * 2.0 - 1.0;
                o.pos = float4(v.vertex.xy * 2.0 - 1.0, UNITY_NEAR_CLIP_VALUE, 1.0);
                o.ray = float3((ndc.x + UNITY_MATRIX_P._m02) / UNITY_MATRIX_P._m00, (ndc.y + UNITY_MATRIX_P._m12) / UNITY_MATRIX_P._m11, -1.0);
                return o;
            }

            fixed4 fragC (v2fC i) : SV_Target
            {
                float3 dir = normalize(mul((float3x3)UNITY_MATRIX_I_V, i.ray));
                float3 o = _WorldSpaceCameraPos;
                float3 oc = o - _TrEve.yzw;
                float b = dot(oc, dir);
                float q = dot(oc, oc) - _TrEveCalib.x * _TrEveCalib.x;
                float disc = b * b - q;
                if (disc < 0.0) return fixed4(0, 0, 0, 0);
                float t = -b - sqrt(disc);
                if (t < 0.0) return fixed4(0, 0, 0, 0);
                float3 g = o + dir * t;
                float3 sunW = normalize(_SmokeSunDir.xyz);
                float v = EveCloudLight(g, sunW);
                // _TrEveCalib.y > 0.5: the in-game overlay - red where our cloud shadow falls (compare with the real shadows on the ground); else the grey value
                if (_TrEveCalib.y > 0.5) return fixed4(1.0, 0.1, 0.05, (1.0 - v) * 0.75);
                return fixed4(v, v, v, 1);
            }
            ENDCG
        }

        // THE TRAIL SHADOW MAP (pass 3, drawn by TrailShadowMaps with DrawProcedural: one instance per capsule, 6 vertices, into one cascade at a time).
        // The capsule is drawn as the quad that covers its projection along the sun; every texel in it gets the exact chord of the capsule (a cone with round caps =
        // the hull of its two end spheres) along the sun direction: the entry and the exit depth and the mean extinction on that chord. MAX blending (see the header
        // of the map functions above) keeps the strongest extinction and the widest span per texel.
        Pass
        {
            Name "TrailShadowMap"
            Blend One One
            BlendOp Max
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vertM
            #pragma fragment fragM
            #include "UnityCG.cginc"

            StructuredBuffer<float4> _TrSeg;       // 4 per segment: see the main pass
            int _TrSegCount;
            float4 _TrAnchorW;
            float4x4 _TrW2L;
            float4 _TrLook;                        // x = the column of smoke K
            float4 _TrSmCur;                       // the cascade being drawn: x, y = the centre in the lateral plane (m from the camera), z = half extent (m), w = texels per side

            struct v2fM
            {
                float4 pos : SV_POSITION;
                float2 T : TEXCOORD0;                          // the lateral position of this fragment, metres from the centre of the cascade
                nointerpolation float4 a : TEXCOORD1;          // lateral x, y, depth, radius of the first end
                nointerpolation float4 b : TEXCOORD2;          // the same for the second end
                nointerpolation float4 m : TEXCOORD3;          // fade at the ends, density multiplier at the ends (heat is not needed)
                nointerpolation float4 k : TEXCOORD4;          // x = the real radius over the drawn radius (squared: what a thin capsule keeps of its weight), y = density of the capsule
            };

            v2fM vertM (uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                v2fM o;
                o.pos = float4(2.0, 2.0, 0.5, 1.0);
                o.T = float2(0.0, 0.0);
                o.a = float4(0.0, 0.0, 0.0, 0.0); o.b = o.a; o.m = o.a; o.k = o.a;
                if ((int)iid >= _TrSegCount) return o;

                float4 A = _TrSeg[iid * TR_SEG_STRIDE], B = _TrSeg[iid * TR_SEG_STRIDE + 1], M = _TrSeg[iid * TR_SEG_STRIDE + 2], H = _TrSeg[iid * TR_SEG_STRIDE + 3];
                if (max(M.x, M.y) <= 0.0) return o;

                float3 wa = mul(A.xyz, (float3x3)_TrW2L) + _TrAnchorW.xyz - _TrSmCam.xyz;
                float3 wb = mul(B.xyz, (float3x3)_TrW2L) + _TrAnchorW.xyz - _TrSmCam.xyz;
                float2 a2 = float2(dot(wa, _TrSmEx.xyz), dot(wa, _TrSmEy.xyz)) - _TrSmCur.xy;
                float2 b2 = float2(dot(wb, _TrSmEx.xyz), dot(wb, _TrSmEy.xyz)) - _TrSmCur.xy;
                float texel = 2.0 * _TrSmCur.z / _TrSmCur.w;
                // a capsule thinner than a texel would fall between the texel centres: it is drawn at least 0.75 texel wide and keeps its weight (x radius squared)
                float minR = 0.75 * texel;
                float ra = max(A.w * 0.85, minR), rb = max(B.w * 0.85, minR);
                float rmax = max(ra, rb) + texel;
                float2 e = b2 - a2;
                float len = length(e);
                float2 dir = len > 1e-3 ? e / len : float2(1.0, 0.0);
                float2 nrm = float2(-dir.y, dir.x);
                uint corners[6] = { 0, 1, 2, 2, 1, 3 };
                uint c = corners[vid];
                float2 p = ((c & 1u) != 0u ? b2 + dir * rmax : a2 - dir * rmax) + nrm * ((c & 2u) != 0u ? rmax : -rmax);
                float2 ndc = p / _TrSmCur.z;
                // a render texture starts at the top on this platform: the lateral y grows downward in the texture, the same as the lookup reads it
                #if UNITY_UV_STARTS_AT_TOP
                ndc.y = -ndc.y;
                #endif
                o.pos = float4(ndc, 0.5, 1.0);
                o.T = p;
                o.a = float4(a2, dot(wa, _TrSmEz.xyz) + kSmBias, ra);
                o.b = float4(b2, dot(wb, _TrSmEz.xyz) + kSmBias, rb);
                o.m = float4(M.x, M.y, H.z, H.w);
                float wr = max(A.w * 0.85, 1e-3), wr2 = max(B.w * 0.85, 1e-3);
                o.k = float4(saturate(min(wr / ra, wr2 / rb)), M.z, 0.0, 0.0);
                return o;
            }

            float4 fragM (v2fM i) : SV_Target
            {
                float2 T = i.T;
                float ra = i.a.w, rb = i.b.w;
                float2 e = i.b.xy - i.a.xy;
                float2 w0 = i.a.xy - T;
                float dr = rb - ra;
                float aa = dot(e, e) - dr * dr;
                float bb = dot(w0, e) - ra * dr;
                float cc = dot(w0, w0) - ra * ra;
                float cd = i.b.z - i.a.z;
                float disc = bb * bb - aa * cc;

                // the part of the axis (0..1) whose sphere reaches the column: f(h) <= 0. It is one stretch (the spheres are nested or the quadratic is convex), so its
                // ends are among 0, 1 and the roots. f is the squared lateral distance to the centre minus the squared radius.
                float4 cand = float4(0.0, 1.0, 0.0, 1.0);
                if (abs(aa) > 1e-6)
                {
                    if (disc >= 0.0)
                    {
                        float sq = sqrt(disc);
                        cand.zw = saturate(float2(-bb - sq, -bb + sq) / aa);
                    }
                }
                else if (abs(bb) > 1e-9) cand.z = cand.w = saturate(-cc / (2.0 * bb));
                float tol = 1e-4 * (ra + rb) * (ra + rb) + 1e-6;
                float hl = 2.0, hu = -1.0;
                [unroll] for (int q = 0; q < 4; q++)
                {
                    float h = cand[q];
                    float fh = (aa * h + 2.0 * bb) * h + cc;
                    if (fh <= tol) { hl = min(hl, h); hu = max(hu, h); }
                }
                if (hl > hu) discard;

                // the entry and the exit: the extremes of centre depth -/+ half chord over that stretch are at its ends or where the derivative vanishes
                // (checked against a dense sampling of the spheres: the error is a tenth of a millimetre)
                float k = aa + cd * cd;
                float ak = aa * k;
                float2 stat = float2(hl, hu);
                if (abs(ak) > 1e-9)
                {
                    float inner = bb * bb * k * k - ak * (bb * bb + cd * cd * cc);
                    if (inner >= 0.0) stat = (-bb * k + float2(-1.0, 1.0) * sqrt(inner)) / ak;
                }
                else
                {
                    float b2q = 2.0 * bb * k;
                    if (abs(b2q) > 1e-9) stat = float2(-(bb * bb + cd * cd * cc) / b2q, hl);
                }
                float4 hs = clamp(float4(hl, hu, stat), hl, hu);
                float lo = 1e30, hi = -1e30;
                [unroll] for (int j = 0; j < 4; j++)
                {
                    float h = hs[j];
                    float w = sqrt(max(-((aa * h + 2.0 * bb) * h + cc), 0.0));
                    float s = i.a.z + h * cd;
                    lo = min(lo, s - w);
                    hi = max(hi, s + w);
                }

                // the weight of the chord: the column of smoke is the same at every radius (the same K / r density law as the view ray), falling to nothing at the rim
                float hm = 0.5 * (hl + hu);
                float rm = ra + hm * dr;
                float fm = (aa * hm + 2.0 * bb) * hm + cc;                    // lateral distance squared minus radius squared at the middle of the stretch
                float nd2 = saturate(1.0 + fm / max(rm * rm, 1e-6));
                float fade = lerp(i.m.x, i.m.y, hm);
                float tau = 1.55 * _TrLook.x * i.k.y * lerp(i.m.z, i.m.w, hm) * saturate(fade) * (1.0 - nd2) * i.k.x * i.k.x;
                float span = max(hi - lo, 0.5);
                float sigma = tau / span;
                if (sigma <= 0.0) discard;
                return float4(sigma, 2.0 * kSmBias - lo, hi, 0.0);
            }
            ENDCG
        }

        // THE LIGHT MEASUREMENT (developer tool, pass 4, drawn by LightProbe): what EVE's light volume holds at given places, read with the SAME code the smoke uses,
        // next to the cloud shadow EVE itself has drawn there. Grid mode: one output pixel per place on the screen (position from the camera depth; drawn right
        // after EVE's shadow pass on the sun light); point mode: one pixel per point of _TrProbePoints. Three outputs, chosen by _TrProbeMode:
        //   0: direct value, "ambient" value read at the same place, "ambient" value read straight above, cover
        //   1: EVE's own shadow (read at uv), the same read upside down, height in the shell 0..1, the cloud light our smoke would get
        //   2: screen uv (grid) or index (points), -, distance from the camera, altitude (m)
        //   3: the place from the centre of the planet (m, world axes), to repeat the lookup offline on a copy of the volume
        Pass
        {
            Name "LightProbe"
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vertP
            #pragma fragment fragP
            #include "UnityCG.cginc"

            sampler2D_float _CameraDepthTexture;
            sampler2D EVEScreenSpaceShadows;
            float4 _TrProbePoints[64];
            float4 _TrProbeSun;            // xyz = toward the sun, w = radius of the planet
            float4 _TrProbeCam;            // world position of the camera
            float4 _TrProbeSize;           // size of the output in pixels
            float _TrProbeGrid, _TrProbeMode;
            float4x4 _TrProbeInvVP;

            float4 vertP (float4 vertex : POSITION) : SV_POSITION { return float4(vertex.xy * 2.0 - 1.0, UNITY_NEAR_CLIP_VALUE, 1.0); }

            float4 fragP (float4 pos : SV_POSITION) : SV_Target
            {
                float2 screenUv = pos.xy / _TrProbeSize.xy;
                float3 wp; float eve = -1.0, eveFlip = -1.0;
                if (_TrProbeGrid > 0.5)
                {
                    float raw = SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(screenUv, 0.0, 0.0));
                    #if UNITY_REVERSED_Z
                    if (raw <= 0.0) return float4(-1.0, -1.0, -1.0, -1.0);        // the sky
                    #else
                    if (raw >= 1.0) return float4(-1.0, -1.0, -1.0, -1.0);
                    #endif
                    // y of the clip position runs against the y of the depth texture (proved from a measurement in game: with it the other way round the
                    // distances were right and every ray was mirrored up-down - the foreground lay 5 km up, the horizon under the ground)
                    float4 h4 = mul(_TrProbeInvVP, float4(screenUv.x * 2.0 - 1.0, 1.0 - screenUv.y * 2.0, raw, 1.0));
                    wp = h4.xyz / h4.w;
                    eve = tex2Dlod(EVEScreenSpaceShadows, float4(screenUv, 0.0, 0.0)).r;
                    eveFlip = tex2Dlod(EVEScreenSpaceShadows, float4(screenUv.x, 1.0 - screenUv.y, 0.0, 0.0)).r;
                }
                else wp = _TrProbePoints[min((int)pos.x, 63)].xyz;

                float2 uv, uvUp; float h, cover, hUp, coverUp;
                EveVolumeCoord(EveShellPoint(wp, _TrProbeSun.xyz), uv, h, cover);
                EveVolumeCoord(EveShellPoint(wp, normalize(wp - _TrEve.yzw)), uvUp, hUp, coverUp);
                if (_TrProbeMode < 0.5)
                {
                    float direct = tex3Dlod(directLightVolume, float4(uv, clamp(h * 0.5, lightVolumeZClamp.x, lightVolumeZClamp.y), 0.0)).r;
                    float amb = tex3Dlod(directLightVolume, float4(uv, clamp(0.5 + h * 0.5, ambientVolumeZClamp.x, ambientVolumeZClamp.y), 0.0)).r;
                    float ambUp = tex3Dlod(directLightVolume, float4(uvUp, clamp(0.5 + hUp * 0.5, ambientVolumeZClamp.x, ambientVolumeZClamp.y), 0.0)).r;
                    return float4(direct, amb, ambUp, cover);
                }
                if (_TrProbeMode < 1.5) return float4(eve, eveFlip, h, EveCloudLight(wp, _TrProbeSun.xyz));
                if (_TrProbeMode < 2.5)
                    return float4(_TrProbeGrid > 0.5 ? screenUv : float2(floor(pos.x), 0.0), length(wp - _TrProbeCam.xyz),
                                  length(wp - _TrEve.yzw) - _TrProbeSun.w);
                return float4(wp - _TrEve.yzw, 1.0);
            }
            ENDCG
        }
    }
}
