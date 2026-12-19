using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // THE SHADOW MAPS OF THE TRAIL (cascades). Our own version of an idea the KSA trail renderer uses: the trail is drawn from the SUN into a few square maps around the camera
    // (a fine one close by, a wide one far away), and everything that needs "how much smoke is between this point and the sun" reads them with one lookup:
    //   - the shadow the trail casts on the ground and the scene (it used to march a ray toward the sun for every pixel),
    //   - the smoke itself, for the part of the sun ray that is farther than its own short light march.
    // What a texel holds is explained in the shader (TrailCapsules.shader, "THE TRAIL SHADOW MAP"): the strongest mean extinction and the span between entry and exit depth
    // of the capsules above it, MAX-blended, because the capsules of one tube overlap and adding their chords would make the tube many times too dark.
    // Built once per frame in LateUpdate (Graphics.ExecuteCommandBuffer) so that every later stage - the forward and the deferred path alike - finds them ready.
    internal static class TrailShadowMaps
    {
        private const int Cascades = 3;
        private const int MapPass = 3;                                           // "TrailShadowMap" in TrailCapsules.shader
        private static readonly float[] Half = { 300f, 1500f, 8000f };          // half extent of each cascade in metres; the texel is 2 x half / resolution (resolution: the quality preset, SmokeQuality)

        private static readonly RenderTexture[] maps = new RenderTexture[Cascades];
        private static readonly int[] mapIds = { Shader.PropertyToID("_TrSm0"), Shader.PropertyToID("_TrSm1"), Shader.PropertyToID("_TrSm2") };
        private static readonly int[] centreIds = { Shader.PropertyToID("_TrSmC0"), Shader.PropertyToID("_TrSmC1"), Shader.PropertyToID("_TrSmC2") };
        private static readonly int curId = Shader.PropertyToID("_TrSmCur");
        private static readonly int onId = Shader.PropertyToID("_TrSmOn");
        private static readonly int farId = Shader.PropertyToID("_TrSmFar");
        private static readonly int camId = Shader.PropertyToID("_TrSmCam");
        private static readonly int exId = Shader.PropertyToID("_TrSmEx");
        private static readonly int eyId = Shader.PropertyToID("_TrSmEy");
        private static readonly int ezId = Shader.PropertyToID("_TrSmEz");
        private static CommandBuffer cb;
        private static bool failed;
        private static int loggedRes;

        // builds the maps for this frame (or switches them off: the shaders then fall back to their own marching)
        public static void Build(Camera cam, Vector3 toSun)
        {
            bool ok = false;
            try { ok = BuildInner(cam, toSun); }
            catch (System.Exception e)
            {
                if (!failed) { failed = true; Debug.LogError("[PlumeTrails] shadow maps stopped after an error, the smoke is drawn without them: " + e); }
            }
            Shader.SetGlobalFloat(onId, ok ? 1f : 0f);
        }

        private static bool BuildInner(Camera cam, Vector3 toSun)
        {
            if (failed || cam == null || !SmokeTuning.NewTrailShadowMap || !SmokeTuning.NewTrail) return false;
            // the sun below the horizon casts nothing
            Vector4 up = Shader.GetGlobalVector("_SmokeUpDir");
            if (Vector3.Dot(toSun.normalized, new Vector3(up.x, up.y, up.z)) < -0.05f) return false;
            Material material; MaterialPropertyBlock block; int count;
            if (!CapsuleTrail.Instance.TryGetShadowInput(out material, out block, out count)) return false;
            if (!SystemInfo.supportsComputeShaders || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
            {
                failed = true;
                Debug.LogWarning("[PlumeTrails] shadow maps are off: this graphics mode has no compute shaders or float render textures. The smoke is still drawn.");
                return false;
            }
            if (material.passCount <= MapPass) { failed = true; Debug.LogError("[PlumeTrails] the trail shader is from another version of the mod (no shadow map pass), the smoke has no shadow maps. Reinstall the mod."); return false; }

            int res = SmokeQuality.Current.shadowMapRes;
            for (int k = 0; k < Cascades; k++)
            {
                if (maps[k] != null && maps[k].IsCreated() && maps[k].width == res) continue;
                if (maps[k] != null) { maps[k].Release(); Object.Destroy(maps[k]); }      // the preset changed the resolution (or the device lost the map)
                maps[k] = new RenderTexture(res, res, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                {
                    name = "RaymarchedPlumeTrails shadow map " + k,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                maps[k].Create();
            }

            // the basis of the shadow space: ez toward the sun, ex and ey across it (any stable pair)
            Vector3 ez = toSun.normalized;
            Vector3 reference = Mathf.Abs(ez.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 ex = Vector3.Cross(reference, ez).normalized;
            Vector3 ey = Vector3.Cross(ez, ex);
            Vector3 camPos = cam.transform.position;
            float cu = Vector3.Dot(camPos, ex), cv = Vector3.Dot(camPos, ey);
            Shader.SetGlobalVector(camId, camPos);
            Shader.SetGlobalVector(exId, ex);
            Shader.SetGlobalVector(eyId, ey);
            Shader.SetGlobalVector(ezId, ez);
            Shader.SetGlobalFloat(farId, Mathf.Max(SmokeTuning.NewTrailFarShadow, 0f));

            if (cb == null) cb = new CommandBuffer { name = "RaymarchedPlumeTrails shadow maps" };
            cb.Clear();
            for (int k = 0; k < Cascades; k++)
            {
                // the centre snaps to the texel grid (the map does not shimmer when the camera moves)
                float texel = 2f * Half[k] / res;
                float u = Mathf.Floor(cu / texel + 0.5f) * texel;
                float v = Mathf.Floor(cv / texel + 0.5f) * texel;
                Vector4 cur = new Vector4(u - cu, v - cv, Half[k], res);
                Shader.SetGlobalVector(centreIds[k], cur);
                Shader.SetGlobalTexture(mapIds[k], maps[k]);
                cb.SetRenderTarget(maps[k]);
                cb.ClearRenderTarget(false, true, Color.clear);
                cb.SetGlobalVector(curId, cur);
                cb.DrawProcedural(Matrix4x4.identity, material, MapPass, MeshTopology.Triangles, 6, count, block);
            }
            Graphics.ExecuteCommandBuffer(cb);
            if (res != loggedRes)
            {
                loggedRes = res;
                Debug.Log(string.Format("[PlumeTrails] shadow maps: {0} cascades of {1}x{1}, half extents {2:F0}/{3:F0}/{4:F0} m (texels {5:F1}/{6:F1}/{7:F1} m), {8} segments",
                    Cascades, res, Half[0], Half[1], Half[2], 2f * Half[0] / res, 2f * Half[1] / res, 2f * Half[2] / res, count));
            }
            return true;
        }

        // the shaders were reloaded: what failed with the old ones gets another try
        public static void Retry() { failed = false; loggedRes = 0; }

        public static void Release()
        {
            Shader.SetGlobalFloat(onId, 0f);
            for (int k = 0; k < Cascades; k++)
            {
                if (maps[k] == null) continue;
                maps[k].Release();
                Object.Destroy(maps[k]);
                maps[k] = null;
            }
            if (cb != null) { cb.Release(); cb = null; }
        }
    }
}
