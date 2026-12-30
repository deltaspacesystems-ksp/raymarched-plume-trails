using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // The smoke is laid over the finished picture (HalfResSmokeRenderer), and a flame (of Waterfall or of the stock particles) writes no depth: a flame in front of the smoke was painted over,
    // cut off along a hard edge. The flames are drawn once more into a buffer of their own, and the share of them that the smoke should not have covered is added
    // back on top of it (SmokeComposite, pass 3). The smoke itself is not touched, and without a burning flame nothing here runs.
    internal static class FlameOverlay
    {
        private class Flame
        {
            public PartModule module; public ModuleEngines engine;
            public readonly List<Renderer> renderers = new List<Renderer>();
            public float length, width, measured = -9f;
        }

        private const int MaxFlames = 8;            // shortcut: more burning engines than this share the axes of the nearest ones, raise it with the loop in the shader
        private const float Reach = 10000f;         // m: beyond it a flame is a few pixels
        // smoke nearer than the flame by this many flame radii begins to cover it / covers it as it did before
        private static readonly Vector4 Cover = new Vector4(2f, 8f, 0f, 0f);      // the smoke wrapped round the flame is not in front of it
        private static readonly int FlameId = Shader.PropertyToID("_PlumeFlame"), OverId = Shader.PropertyToID("_PlumeFlameOver");

        private static readonly List<Flame> flames = new List<Flame>();
        private static readonly List<KeyValuePair<float, Flame>> burning = new List<KeyValuePair<float, Flame>>();
        private static readonly Vector4[] from = new Vector4[MaxFlames], to = new Vector4[MaxFlames];
        private static float nextScan = -1f;

        private static void Scan()
        {
            flames.Clear();
            List<Vessel> vessels = FlightGlobals.VesselsLoaded;
            if (vessels == null) return;
            foreach (Vessel vessel in vessels)
            {
                if (vessel == null || vessel.parts == null) continue;
                foreach (Part part in vessel.parts)
                {
                    if (part == null) continue;
                    for (int i = 0; i < part.Modules.Count; i++)
                    {
                        ModuleEngines engine = part.Modules[i] as ModuleEngines;
                        PartModule module = engine != null ? WaterfallBridge.FindModule(part, engine) : null;
                        if (engine == null || engine.thrustTransforms == null || engine.thrustTransforms.Count == 0) continue;
                        Flame f = new Flame { module = module, engine = engine };
                        if (module != null) WaterfallBridge.CollectFlame(module, f.renderers);
                        else ParticleFlame.Collect(part, f.renderers);
                        if (f.renderers.Count > 0) flames.Add(f);
                    }
                }
            }
        }

        private static bool Shows(Renderer r) { return r != null && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && r.sharedMaterial != null; }

        // black or white, with the depth of the scene (what stands in front of a flame hides it here too), and the flames over it
        private static void DrawFlames(CommandBuffer cb, Camera cam, int target, float back, Material composite, Mesh quad)
        {
            cb.GetTemporaryRT(target, cam.pixelWidth, cam.pixelHeight, 24, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
            cb.SetRenderTarget(target);
            cb.SetGlobalFloat("_PlumeFlameBack", back);
            cb.DrawMesh(quad, Matrix4x4.identity, composite, 0, 2);
            foreach (KeyValuePair<float, Flame> b in burning)
                foreach (Renderer r in b.Value.renderers)
                    if (Shows(r)) cb.DrawRenderer(r, r.sharedMaterial, 0, 0);
        }

        // smoke = the finished picture of the smoke; the camera's own target is drawn into
        public static void Draw(CommandBuffer cb, Camera cam, RenderTargetIdentifier smoke, Material composite, Mesh quad)
        {
            if (!SmokeTuning.FlameOverSmoke) return;
            if (Time.unscaledTime >= nextScan || Time.unscaledTime < nextScan - 2f) { nextScan = Time.unscaledTime + 1f; Scan(); }

            Vector3 eye = cam.transform.position;
            burning.Clear();
            foreach (Flame f in flames)
            {
                if (f.engine == null || !(f.engine.EngineIgnited || f.engine.flameout) || f.engine.thrustTransforms[0] == null) continue;
                bool shows = false;
                for (int i = 0; i < f.renderers.Count && !shows; i++) shows = Shows(f.renderers[i]);
                float far = (f.engine.thrustTransforms[0].position - eye).magnitude;
                if (shows && far < Reach) burning.Add(new KeyValuePair<float, Flame>(far, f));
            }
            if (burning.Count == 0) return;
            burning.Sort((a, b) => a.Key.CompareTo(b.Key));

            int n = 0;
            foreach (KeyValuePair<float, Flame> b in burning)
            {
                if (n == MaxFlames) break;
                Flame f = b.Value;
                Transform first = f.engine.thrustTransforms[0];
                if (Mathf.Abs(Time.unscaledTime - f.measured) > 0.2f)
                {
                    f.measured = Time.unscaledTime;
                    if (!(f.module != null ? WaterfallBridge.Measure(f.module, first.position, first.forward, out f.length, out f.width)
                        : ParticleFlame.Measure(f.renderers, first.position, first.forward, out f.length, out f.width))) f.length = 0f;
                }
                if (f.length <= 0f) continue;
                // an engine with several nozzles: one flame round all of them
                Vector3 middle = Vector3.zero; int count = 0;
                foreach (Transform t in f.engine.thrustTransforms) if (t != null) { middle += t.position; count++; }
                middle /= count;
                float spread = 0f;
                foreach (Transform t in f.engine.thrustTransforms) if (t != null) spread = Mathf.Max(spread, (t.position - middle).magnitude);
                Vector3 start = middle - eye, end = start + first.forward * f.length;
                float radius = Mathf.Max(spread + 0.5f * f.width, 0.1f);
                from[n] = new Vector4(start.x, start.y, start.z, radius);
                to[n++] = new Vector4(end.x, end.y, end.z, 0f);
            }
            if (n == 0) return;
            cb.SetGlobalVectorArray("_PlumeFlameFrom", from);
            cb.SetGlobalVectorArray("_PlumeFlameTo", to);
            cb.SetGlobalVector("_PlumeFlameCover", new Vector4(Cover.x, Cover.y, n, 0f));

            // a flame with alpha-blended layers (Avalanche, particles) hides what is behind it: how much is the difference between it over white and over black
            bool hides = false;
            foreach (KeyValuePair<float, Flame> b in burning)
                foreach (Renderer r in b.Value.renderers)
                    hides |= Shows(r) && (r is ParticleSystemRenderer || r.sharedMaterial.HasProperty("_Intensity"));
            DrawFlames(cb, cam, FlameId, 0f, composite, quad);
            if (hides) DrawFlames(cb, cam, OverId, 1f, composite, quad);
            cb.SetGlobalFloat("_PlumeFlameHides", hides ? 1f : 0f);
            cb.Blit(smoke, BuiltinRenderTextureType.CameraTarget, composite, 3);
            cb.ReleaseTemporaryRT(FlameId);
            if (hides) cb.ReleaseTemporaryRT(OverId);
        }

        public static void Forget() { flames.Clear(); burning.Clear(); nextScan = -1f; }
    }
}
