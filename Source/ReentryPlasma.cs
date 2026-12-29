using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE GLOWING AIR OF A REENTRY: the bow shock in front of the vessel and the long swirling wake behind it (flow: WakeFlow, law: ReentryLaw, picture: ReentryPlasma.shader).
    // Drawn as one box per vessel into the mod's smoke buffer, like the flames. With Firefly installed only the wake: Firefly draws what is close to the hull.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class ReentryPlasma : MonoBehaviour
    {
        private const int Most = 3;                  // vessels at once, the brightest

        // box = the vessel in its own frame, radius = its thickness, hull = what the air can touch
        private class Glow
        {
            public Vessel vessel; public GameObject go; public MeshRenderer mr; public Material mat;
            public readonly MaterialPropertyBlock block = new MaterialPropertyBlock(); public readonly Carried carried = new Carried();
            public readonly List<Renderer> hull = new List<Renderer>(); public HullShape shape; public Light light;
            public Vector3 air; public float wake; public Bounds box; public float radius, strength, measuredAt = -99f; public int parts; public Color? shield;
        }
        private readonly List<Glow> glows = new List<Glow>();
        private WakeFlow flow;

        private void OnDestroy()
        {
            foreach (Glow g in glows) Drop(g);
            glows.Clear();
            if (flow != null) flow.Destroy();
        }

        private static void Drop(Glow g)
        {
            SmokeRenderRegistry.Remove(g.mr);
            if (g.go != null) Destroy(g.go);
            if (g.mat != null) Destroy(g.mat);
            g.shape.Destroy();
        }

        private static float Strength(Vessel v)
        {
            CelestialBody b = v.mainBody;
            if (!v.loaded || b == null || !b.atmosphere || v.isEVA) return 0f;
            return ReentryLaw.Strength(v.srf_velocity.magnitude, v.atmDensity, System.Math.Sqrt(b.gravParameter / b.Radius), v.dynamicPressurekPa * 1000.0) * ReentryLook.Of(b).strength;
        }

        private void LateUpdate()
        {
            bool on = ModSettings.Enabled && SmokeTuning.ReentryPlasma && ShaderCache.ReentryPlasmaShader != null && ShaderCache.WakeFlowShader != null && ShaderCache.HullShapeShader != null && !MapView.MapIsEnabled;
            for (int i = glows.Count - 1; i >= 0; i--)
            {
                Glow g = glows[i];
                float want = on && g.vessel != null ? Strength(g.vessel) : 0f;
                g.strength = Mathf.MoveTowards(g.strength, want, 1.5f * Time.deltaTime);
                if (!on || g.vessel == null || !g.vessel.loaded || g.strength <= 0.01f && want <= 0.01f) { Drop(g); glows.RemoveAt(i); }
            }
            if (!on) return;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (glows.Count >= Most) break;
                if (v != null && Strength(v) > 0.02f && !glows.Exists(g => g.vessel == v)) glows.Add(Create(v));
            }
            if (glows.Count == 0) { if (flow != null && flow.Now != null) flow.Release(); return; }

            Glow first = glows.Find(g => g.vessel == FlightGlobals.ActiveVessel) ?? glows[0];
            foreach (Glow g in glows)
            {
                Vessel v = g.vessel;
                Vector3 drag = Vector3.zero;
                foreach (Part part in v.parts)
                    if (part != null && part.dragScalar > 0f) drag -= part.dragVectorDir * part.dragScalar;
                g.air = drag.sqrMagnitude > 1e-8f ? drag.normalized : -((Vector3)v.srf_velocity).normalized;
                if (Vector3.Dot(g.air, (Vector3)v.srf_velocity) > 0f) g.air = -g.air;
                bool changed = Measure(g);
                if (g.air.sqrMagnitude > 0.5f) g.shape.Update(v.transform, g.air, g.box, g.radius, g.hull, changed);
                float r = g.radius, longest = Mathf.Max(g.box.extents.x, g.box.extents.y, g.box.extents.z);
                // Drag in kN over the reference disc, relative to dynamic pressure in kPa.
                float load = drag.magnitude / Mathf.Max(0.001f, (float)v.dynamicPressurekPa * Mathf.PI * r * r);
                float extent = Mathf.SmoothStep(0.18f, 1f, g.strength * Mathf.Sqrt(Mathf.Clamp(load, 0.25f, 2f)));
                g.wake = extent * ReentryLaw.Wake(2f * Mathf.Max(longest - r, 0f), r) * Mathf.Clamp(ReentryLook.Of(v.mainBody).length, 0.3f, 2f);
            }
            if (flow == null) flow = new WakeFlow(ShaderCache.WakeFlowShader);
            // shortcut: one flow for all, shaped by the vessel you fly; one each when two reentries side by side look like twins
            flow.Advance(Time.deltaTime, first.shape, first.radius, ReentryLaw.Rate(first.vessel.srfSpeed, first.wake));
            foreach (Glow g in glows) Draw(g);
        }

        private Glow Create(Vessel v)
        {
            Glow g = new Glow { vessel = v, shape = new HullShape(ShaderCache.HullShapeShader), go = new GameObject("PlumeTrails.Reentry") };
            g.go.AddComponent<MeshFilter>().sharedMesh = VolumeProxyMesh.Cube;
            g.mr = g.go.AddComponent<MeshRenderer>();
            g.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; g.mr.receiveShadows = false;
            g.mat = new Material(ShaderCache.ReentryPlasmaShader) { renderQueue = 3008 };
            g.mr.sharedMaterial = g.mat;
            // the shock lights the vessel
            g.light = new GameObject("PlumeTrails.ReentryLight").AddComponent<Light>(); g.light.transform.SetParent(g.go.transform, false); g.light.type = LightType.Point; g.light.shadows = LightShadows.None;
            g.mr.enabled = false;                    // drawn by HalfResSmokeRenderer, not by the camera
            SmokeRenderRegistry.Register(g.mr, g.block); SmokeRenderRegistry.SetPriority(g.mr, 1); SmokeRenderRegistry.SetActive(g.mr, true);
            Debug.Log("[PlumeTrails] reentry of " + v.vesselName + ": " + v.srfSpeed.ToString("F0") + " m/s, air " + v.atmDensity.ToString("E1") + " kg/m3" + (ModCompat.FireflyPresent ? ", wake only (Firefly draws the rest)" : ""));
            return g;
        }

        // again after a staging and every few seconds (gear, parachutes, arms)
        private static bool Measure(Glow g)
        {
            Vessel v = g.vessel;
            if (v.parts.Count == g.parts && Time.time - g.measuredAt < 5f) return false;
            g.parts = v.parts.Count; g.measuredAt = Time.time;
            Bounds all = new Bounds(); bool any = false; float thick = 0.3f; Vector3 air = g.air; float foremost = float.MaxValue; g.shield = null; g.hull.Clear();
            foreach (Part p in v.parts)
            {
                if (p == null) continue;
                Color own; float place = Vector3.Dot(p.transform.position, air);
                if (place < foremost && ReentryLook.OfPart(p, out own)) { foremost = place; g.shield = own; }
                foreach (Renderer r in p.FindModelComponents<Renderer>())
                {
                    MeshFilter f = r.GetComponent<MeshFilter>(); SkinnedMeshRenderer skin = r as SkinnedMeshRenderer; Mesh mesh = skin != null ? skin.sharedMesh : f != null ? f.sharedMesh : null;
                    // flames and glows of other mods are see-through
                    if (mesh == null || !r.enabled || !r.gameObject.activeInHierarchy || r.sharedMaterial == null || r.sharedMaterial.renderQueue >= 3000) continue;
                    Bounds b = HullShape.InFrame(v.transform, r, mesh.bounds); g.hull.Add(r); thick = Mathf.Max(thick, Mathf.Min(b.extents.x, Mathf.Min(b.extents.y, b.extents.z)));
                    if (any) all.Encapsulate(b); else { all = b; any = true; }
                }
            }
            if (!any) all = new Bounds(v.transform.InverseTransformPoint(v.CoM), 2f * Vector3.one);
            g.radius = thick;                        // of the thickest piece: wings and fins make the vessel wide, not thick
            g.box = all; return true;
        }

        private void Draw(Glow g)
        {
            Transform t = g.vessel.transform; Vector3 middle = t.TransformPoint(g.box.center), air, side, over;
            if (g.shape.Shape == null) return;
            g.shape.Frame(t, out air, out side, out over);
            ReentryLook look = ReentryLook.Of(g.vessel.mainBody);
            float r = g.radius, deep = g.shape.Deep, longest = Mathf.Max(g.box.extents.x, g.box.extents.y, g.box.extents.z), wake = g.wake;
            // the box round it: the halo before the shock, and the wake that opens (WAKE_OPENING of the shader)
            float ahead = deep + 1.8f * r, length = ahead + deep + wake; Vector2 half = g.shape.Half + 0.06f * (deep + wake) * Vector2.one;
            g.go.transform.SetPositionAndRotation(middle + air * (0.5f * length - ahead), Quaternion.LookRotation(air, over));
            g.go.transform.localScale = new Vector3(2f * half.x, 2f * half.y, length);
            g.light.transform.position = middle - air * (deep + 1.5f * r); g.light.color = look.hot; g.light.range = 3f * longest + 4f * r;
            g.light.intensity = ModCompat.FireflyPresent ? 0f : 1.6f * Mathf.Min(g.strength, 1.5f) * SmokeTuning.ReentryBrightness;
            g.block.SetTexture("_ReWakeBefore", flow.Before); g.block.SetTexture("_ReWakeNow", flow.Now);
            g.block.SetTexture("_ReShape", g.shape.Shape);
            g.block.SetVector("_ReHull", new Vector4(middle.x, middle.y, middle.z, r));
            g.block.SetVector("_ReAcross", new Vector4(side.x, side.y, side.z, g.shape.Half.x)); g.block.SetVector("_ReUp", new Vector4(over.x, over.y, over.z, g.shape.Half.y));
            g.block.SetVector("_ReFlow", new Vector4(air.x, air.y, air.z, wake));
            g.block.SetVector("_ReLook", new Vector4(g.strength * SmokeTuning.ReentryBrightness, ReentryLaw.Thin(g.vessel.atmDensity), flow.Phase, ModCompat.FireflyPresent ? 0f : 1f));
            g.block.SetVector("_ReBox", new Vector4(ahead, deep + wake, deep, 2f * longest));
            g.block.SetVector("_ReHot", look.hot); g.block.SetVector("_ReWarm", look.warm); g.block.SetVector("_ReCool", look.cool); g.block.SetVector("_ReShock", look.shock);
            Color streak = g.shield ?? look.streak; g.block.SetVector("_ReStreak", new Vector4(streak.r, streak.g, streak.b, look.opacity));
            g.block.SetMatrix("_PlumeBefore", g.carried.Before(g.vessel.mainBody, middle, t.rotation));
            g.mr.SetPropertyBlock(g.block);
        }
    }
}
