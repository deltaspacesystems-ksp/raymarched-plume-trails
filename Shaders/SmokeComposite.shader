// Composites the half-resolution smoke buffer back onto the screen.
//
// A plain bilinear stretch would bleed smoke across geometry edges: a half-res texel
// straddling a silhouette holds a blend of "in front of the rocket" and "behind it", and
// smearing that over full-res pixels produces halos. Away from an edge the buffer is read
// with the plain bilinear filter. At an edge the four texels around the pixel are blended
// with weights = bilinear weight x similarity of the texel's scene depth to the pixel's own
// (a joint bilateral upsample): the texels on the pixel's side of the edge dominate, and the
// transition stays smooth. (Taking just the single nearest-depth texel made the silhouettes
// of the rocket and of the parts on the ground stair-stepped.)
//
// EVE's raymarched clouds are drawn into the scene BEFORE the smoke (they write no depth), so smoke that is behind a cloud would be laid over it. The final blit
// therefore multiplies the smoke by the transmittance of the cloud IN FRONT of it: the cloud's own transmittance along the ray (EVE publishes it, 1 = no
// cloud) raised to the share of the cloud deck that lies between the camera and the smoke (a thin shell at the altitude of the low clouds; its height is a setting).
Shader "RaymarchedPlumeTrails/SmokeComposite"
{
    Properties
    {
        _MainTex ("Half-res smoke", 2D) = "black" {}
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        // the source is already premultiplied (see SmokeVolume.shader), so the classic
        // over-operator is One / OneMinusSrcAlpha rather than SrcAlpha / OneMinusSrcAlpha
        Blend One OneMinusSrcAlpha

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        sampler2D_float _CameraDepthTexture;
        sampler2D_float _PlumeAux;   // x = sum(distance * weight), y = sum(weight): the smoke's own distance along the ray, per half-res texel

        // EVE's raymarched clouds (all set by EVE; _PlumeCloudOcc by HalfResSmokeRenderer: 0 = off - no clouds running, or the setting is 0)
        float _PlumeCloudOcc;
        sampler2D scattererReconstructedCloud;               // rgb = cloud colour, a = transmittance of the whole ray (1 = no cloud)
        float4 _PlumeCloudBand;                               // x, y = bottom and top of the cloud deck, from the planet centre
        float4 _SmokeBodyCentre;                              // xyz = planet centre (world), w = radius

        float SceneEyeDepth(float2 uv)
        {
            return min(LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)), 15000.0);
        }

        // How alike two scene depths must be to count as the same surface: the edge test below and the weights use the same tolerance.
        float DepthTolerance(float depth)
        {
            return max(0.2, depth * 0.03);
        }

        // The smoke for one full-resolution pixel. shift = how far the rays of the small picture went beside the middle of their texels (the jitter). sampleUv is the texel closest in depth (what the temporal resolve reads the smoke's own distance from).
        float4 SampleSmokeByDepth(float2 uv, float2 shift, out float2 sampleUv, out bool depthEdge)
        {
            float2 texel = abs(_MainTex_TexelSize.xy);
            float2 grid = (uv - shift) / texel - 0.5;
            float2 firstCenter = (floor(grid) + 0.5) * texel;
            float2 frac2 = grid - floor(grid);
            float targetDepth = SceneEyeDepth(uv);
            float tolerance = DepthTolerance(targetDepth);
            float nearDepth = targetDepth, farDepth = targetDepth;
            float bestDifference = 1e20, bestDistance = 1e20;
            float4 blended = float4(0, 0, 0, 0);
            float weightSum = 0.0;
            sampleUv = uv - shift;

            [unroll] for (int n = 0; n < 4; n++)
            {
                float2 offset = float2(n % 2, n / 2);
                float2 candidate = clamp(firstCenter + offset * texel, 0.5 * texel, 1.0 - 0.5 * texel);
                float depth = SceneEyeDepth(candidate + shift);
                nearDepth = min(nearDepth, depth);
                farDepth = max(farDepth, depth);
                float difference = abs(depth - targetDepth);
                float2 delta = (candidate + shift - uv) / texel;
                float distanceSquared = dot(delta, delta);
                if (difference < bestDifference || (difference == bestDifference && distanceSquared < bestDistance))
                {
                    bestDifference = difference;
                    bestDistance = distanceSquared;
                    sampleUv = candidate;
                }

                float2 bilinear = lerp(1.0 - frac2, frac2, offset);
                float relative = difference / tolerance;
                float weight = bilinear.x * bilinear.y / (1.0 + 16.0 * relative * relative);
                blended += weight * tex2D(_MainTex, candidate);
                weightSum += weight;
            }

            depthEdge = farDepth - nearDepth > tolerance;
            if (!depthEdge)
            {
                sampleUv = clamp((floor((uv - shift) / texel) + 0.5) * texel, 0.5 * texel, 1.0 - 0.5 * texel);
                return tex2D(_MainTex, uv - shift);
            }
            return blended / max(weightSum, 1e-5);
        }

        // How much of the ray (origin o, unit direction d, both relative to the planet centre) between 0 and tEnd lies inside the sphere of radius R
        float LengthInSphere(float3 o, float3 d, float R, float tEnd)
        {
            float b = dot(o, d), disc = b * b - (dot(o, o) - R * R);
            if (disc <= 0.0) return 0.0;
            float s = sqrt(disc);
            return max(min(-b + s, tEnd) - max(-b - s, 0.0), 0.0);
        }

        // The ray through a pixel: the unit direction in the world; depthToDistance turns an eye depth into the distance along it
        float3 PixelRay(float2 uv, out float depthToDistance)
        {
            float2 p11_22 = float2(unity_CameraProjection._11, unity_CameraProjection._22);
            float2 p13_23 = float2(unity_CameraProjection._13, unity_CameraProjection._23);
            float3 viewDir = normalize(float3((uv * 2.0 - 1.0 - p13_23) / p11_22, 1.0));      // unity_CameraToWorld looks along +z, unlike the view matrix
            depthToDistance = 1.0 / max(viewDir.z, 0.05);
            return mul((float3x3)unity_CameraToWorld, viewDir);
        }

        // The factor the smoke is multiplied by: the transmittance of the cloud between the camera and the smoke. The cloud is spread through the deck, so the share of
        // the deck in front of the smoke is the share of the ray's transmittance that lies in front of it (T = exp(-tau), T_front = T^share).
        float CloudInFront(float2 uv, float2 smokeUv)
        {
            float4 aux = tex2D(_PlumeAux, smokeUv);
            if (aux.y <= 1e-4) return 1.0;
            float smokeDist = aux.x / aux.y;

            float cloudT = clamp(tex2D(scattererReconstructedCloud, uv).a, 0.001, 1.0);
            if (cloudT > 0.995) return 1.0;

            float depthToDistance;
            float3 d = PixelRay(uv, depthToDistance);
            float3 o = _WorldSpaceCameraPos - _SmokeBodyCentre.xyz;
            // the cloud on this ray ends where the scene does (the terrain, a part), or runs on to the sky
            float sceneDist = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)) * depthToDistance;

            float total = LengthInSphere(o, d, _PlumeCloudBand.y, sceneDist) - LengthInSphere(o, d, _PlumeCloudBand.x, sceneDist);
            if (total < 1.0) return 1.0;
            float inFront = LengthInSphere(o, d, _PlumeCloudBand.y, smokeDist) - LengthInSphere(o, d, _PlumeCloudBand.x, smokeDist);
            return lerp(1.0, pow(cloudT, saturate(inFront / total)), _PlumeCloudOcc);
        }

        float _PlumeOpacity;      // global, set from HalfResSmokeRenderer: overall smoke opacity slider

        // The smoke as it is laid over the picture. cloud = what a cloud in front of it leaves of it
        float4 LaidSmoke(float2 uv, out float2 sampledUv, out float cloud)
        {
            sampledUv = uv;
            cloud = 1.0;
            bool depthEdge;
            float4 smoke;
            // The resolved history is already depth-aware and full size.
            [branch] if (all(_MainTex_TexelSize.zw == _ScreenParams.xy))
                smoke = tex2D(_MainTex, uv);
            else
                smoke = SampleSmokeByDepth(uv, 0.0, sampledUv, depthEdge);
            smoke *= _PlumeOpacity;
            if (_PlumeCloudOcc > 0.0 && smoke.a > 1e-4) cloud = CloudInFront(uv, sampledUv);
            return smoke * cloud;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 sampledUv;
                float cloud;
                return LaidSmoke(i.uv, sampledUv, cloud);
            }
            ENDCG
        }

        // ------------------------------------------------------------------
        // Pass 1: temporal resolve.
        //
        // Takes this frame's low-resolution smoke and blends it with the previous frame's
        // FULL-resolution result, reprojected to where each pixel was a frame ago. Because
        // the jitter moves the sample point every frame, the history accumulates detail
        // that no single low-resolution frame contains - that is the upscale.
        //
        // How far the smoke has moved on the screen is written by the volumes themselves
        // (ScreenStep, into a second target): smoke hangs in the air, a flame flies with its
        // engine. The scene depth would not do: the smoke is not a surface.
        // ------------------------------------------------------------------
        Pass
        {
            Blend Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragResolve
            #include "UnityCG.cginc"

            sampler2D _PlumeHistory;     // last frame's resolved result, full resolution
            float4 _PlumeHistory_TexelSize;
            float _PlumeHistoryValid;
            float4 _PlumeJitter;         // xy: where the rays of this frame went, in texels of the small picture
            float _PlumeFeedback;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            // Catmull-Rom (sharpness 0.5) in 5 taps: the history is resampled without the blur of a bilinear fetch (that blur, repeated every frame, softens the smoke)
            float4 SampleHistoryCR(float2 uv)
            {
                float2 dims = _PlumeHistory_TexelSize.zw, inv = _PlumeHistory_TexelSize.xy;
                float2 pos = dims * uv;
                float2 c = floor(pos - 0.5) + 0.5;
                float2 f = pos - c, f2 = f * f, f3 = f * f2;
                const float S = 0.5;
                float2 w0 = -S * f3 + 2.0 * S * f2 - S * f;
                float2 w1 = (2.0 - S) * f3 + (S - 3.0) * f2 + 1.0;
                float2 w2 = (S - 2.0) * f3 + (3.0 - 2.0 * S) * f2 + S * f;
                float2 w3 = S * f3 - S * f2;
                float2 w12 = w1 + w2;
                float2 tc12 = inv * (c + w2 / w12), tc0 = inv * (c - 1.0), tc3 = inv * (c + 2.0);
                float4 s0 = tex2D(_PlumeHistory, float2(tc12.x, tc0.y));
                float4 s1 = tex2D(_PlumeHistory, float2(tc0.x, tc12.y));
                float4 s2 = tex2D(_PlumeHistory, float2(tc12.x, tc12.y));
                float4 s3 = tex2D(_PlumeHistory, float2(tc3.x, tc12.y));
                float4 s4 = tex2D(_PlumeHistory, float2(tc12.x, tc3.y));
                float k0 = w12.x * w0.y, k1 = w0.x * w12.y, k2 = w12.x * w12.y, k3 = w3.x * w12.y, k4 = w12.x * w3.y;
                return (s0 * k0 + s1 * k1 + s2 * k2 + s3 * k3 + s4 * k4) / (k0 + k1 + k2 + k3 + k4);
            }

            float4 fragResolve(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 sampledUv;
                bool depthEdge;
                // read where its rays went: taken at the middle of the texels the smoke trembled with the jitter wherever the history is of no use (smoke that rushes by)
                float2 texel = abs(_MainTex_TexelSize.xy), shift = _PlumeJitter.xy * texel;
                float4 cur = SampleSmokeByDepth(uv, shift, sampledUv, depthEdge);
                // A moving rim can reject the entire history. Prefilter the coarse
                // grid there so individual dithered rays don't turn into dots.
                // Four bilinear taps give a tent filter at texel centres.
                [branch] if (!depthEdge && _MainTex_TexelSize.z < 0.65 * _ScreenParams.x)
                {
                    float2 p = uv - shift;
                    float2 h = texel * 0.5;
                    float4 smoothCur = 0.25 * (tex2D(_MainTex, p + h) + tex2D(_MainTex, p - h)
                        + tex2D(_MainTex, p + float2(h.x, -h.y)) + tex2D(_MainTex, p - float2(h.x, -h.y)));
                    if (smoothCur.a == 0.0 && cur.a == 0.0) return cur;
                    cur = lerp(cur, smoothCur, saturate(5.0 * abs(cur.a - smoothCur.a)));
                }
                if (_PlumeHistoryValid < 0.5) return cur;

                float2 base = (floor((uv - shift) / texel) + 0.5) * texel;

                // This ray met no smoke, so nothing says how it moved: the thickest smoke next to it lends its motion. Without it the rim of the smoke
                // had no history in every frame in which the jittered ray just missed it, and thin strands flickered.
                float4 aux = tex2D(_PlumeAux, sampledUv);
                [branch] if (aux.y <= 1e-4)
                {
                    [unroll] for (int n = 0; n < 9; n++)
                    {
                        float2 nearUv = base + float2(n % 3 - 1, n / 3 - 1) * texel;
                        float4 near_ = tex2Dlod(_PlumeAux, float4(nearUv, 0.0, 0.0));
                        if (near_.y > aux.y) aux = near_;
                    }
                }
                if (aux.y <= 1e-4) return cur;

                // 3x3 neighbourhood of the CURRENT frame, read at texel centres. History
                // is clamped into this range: anything the current frame does not support
                // (smoke that has moved on, an edge that has been uncovered) is thrown away
                // instead of smeared behind as a ghost.
                float4 nmin = cur, nmax = cur, m1 = float4(0, 0, 0, 0), m2 = float4(0, 0, 0, 0);
                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        float4 c = tex2D(_MainTex, base + float2(x, y) * texel);
                        nmin = min(nmin, c);
                        nmax = max(nmax, c);
                        m1 += c; m2 += c * c;
                    }
                }

                float2 uvPrev = uv + aux.zw / aux.y;
                if (any(uvPrev < 0.0) || any(uvPrev > 1.0)) return cur;

                float4 histRaw = SampleHistoryCR(uvPrev);
                // the history is kept inside mean +- 1.25 sigma of the 3x3 of the current frame (a statistical clamp: min/max alone lets a ghost through at the edge of
                // the range), then inside min / max so that no colour appears that the neighbourhood does not have
                float4 mean = m1 / 9.0;
                float4 sigma = sqrt(max(m2 / 9.0 - mean * mean, 0.0));
                float4 hist = clamp(histRaw, mean - 1.25 * sigma, mean + 1.25 * sigma);
                hist = clamp(hist, nmin, nmax);

                // Where the clamp had to move the history a long way it was describing
                // something else, so trust it less rather than only clipping it. Smoke that rushes past the camera is measured against this pixel alone: its old
                // edge is half transparent, which the neighbourhood of the new edge allows, and it stayed as a thin line beside it (fine detail is not seen at that speed)
                float rush = smoothstep(1.0, 4.0, length((uvPrev - uv) / texel));
                float miss = saturate(abs(histRaw.a - lerp(hist.a, cur.a, rush)) * lerp(4.0, 12.0, rush));
                // at a depth edge the history is used too (without it the edge pixels stay at the low resolution and alias), but less: what the pixel sees
                // there changes with the rocket's own motion
                float w = _PlumeFeedback * (1.0 - miss) * (depthEdge ? 0.5 : 1.0);
                return lerp(cur, hist, w);
            }
            ENDCG
        }

        // ------------------------------------------------------------------
        // Pass 2: an empty buffer for the flames (FlameOverlay), black or white and with the depth of the scene.
        // ------------------------------------------------------------------
        Pass
        {
            Blend Off
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            #pragma target 3.0

            float _PlumeFlameBack;

            float4 vert(float4 vertex : POSITION) : SV_POSITION
            {
                return float4(vertex.xy, 0.5, 1.0);
            }

            float4 fragDepth(float4 pos : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, pos.xy / _ScreenParams.xy);
                return _PlumeFlameBack;
            }
            ENDCG
        }

        // ------------------------------------------------------------------
        // Pass 3: gives a flame back what the smoke has covered of it although it is not behind it.
        //
        // The picture holds the flame F through the whole of the smoke, F * T. Only the share s of the smoke that lies in front of the flame may cover it:
        // F * T^s, so F * (T^s - T) is added. s = 1 (smoke well in front) changes nothing, s = 0 (flame in front of the smoke or inside it) shows all of the flame.
        // A flame that hides what is behind it (_PlumeFlameOver, the same flames over white) takes that much of the smoke behind it away again.
        // ------------------------------------------------------------------
        Pass
        {
            Blend One One

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment fragFlame
            #pragma target 3.0

            sampler2D _PlumeFlame, _PlumeFlameOver;
            float _PlumeFlameHides;
            float4 _PlumeAux_TexelSize;
            float4 _PlumeFlameFrom[8];     // xyz = nozzle from the camera, w = radius of the flame
            float4 _PlumeFlameTo[8];       // xyz = end of the flame from the camera
            float4 _PlumeFlameCover;       // x, y = the smoke begins to cover the flame / covers it wholly when it is nearer by so many radii, z = how many flames

            float4 fragFlame(v2f_img i) : SV_Target
            {
                float3 flame = tex2D(_PlumeFlame, i.uv).rgb;
                flame = min(max(flame, 0.0), 100.0);
                float hidden = 0.0;
                if (_PlumeFlameHides > 0.5) hidden = saturate(1.0 - dot(tex2D(_PlumeFlameOver, i.uv).rgb - tex2D(_PlumeFlame, i.uv).rgb, 1.0 / 3.0));
                if (dot(flame, 1.0) + hidden <= 1e-3) return 0.0;
                float2 sampledUv;
                float cloud;
                float4 smoke = LaidSmoke(i.uv, sampledUv, cloud);
                float through = saturate(1.0 - smoke.a);
                if (through > 0.999) return 0.0;

                // the distance of the smoke: blended over four texels, one alone carries the dither of this frame
                float2 texel = abs(_PlumeAux_TexelSize.xy);
                float2 grid = i.uv / texel - 0.5, first = (floor(grid) + 0.5) * texel, f = frac(grid);
                float2 aux = lerp(lerp(tex2D(_PlumeAux, first).xy, tex2D(_PlumeAux, first + float2(texel.x, 0.0)).xy, f.x),
                                  lerp(tex2D(_PlumeAux, first + float2(0.0, texel.y)).xy, tex2D(_PlumeAux, first + texel).xy, f.x), f.y);
                if (aux.y <= 1e-4) return 0.0;
                float smokeAt = aux.x / aux.y;

                // the flame this ray passes nearest to, and how far away it is there
                float depthToDistance;
                float3 ray = PixelRay(i.uv, depthToDistance);
                float best = 1e20, flameAt = 0.0, radius = 1.0;
                [loop] for (int n = 0; n < (int)_PlumeFlameCover.z; n++)
                {
                    float3 a = _PlumeFlameFrom[n].xyz, along = _PlumeFlameTo[n].xyz - a;
                    // the closest points of the ray and of the axis
                    float ra = dot(ray, a), rl = dot(ray, along);
                    // seen along the axis every point of it is about as near: then the bright part counts, not the end (0.3 of the length, weight 0.05)
                    float length2 = max(dot(along, along), 1e-4);
                    float u = saturate((ra * rl - dot(a, along) + 0.015 * length2) / (length2 - rl * rl + 0.05 * length2));
                    float3 p = a + along * u;
                    float t = max(dot(p, ray), 0.0);
                    float miss = length(p - ray * t) / _PlumeFlameFrom[n].w;
                    if (miss < best) { best = miss; flameAt = t; radius = _PlumeFlameFrom[n].w; }
                }
                float inFront = smoothstep(_PlumeFlameCover.x, _PlumeFlameCover.y, (flameAt - smokeAt) / radius);
                float shown = pow(max(through, 1e-4), inFront) - through;
                return float4(flame * cloud * shown - smoke.rgb * hidden * shown / (1.0 - through), 0.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
