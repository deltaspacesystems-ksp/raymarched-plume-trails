using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // REAL FLAMES. The burning nozzles of a vessel that stand together get ONE raymarched flame (EngineFlame.shader, its numbers in FlameShape): a jet out of every bell
    // that melts into a column of glowing soot, with the billows of the smoke at its edge. It swells and cools as the air thins, and the smoke of the trail starts where it
    // ends. For engines with a bellRadius in their RPT_ENGINE node, or for every kerosene engine (SmokeTuning.RealFlame). The engine's Waterfall flame is not drawn meanwhile.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class EngineFlame : MonoBehaviour
    {
        private const int MostFlames = 8, Steps = 72;
        private const float GroundReach = 60f;                 // m: a flame is not longer than this where there is ground to hit

        private class Nozzle
        {
            public Transform at; public PartModule fx; public float bell, thrust, level, seen; public Flame flame;
        }

        private class Flame
        {
            public GameObject go; public MeshRenderer mr; public Material mat;
            public readonly MaterialPropertyBlock mb = new MaterialPropertyBlock();
            public readonly FlameShape shape = new FlameShape();
            public readonly Carried carried = new Carried();
            public float seed, seen = -1f;
        }

        private readonly Dictionary<int, Nozzle> nozzles = new Dictionary<int, Nozzle>();
        private readonly List<Nozzle> burning = new List<Nozzle>(), group = new List<Nozzle>();
        private readonly List<Flame> flames = new List<Flame>();
        private readonly List<int> gone = new List<int>();
        private readonly Dictionary<PartModule, float> hidden = new Dictionary<PartModule, float>();      // Waterfall flames that are switched off, and when last
        private readonly List<PartModule> back = new List<PartModule>();
        private bool failed;

        // ---- what the rest of the mod asks

        private static readonly Dictionary<int, Vector3> drawn = new Dictionary<int, Vector3>();          // nozzle -> length of the hot part, width (m), when
        private static bool broken;                            // stopped after an error: every engine has its own flame again

        // whether this engine burns with a real flame (the old physical flame and the mist then leave it alone)
        internal static bool Wants(Part part, EnginePlumeProfile prof)
        {
            if (broken || SmokeTuning.RealFlame <= 0 || ShaderCache.EngineFlameShader == null || prof == null || prof.kind == PlumeKind.None) return false;
            if (prof.bellRadius == 0f || (prof.bellRadius < 0f && (SmokeTuning.RealFlame < 2 || prof.kind != PlumeKind.Kerolox))) return false;
            ModuleRaymarchedPlumeTrails own = part.FindModuleImplementing<ModuleRaymarchedPlumeTrails>();
            return own == null || own.flame;
        }

        // the size of the flame that is drawn at this nozzle now: the smoke and the heat haze follow it instead of the hidden Waterfall flame
        internal static bool Size(Transform nozzle, out float length, out float width)
        {
            Vector3 d; bool there = nozzle != null && drawn.TryGetValue(nozzle.GetInstanceID(), out d) && Time.time - d.z < 0.5f;
            length = width = 0f;
            if (there) { d = drawn[nozzle.GetInstanceID()]; length = d.x; width = d.y; }
            return there;
        }

        // the radius of the bell (m): measured in the model and scaled like it, else from the thrust as everywhere in the mod
        private static float Bell(Part part, ModuleEngines engine, EnginePlumeProfile prof)
        {
            if (prof.bellRadius <= 0f) return 0.5f * EngineClusterUtils.ThrustNozzleDiameter(engine.maxThrust / Mathf.Max(1, engine.thrustTransforms.Count));
            Transform model = part.transform.Find("model");
            return Mathf.Max(prof.bellRadius * (model != null ? Mathf.Abs(model.lossyScale.x) : 1f), 0.03f);
        }

        // ---- every frame

        private void Start() { broken = false; drawn.Clear(); }

        // a fault here must not take the frame down: logged once, then the engines have their own flames again until the next flight
        private void LateUpdate()
        {
            if (failed) return;
            try { Draw(); }
            catch (System.Exception e)
            {
                failed = broken = true;
                Debug.LogError("[PlumeTrails] the real flames stopped after an error, the Waterfall flames are back until the next flight: " + e);
                foreach (Flame f in flames) Show(f, false);
                GiveBack(float.MaxValue);
            }
        }

        private void OnDestroy()
        {
            foreach (Flame f in flames) { SmokeRenderRegistry.Remove(f.mr); if (f.go != null) Destroy(f.go); if (f.mat != null) Destroy(f.mat); }
            flames.Clear(); drawn.Clear();
            GiveBack(float.MaxValue);
        }

        private void Draw()
        {
            float now = Time.time, dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (ModSettings.Enabled && SmokeTuning.RealFlame > 0 && ShaderCache.EngineFlameShader != null)
            {
                List<Vessel> loaded = FlightGlobals.VesselsLoaded; int count = 0;
                for (int v = 0; v < loaded.Count; v++)
                {
                    Vessel vessel = loaded[v];
                    if (vessel == null || vessel.packed) continue;
                    burning.Clear();
                    EngineClusterUtils.EnumerateEngines(vessel, (part, engine, prof, fx) => Collect(part, engine, prof, fx, now, dt));
                    for (; burning.Count > 0 && count < MostFlames; count++) DrawGroup(vessel, now, dt);
                }
            }
            foreach (Flame f in flames) if (f.seen < now) Show(f, false);
            foreach (KeyValuePair<int, Nozzle> n in nozzles) if (now - n.Value.seen > 2f) gone.Add(n.Key);
            foreach (int id in gone) { nozzles.Remove(id); drawn.Remove(id); }
            gone.Clear();
            GiveBack(now - 0.5f);
        }

        // the power of every nozzle is eased: a flame neither pops up nor is gone at once
        private void Collect(Part part, ModuleEngines engine, EnginePlumeProfile prof, PartModule fx, float now, float dt)
        {
            if (engine.thrustTransforms == null) return;
            bool lit = engine.EngineIgnited && !engine.flameout && engine.finalThrust > 0f && Wants(part, prof);
            foreach (Transform t in engine.thrustTransforms)
            {
                if (t == null) continue;
                Nozzle n; int id = t.GetInstanceID();
                if (!nozzles.TryGetValue(id, out n)) { if (!lit) continue; nozzles[id] = n = new Nozzle { at = t }; }
                if (lit) { n.seen = now; n.fx = fx; n.bell = Bell(part, engine, prof); n.thrust = engine.maxThrust / engine.thrustTransforms.Count; }
                float power = lit ? Mathf.Clamp01(engine.currentThrottle) : 0f;
                n.level = Mathf.Lerp(n.level, power, 1f - Mathf.Exp(-dt / (power > n.level ? 0.12f : 0.20f)));
                if (n.level > 0.02f) burning.Add(n);
            }
        }

        // the first nozzle that is left and all that stand close to one another and point the same way
        private void DrawGroup(Vessel vessel, float now, float dt)
        {
            group.Clear(); group.Add(burning[0]); burning.RemoveAt(0);
            for (int i = 0; i < group.Count; i++)
                for (int k = burning.Count - 1; k >= 0 && group.Count < FlameShape.MaxNozzles; k--)
                {
                    float reach = 2.2f * (group[i].bell + burning[k].bell);
                    if ((burning[k].at.position - group[i].at.position).sqrMagnitude > reach * reach || Vector3.Dot(burning[k].at.forward, group[i].at.forward) < 0.94f) continue;
                    group.Add(burning[k]); burning.RemoveAt(k);
                }

            Vector3 centre = Vector3.zero, axis = Vector3.zero; float power = 0f;
            foreach (Nozzle n in group) { centre += n.at.position * n.level; axis += n.at.forward * n.level; power += n.level; }
            centre /= power; axis = axis.normalized;

            // an engine of the group that goes out does not start a new flame
            Flame f = null;
            foreach (Nozzle n in group) if (n.flame != null && n.flame.seen < now) { f = n.flame; break; }
            if (f == null) foreach (Flame old in flames) if (old.seen < now - 1f) { f = old; break; }
            if (f == null) flames.Add(f = Create());
            f.seen = now;

            // across the axis; it turns with the engine
            Vector3 right = Vector3.ProjectOnPlane(group[0].at.up, axis);
            if (right.sqrMagnitude < 0.01f) right = Vector3.ProjectOnPlane(group[0].at.right, axis);
            right = right.normalized;
            Vector3 side = Vector3.Cross(axis, right);
            FlameShape shape = f.shape;
            for (int i = 0; i < FlameShape.MaxNozzles; i++) shape.nozzles[i] = Vector4.zero;
            for (int i = 0; i < group.Count; i++)
            {
                Vector3 q = group[i].at.position - centre;
                shape.nozzles[i] = new Vector4(Vector3.Dot(q, right), Vector3.Dot(q, side), group[i].bell, group[i].level);
                group[i].flame = f;
                Hide(group[i].fx, now);
            }
            shape.thrust = 0f; foreach (Nozzle n in group) shape.thrust += n.thrust;
            shape.count = group.Count; shape.brightness = SmokeTuning.RealFlameBrightness; shape.lengthScale = SmokeTuning.RealFlameLength;

            shape.Fill(f.mb, centre, axis, right, (float)(vessel.staticPressurekPa / 101.325), Ground(vessel, centre, axis), dt, f.seed,
                       Mathf.Clamp(Mathf.RoundToInt(Steps * SmokeQuality.Current.marchScale), 40, 110), Day(vessel));
            f.mb.SetMatrix("_TfBefore", f.carried.Before(vessel.mainBody, centre, Quaternion.LookRotation(axis, right)));
            f.go.transform.position = centre + axis * (shape.length * 0.5f);
            f.go.transform.rotation = Quaternion.LookRotation(side, axis);
            f.go.transform.localScale = new Vector3(2f * shape.radius, shape.length, 2f * shape.radius);
            f.mr.SetPropertyBlock(f.mb);
            Show(f, true);
            foreach (Nozzle n in group) drawn[n.at.GetInstanceID()] = new Vector3(shape.hot, shape.wide, now);
        }

        // 1 in the sun, 0 at night. High up the shader looks for the shadow of the planet itself
        private static float Day(Vessel vessel)
        {
            Vector4 sun = Shader.GetGlobalVector("_SmokeSunDir");
            float ground = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.08f, 0.15f, Vector3.Dot(vessel.upAxis, new Vector3(sun.x, sun.y, sun.z))));
            return Mathf.Lerp(1f, ground, Mathf.Clamp01((float)(vessel.staticPressurekPa / 10.0)));
        }

        // how far along the exhaust the ground, a pad or the sea is; 0 = nothing near
        private static float Ground(Vessel vessel, Vector3 from, Vector3 along)
        {
            if (vessel.radarAltitude > 2f * GroundReach && vessel.altitude > 2f * GroundReach) return 0f;
            float best = GroundReach, distance; Vector3 slope;
            if (SurfaceProbe.Along(from, along, GroundReach, out distance, out slope)) best = distance;
            float down = -Vector3.Dot(along, vessel.upAxis);
            if (vessel.mainBody.ocean && down > 0.1f)
            {
                float sea = (float)vessel.mainBody.GetAltitude(from) / down;
                if (sea > 0f && sea < best) best = sea;
            }
            return best < GroundReach ? best : 0f;
        }

        private static Flame Create()
        {
            Flame f = new Flame { seed = Random.value * 40f, go = new GameObject("PlumeTrails.EngineFlame") };
            f.go.AddComponent<MeshFilter>().sharedMesh = VolumeProxyMesh.Cube;
            f.mr = f.go.AddComponent<MeshRenderer>();
            f.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; f.mr.receiveShadows = false;
            f.mat = new Material(ShaderCache.EngineFlameShader) { renderQueue = 3010 };
            f.mr.sharedMaterial = f.mat;
            f.mr.enabled = false;                              // drawn by HalfResSmokeRenderer, not by the camera
            SmokeRenderRegistry.Register(f.mr, f.mb);
            SmokeRenderRegistry.SetPriority(f.mr, 1);          // in front of the smoke
            return f;
        }

        private static void Show(Flame f, bool on) { if (f.mr != null) SmokeRenderRegistry.SetActive(f.mr, on); }

        // ---- Waterfall can build its effects anew (staging, a switch of the plume): four times a second is soon enough
        private readonly Dictionary<PartModule, float> checkedAt = new Dictionary<PartModule, float>();
        private void Hide(PartModule fx, float now)
        {
            if (fx == null) return;
            float last;
            if (!checkedAt.TryGetValue(fx, out last) || now - last > 0.25f || !hidden.ContainsKey(fx)) { WaterfallBridge.SetFlameVisible(fx, false); checkedAt[fx] = now; }
            hidden[fx] = now;
        }

        // the engines that have had no flame of ours since 'before' get their own back
        private void GiveBack(float before)
        {
            foreach (KeyValuePair<PartModule, float> h in hidden) if (h.Value < before) back.Add(h.Key);
            foreach (PartModule fx in back) { if (fx != null) WaterfallBridge.SetFlameVisible(fx, true); hidden.Remove(fx); checkedAt.Remove(fx); }
            back.Clear();
        }
    }
}
