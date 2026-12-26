using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // COLD PROPELLANT IN A PART: rime on its wall as high as the propellant stands, and on the ground white vapour out of its vents, down its wall and under its
    // engines (laws and looks in CryoLaw). Given to the parts of Starship by Patches/cryo.cfg; Docs/modding.md tells how to give it to others.
    public class ModuleRPTCryo : PartModule
    {
        // the tanks inside the part, "resource bottom top; ...", as shares of the height between its two ends (the attach nodes "bottom" and "top"); "a|b" = whichever
        // of the two it holds
        [KSPField] public string tanks = "";
        [KSPField] public string vents = "";             // transforms the vapour leaves by, forward = outwards (of many the four farthest apart); none = one at the top of every tank
        [KSPField] public string bare = "";              // regular expression: meshes (or a parent's name) that get no rime
        [KSPField] public float radius = 0f;             // of the tank, m; 0 = measured
        [KSPField] public bool rime = true;              // false = only the vapour (another mod draws the ice)

        private class Tank { public string[] resources; public float bottom, top, loose; public CryoLaw.Frost frost; }      // loose = plates of rime about to fall off
        private struct Spot { public Vector3 at, normal; }
        private struct Outlet { public Transform at; public Vector3 place, way; public int tank; }

        private const float StepTime = 0.1f;
        private const int MostTanks = 4;                 // _FrostTank in CryoFrost.shader
        private readonly List<Tank> inside = new List<Tank>();
        private readonly List<Outlet> outlets = new List<Outlet>();
        private readonly List<Material> coats = new List<Material>();
        private readonly List<Spot> spots = new List<Spot>();                // places on the rimed walls, even over their area, in the frame of the part
        private readonly List<GameObject> shells = new List<GameObject>();
        private readonly Dictionary<int, float> lastPuff = new Dictionary<int, float>();
        private readonly Vector4[] bands = new Vector4[MostTanks];
        private static ParticleSystem ice;
        private Regex without;
        private float low, high, waited, seed, crowd = 1f;
        private double then;
        private bool ready, measured, rolledOut, dressed, feeds;

        public override void OnStart(StartState state)
        {
            if (!HighLogic.LoadedSceneIsFlight) return;
            foreach (string entry in tanks.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] word = entry.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); float from, to;
                if (word.Length != 3 || !float.TryParse(word[1], NumberStyles.Float, CultureInfo.InvariantCulture, out from) || !float.TryParse(word[2], NumberStyles.Float, CultureInfo.InvariantCulture, out to) || inside.Count == MostTanks)
                {
                    Debug.LogWarning("[PlumeTrails] ModuleRPTCryo of " + part.partInfo.name + ": '" + entry.Trim() + "' is not 'resource bottom top' (" + MostTanks + " tanks at most)");
                    continue;
                }
                inside.Add(new Tank { resources = word[0].Split('|'), bottom = from, top = to });
            }
            if (inside.Count == 0) return;
            if (bare.Length > 0) try { without = new Regex(bare, RegexOptions.IgnoreCase); } catch (ArgumentException e) { Debug.LogWarning("[PlumeTrails] ModuleRPTCryo of " + part.partInfo.name + ": bare = " + e.Message); }
            seed = (part.craftID % 97u) * 0.37f;
            rolledOut = vessel.situation == Vessel.Situations.PRELAUNCH;
            then = Planetarium.GetUniversalTime();
            ready = true;
        }

        private void OnDestroy() { Strip(); }

        private float Fill(Tank t)
        {
            foreach (string name in t.resources)
            {
                PartResource r = part.Resources.Get(name);
                if (r != null && r.maxAmount > 0.0) return (float)(r.amount / r.maxAmount);
            }
            return 0f;
        }

        private float Moist() { return CryoLaw.Moist((float)(vessel.atmDensity / 1.225), vessel.mainBody.ocean); }

        private Vector3 Place(Tank t, float height) { return new Vector3(0f, Mathf.Lerp(low, high, Mathf.Lerp(t.bottom, t.top, height)), 0f); }

        internal static Bounds InPart(Transform root, Renderer r, Bounds mesh)
        {
            Matrix4x4 m = root.worldToLocalMatrix * r.transform.localToWorldMatrix; Bounds b = new Bounds(m.MultiplyPoint3x4(mesh.center), Vector3.zero);
            for (int i = 0; i < 8; i++) b.Encapsulate(m.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1))));
            return b;
        }

        private bool Bare(Transform t)
        {
            for (; without != null && t != null && t != part.transform; t = t.parent) if (without.IsMatch(t.name)) return true;
            return false;
        }

        // the ends by their usual names: a NODE block of a part's config keeps the prefix that node_stack_top loses
        private AttachNode End(string name) { return part.FindAttachNode(name) ?? part.FindAttachNode("node_" + name) ?? part.FindAttachNode("node_stack_" + name); }

        // the hull is the mesh that holds the largest upright cylinder
        private void Measure()
        {
            Bounds hull = new Bounds(); float largest = 0f;
            foreach (MeshFilter f in part.FindModelComponents<MeshFilter>())
            {
                Renderer r = f.GetComponent<Renderer>();
                if (r == null || f.sharedMesh == null || !f.gameObject.activeInHierarchy || Bare(f.transform)) continue;
                Bounds b = InPart(part.transform, r, f.sharedMesh.bounds);
                float wide = Mathf.Min(b.extents.x, b.extents.z), holds = wide * wide * b.size.y;
                if (holds > largest) { largest = holds; hull = b; }
            }
            AttachNode top = End("top"), bottom = End("bottom");
            low = bottom != null ? bottom.position.y : hull.min.y; high = top != null ? top.position.y : hull.max.y;
            if (high - low < 0.2f) { low = hull.min.y; high = hull.max.y; }
            if (radius <= 0f) radius = Mathf.Max(Mathf.Min(hull.extents.x, hull.extents.z), 0.3f);
            measured = true;
        }

        private void FindOutlets()
        {
            List<Outlet> all = new List<Outlet>();
            foreach (string name in vents.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                foreach (Transform t in part.FindModelTransforms(name))
                {
                    if (!t.gameObject.activeInHierarchy) continue;
                    Outlet o = new Outlet { at = t, place = part.transform.InverseTransformPoint(t.position) };
                    float nearest = float.MaxValue;
                    for (int i = 0; i < inside.Count; i++)
                    {
                        float off = Mathf.Max(Place(inside[i], 0f).y - o.place.y, o.place.y - Place(inside[i], 1f).y);
                        if (off < nearest) { nearest = off; o.tank = i; }
                    }
                    all.Add(o);
                }
            // a booster has a ring of twenty: four of them, each as far as it can be from the others
            while (all.Count > 0 && outlets.Count < 4)
            {
                int best = 0; float farthest = -1f;
                for (int i = 0; i < all.Count && outlets.Count > 0; i++)
                {
                    float near = float.MaxValue;
                    foreach (Outlet o in outlets) near = Mathf.Min(near, (o.place - all[i].place).sqrMagnitude);
                    if (near > farthest) { farthest = near; best = i; }
                }
                outlets.Add(all[best]); all.RemoveAt(best);
            }
            for (int i = 0; i < inside.Count && vents.Length == 0; i++)
            {
                Vector3 side = Quaternion.Euler(0f, 137f * i + 40f, 0f) * Vector3.forward;
                outlets.Add(new Outlet { place = Place(inside[i], 0.95f) + side * radius, way = side, tank = i });
            }
        }

        // a second renderer with the same mesh over every opaque one that reaches into a tank
        private void Dress()
        {
            dressed = true;
            foreach (MeshFilter f in part.FindModelComponents<MeshFilter>())
            {
                MeshRenderer own = f.GetComponent<MeshRenderer>();
                if (own == null || !own.enabled || f.sharedMesh == null || own.sharedMaterial == null || own.sharedMaterial.renderQueue > 2500 || Bare(f.transform)) continue;
                Bounds b = InPart(part.transform, own, f.sharedMesh.bounds); bool reaches = false;
                if (Mathf.Max(b.max.x, -b.min.x, Mathf.Max(b.max.z, -b.min.z)) < 0.9f * radius) continue;      // inside the hull
                foreach (Tank tank in inside) reaches |= b.max.y > Place(tank, 0f).y && b.min.y < Place(tank, 1f).y;
                if (!reaches) continue;
                GameObject shell = new GameObject("PlumeTrails.Rime") { layer = f.gameObject.layer };
                shell.transform.SetParent(f.transform, false);
                shell.AddComponent<MeshFilter>().sharedMesh = f.sharedMesh;
                MeshRenderer r = shell.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // a material of its own and no property block: the game overwrites the blocks of a part's renderers (MaterialColorUpdater)
                Material m = new Material(ShaderCache.CryoFrostShader);
                Material[] all = new Material[f.sharedMesh.subMeshCount]; for (int i = 0; i < all.Length; i++) all[i] = m;
                r.sharedMaterials = all;
                m.SetMatrix("_MeshToPart", part.transform.worldToLocalMatrix * f.transform.localToWorldMatrix);
                m.SetInt("_FrostTanks", inside.Count); m.SetFloat("_FrostSeed", seed);
                coats.Add(m); shells.Add(shell);
                if (f.sharedMesh.isReadable) Spread(f.sharedMesh, part.transform.worldToLocalMatrix * f.transform.localToWorldMatrix);
            }
        }

        private void Spread(Mesh mesh, Matrix4x4 toPart)
        {
            Vector3[] v = mesh.vertices; int[] t = mesh.triangles; float each = 2f * Mathf.PI * radius * (high - low) / 600f, area = 0f;
            for (int i = 0; i < v.Length; i++) v[i] = toPart.MultiplyPoint3x4(v[i]);
            for (int i = 0; i < t.Length && spots.Count < 4000; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]] - a, c = v[t[i + 2]] - a, normal = Vector3.Cross(b, c);
                for (area += 0.5f * normal.magnitude; area > each; area -= each)
                {
                    float x = UnityEngine.Random.value, y = UnityEngine.Random.value; if (x + y > 1f) { x = 1f - x; y = 1f - y; }
                    spots.Add(new Spot { at = a + x * b + y * c, normal = normal.normalized });
                }
            }
        }

        // the plates that the engines shake off
        private void Shed(Tank t, float lost)
        {
            t.loose += CryoLaw.Plates(lost);
            if (ice == null && t.loose >= 1f) { ice = IceFall.Make(ShaderCache.IceFallShader); FloatingOrigin.RegisterParticleSystem(ice); }
            for (; t.loose >= 1f; t.loose -= 1f)
            {
                Spot s = spots[UnityEngine.Random.Range(0, spots.Count)];
                if (s.at.y < Place(t, 0f).y || s.at.y > Place(t, t.frost.line).y) continue;
                Vector3 out_ = part.transform.TransformDirection(s.normal), at = part.transform.TransformPoint(s.at) + 0.05f * out_;
                float drop = SurfaceProbe.Along(at, -vessel.upAxis, 100f);
                IceFall.Drop(ice, at, (Vector3)vessel.srf_velocity + out_ * UnityEngine.Random.Range(0.2f, 1.5f), (Vector3)FlightGlobals.getGeeForceAtPosition(at), CryoLaw.PlateSize(radius, UnityEngine.Random.value), Mathf.Min(1f + (drop < 0f ? 100f : drop) / CryoLaw.IceFalls, 8f));
            }
        }

        private void Strip()
        {
            foreach (GameObject g in shells) if (g != null) Destroy(g);
            foreach (Material m in coats) if (m != null) Destroy(m);
            shells.Clear(); coats.Clear(); spots.Clear(); dressed = false;
        }

        private void Update()
        {
            if (!ready || vessel == null) return;
            waited += Time.deltaTime;
            if (waited < StepTime) return;
            waited = 0f;
            double now = Planetarium.GetUniversalTime(); float dt = Mathf.Clamp((float)(now - then), 0f, 600f); then = now;
            if (!measured) { Measure(); FindOutlets(); }      // not in OnStart: by now the part switches have hidden what this part goes without
            bool firing = EngineClusterUtils.Firing(vessel); float moist = Moist(), most = 0f;
            // rolled out with full tanks it has been standing for a while (the vessel knows no air yet in OnStart)
            if (rolledOut && moist > 0f)
            {
                rolledOut = false;
                foreach (Tank t in inside) if (Fill(t) > CryoLaw.LeastFill) t.frost = new CryoLaw.Frost { line = Fill(t), thick = 0.5f * moist };
            }
            float hot = (float)(part.skinTemperature - vessel.atmosphericTemperature);
            foreach (Tank t in inside)
            {
                float before = t.frost.thick;
                t.frost = CryoLaw.Step(t.frost, Fill(t), moist, firing, (float)vessel.dynamicPressurekPa, hot, dt);
                if (firing && spots.Count > 0 && ShaderCache.IceFallShader != null && !vessel.packed && vessel.srfSpeed < 100.0) Shed(t, before - t.frost.thick);
                most = Mathf.Max(most, t.frost.thick);
            }
            bool white = rime && most > 0.02f && ModSettings.Enabled && SmokeTuning.CryoFrost && ShaderCache.CryoFrostShader != null;
            if (white && !dressed) Dress(); else if (!white && dressed) Strip();
            if (white)
            {
                for (int i = 0; i < inside.Count; i++) bands[i] = new Vector4(Place(inside[i], 0f).y, Place(inside[i], inside[i].frost.line).y, inside[i].frost.thick, radius);
                foreach (Material m in coats) m.SetVectorArray("_FrostTank", bands);
            }
            if (vessel.LandedOrSplashed && !vessel.packed && !firing && moist > 0.05f && ModSettings.Enabled && SmokeTuning.CryoVapour) Steam(moist);
        }

        private void Steam(float moist)
        {
            Vector3 up = vessel.upAxis;
            float held = 0f;
            if (Due(203 + CryoLaw.Pools, 2f)) crowd = CryoLaw.Crowd(Open());
            CryoLaw.Vapour wisp = CryoLaw.Rarer(CryoLaw.Wisp(radius), crowd), vent = CryoLaw.Rarer(CryoLaw.Vent(radius), crowd);
            for (int i = 0; i < inside.Count; i++)
            {
                Tank t = inside[i]; float fill = Fill(t); held += fill / inside.Count;
                if (fill <= CryoLaw.LeastFill || !Due(i, wisp.every)) continue;
                float turn = CryoLaw.WispAngle(Time.time + 9f * seed, i);
                Puff(Place(t, t.frost.line) + new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * radius, Vector3.zero, wisp, moist * t.frost.thick * CryoLaw.Open(Time.time, 20 + i), up);
            }
            for (int i = 0; i < outlets.Count; i++)
            {
                Outlet o = outlets[i];
                if (Fill(inside[o.tank]) < 0.05f || !Due(100 + i, vent.every)) continue;
                Puff(o.at != null ? part.transform.InverseTransformPoint(o.at.position) : o.place, o.at != null ? o.at.forward : part.transform.TransformDirection(o.way),
                    vent, moist * CryoLaw.Open(Time.time + 9f * seed, i), up);
            }
            float chill = moist * CryoLaw.Chill(held);
            if (chill <= 0f) return;
            if (Due(200, 2f)) feeds = Feeds(up);
            if (!feeds) return;
            Vector3 under = part.transform.TransformPoint(new Vector3(0f, low, 0f));
            float drop = SurfaceProbe.Along(under, -up, 150f);
            if (drop < 0f) return;
            Vector3 ground = under - up * (drop - 0.4f * radius);
            if (Due(201, CryoLaw.Column(radius).every) && drop > 2f * radius) ColdVapour.Emit(vessel.mainBody, under, Vector3.zero, CryoLaw.Column(radius), chill, drop);
            Vector3 side = ColdVapour.East(vessel.mainBody, up);
            for (int i = 0; i < CryoLaw.Pools; i++)
                if (Due(202 + i, CryoLaw.Pool(radius).every)) ColdVapour.Emit(vessel.mainBody, ground, Quaternion.AngleAxis(CryoLaw.PoolAngle(Time.time, i) * Mathf.Rad2Deg, up) * side, CryoLaw.Pool(radius), chill, 0.4f * radius);
        }

        // how many outlets of the whole rocket have something behind them
        private int Open()
        {
            int open = 0;
            foreach (ModuleRPTCryo tank in vessel.FindPartModulesImplementing<ModuleRPTCryo>()) foreach (Outlet o in tank.outlets) if (tank.Fill(tank.inside[o.tank]) >= 0.05f) open++;
            return open;
        }

        private void Puff(Vector3 place, Vector3 way, CryoLaw.Vapour law, float density, Vector3 up)
        {
            if (density < 0.02f) return;
            Vector3 from = part.transform.TransformPoint(place); float drop = SurfaceProbe.Along(from, -up, 200f);
            ColdVapour.Emit(vessel.mainBody, from, way, law, density, drop < 0f ? 200f : drop);
        }

        private bool Due(int outlet, float every)
        {
            float before;
            if (lastPuff.TryGetValue(outlet, out before) && Time.time - before < every) return false;
            lastPuff[outlet] = Time.time;
            return true;
        }

        // engines stand under it, and no other cold tank between them (a storage tank beside the pad has none)
        private bool Feeds(Vector3 up)
        {
            float under = Height(this, up); bool engines = false;
            // by their nozzles: the origin of a part can lie metres outside its model
            foreach (ModuleEngines e in vessel.FindPartModulesImplementing<ModuleEngines>())
                if (e.part != part && e.thrustTransforms.Count > 0) engines |= Vector3.Dot(e.thrustTransforms[0].position, up) < under + radius && Beside(e.thrustTransforms[0].position);
            if (!engines) return false;
            foreach (ModuleRPTCryo other in vessel.FindPartModulesImplementing<ModuleRPTCryo>()) if (other != this && other.measured && Height(other, up) < under - 0.1f && Beside(other.part.transform.position)) return false;
            return true;
        }
        private static float Height(ModuleRPTCryo tank, Vector3 up) { return Vector3.Dot(tank.part.transform.TransformPoint(new Vector3(0f, tank.low, 0f)), up); }
        private bool Beside(Vector3 other) { return Vector3.ProjectOnPlane(other - part.transform.position, part.transform.up).magnitude < 1.5f * radius; }
    }
}
