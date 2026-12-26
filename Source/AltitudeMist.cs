using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // ALTITUDE MIST. A liquid engine in thin air blooms: the jet leaves the nozzle at a pressure far above the air around it and spreads into a
    // wide, thin mist behind the flame. This is a second, small effect beside the trail: it rides on the nozzle (it is not left behind like the
    // trail), starts where the flame ends and works in the air and in vacuum, up to the altitude set in the window. Solid boosters have none - their smoke is the trail.
    // Nozzles standing close together get ONE mist: their jets run into each other, and eight overlapping volumes cost eight times as much.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class AltitudeMist : MonoBehaviour
    {
        private const int MaxMists = 8;
        private const float ReadInterval = 0.2f;      // physics and flame size of a nozzle: read this often, not every frame
        private const float ThrottleReadInterval = 0.04f;      // the same while its throttle moves
        private const float Response = 0.06f;                  // s: the exhaust crosses the mist in a fraction of a second, so it follows the throttle at once

        private class Nozzle
        {
            public Part part; public ModuleEngines engine; public EnginePlumeProfile prof; public PartModule fx; public Transform t;
            public float read, readThrottle, level, de, pr, theta, thrust, flameLength, flameWidth;
            public Color flame;
            public Mist mist;      // the one it was last drawn in
        }

        private class Mist
        {
            public GameObject go;
            public MeshRenderer mr;
            public Material mat;
            public MaterialPropertyBlock mb = new MaterialPropertyBlock();
            public float seen, seed, flameEnd, flameRadius, strength, wall, ice, throttle; public Vector3 bend;
            public readonly Carried carried = new Carried();
        }

        private readonly List<Mist> mists = new List<Mist>();
        private static readonly HashSet<string> logged = new HashSet<string>();
        private readonly Dictionary<long, Nozzle> nozzles = new Dictionary<long, Nozzle>();
        private readonly List<long> burning = new List<long>();            // the nozzles of the vessel being drawn
        private Vector3[] positions = new Vector3[16], axes = new Vector3[16];
        private float[] sizes = new float[16];
        private int drawn;
        private bool failed;

        // THE SHAPE follows from the thrust F (N), the nozzle radius re, the air pressure pa, the flight's dynamic pressure q and the angle
        // theta of the jet boundary at the lip (PlumePhysics.BoundaryAngle). The settings only scale what goes in.
        //   at the nozzle   a cone at theta, up to r1, where the pressure of the exhaust, F / (4 r^2), has fallen to what holds it at that angle
        //   behind          that pressure drives the boundary on against the air: 2 q (dr/dx)^2 = F / (4 r^2) - pa. Solved:
        //                   r^2 = r1^2 + 2 a d - b d^2. Without pa this is the blast wave, r ~ (F / 2q)^(1/4) sqrt(x)
        //   at the end      at d = a / b the pressures are equal and it stops widening: r = sqrt(F / (4 pa))
        // curve = (r1, a, b, a / b). length is where the drawing stops, not a physical end. spread: 0..1, how far it has opened.
        public static void Shape(float re, float thrust, float pa, float q, float theta, float x0,
                                 out float tan, out float x1, out Vector4 curve, out float length, out float spread)
        {
            pa = Mathf.Max(pa, 0.01f); q = Mathf.Max(q, 1f);
            tan = Mathf.Tan(Mathf.Clamp(theta, 0.01f, 1.4f));
            float r1 = Mathf.Max(re, Mathf.Sqrt(thrust / (4f * (pa + 2f * q * tan * tan))));
            x1 = (r1 - re) / tan;
            float a = Mathf.Sqrt(Mathf.Max(0.25f * thrust - pa * r1 * r1, 0f) / (2f * q));
            float b = pa / (2f * q);
            curve = new Vector4(r1, a, b, a / b);
            float far = Radius(x1 + 40f * r1, tan, x1, curve);
            length = Mathf.Min(x1 + 5f * far + 2f * x0, 6000f);
            spread = Mathf.InverseLerp(4f, 20f, far / re);
        }

        // the same as Radius() in the shader
        public static float Radius(float x, float tan, float x1, Vector4 curve)
        {
            if (x < x1) return curve.x - (x1 - x) * tan;
            float d = Mathf.Min(x - x1, curve.w);
            return Mathf.Sqrt(Mathf.Max(curve.x * curve.x + 2f * curve.y * d - curve.z * d * d, 0f));
        }

        // what a jet opens against where there is (next to) no air: without these the mist is kilometres wide, too thin to see, and a flat
        // cylinder. With them vacuum looks like the bloom at about 50 km.
        private const float VacuumPressure = 80f, VacuumDynamicPressure = 2000f, WidestLipAngle = 0.9f;

        // how much of the mist there is at this altitude: it comes in from `from` and fades out under `ceiling` (metres)
        public static float Height(double altitude, double from, double ceiling)
        {
            float top = ceiling > 0.0 ? Mathf.Clamp01((float)((ceiling - altitude) / (0.15 * ceiling))) : 0f;
            return from > 0.0 ? top * Mathf.Clamp01((float)((altitude - from) / (0.2 * from))) : top;
        }

        // WHAT THE MIST IS LIKE comes from the engine and the place:
        //   pr           the further the jet is over the ambient pressure, the more its gas runs in a skin around a thinned core (hollower)
        //   water        share of water in the exhaust, by mass: more water, more mist and more ice
        //   neighbours   nozzles close by: the jets of a cluster run into each other and fill the inside
        //   humidity     0..1 of the air: it condenses in the skin, so more mist and a thicker wall
        //   temperature  of the air (K): below about 250 K the water freezes into crystals
        // The curves are a visual choice that follows those tendencies, not a calculation of condensation.
        public static void Character(float pr, float water, int neighbours, float humidity, float temperature, bool aerospike,
                                     out float wall, out float density, out float ice)
        {
            wall = Mathf.Lerp(1f, 0.3f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 2f, Mathf.Log10(Mathf.Max(pr, 1f)))));
            if (aerospike) wall *= 0.7f;      // an annular jet
            wall = Mathf.Lerp(wall, 1f, Mathf.Clamp01(neighbours / 6f));
            wall = Mathf.Clamp(wall + 0.15f * humidity, 0.08f, 1f);
            ice = Mathf.Clamp01((250f - temperature) / 30f) * water;
            density = (0.5f + water) * (1f + 0.5f * humidity) * (1f + 0.5f * ice);
        }

        // THE AIRFLOW BENDS IT: flying across the air pushes the far end of the mist downwind. The slope of its axis at the end; the shader spreads
        // it as x^2, so it still leaves the nozzle straight. `velocity` is that of the vessel through the air, q the real dynamic pressure (Pa).
        public static Vector3 Bend(Vector3 axis, Vector3 velocity, float q)
        {
            return Vector3.ProjectOnPlane(-velocity.normalized, axis) * (0.8f * q / (q + VacuumDynamicPressure));
        }

        // which nozzles share a mist: closer than 4 exit diameters to the first of the group and pointing the same way (within 20 degrees)
        public static int[] Group(Vector3[] position, Vector3[] axis, float[] de, int count)
        {
            int[] label = new int[count];
            for (int i = 0; i < count; i++) label[i] = -1;
            for (int i = 0; i < count; i++)
            {
                if (label[i] >= 0) continue;
                for (int j = i; j < count; j++)
                    if (label[j] < 0 && (position[j] - position[i]).sqrMagnitude <= 16f * de[i] * de[i] && Vector3.Dot(axis[j], axis[i]) > 0.94f) label[j] = i;
            }
            return label;
        }

        // typical mixtures
        private static float WaterShare(PlumeKind kind)
        {
            switch (kind)
            {
                case PlumeKind.Hydrolox: return 0.96f;
                case PlumeKind.Methalox: return 0.42f;
                case PlumeKind.Hypergolic: return 0.35f;
                case PlumeKind.Nuclear: return 0f;
                default: return 0.3f;       // kerolox
            }
        }

        // a nozzle that burns liquid fuel: what a mist can come from
        private static bool Blooms(ModuleEngines engine, EnginePlumeProfile prof)
        {
            return engine.EngineIgnited && engine.currentThrottle >= 0.01f && !engine.flameout && prof != null && prof.enabled
                   && prof.kind != PlumeKind.None && prof.kind != PlumeKind.Solid && engine.thrustTransforms != null;
        }

        private void OnDestroy()
        {
            foreach (Mist m in mists) Kill(m);
            mists.Clear();
        }

        private static void Kill(Mist m)
        {
            if (m.mr != null) SmokeRenderRegistry.Remove(m.mr);
            if (m.go != null) Destroy(m.go);
            if (m.mat != null) Destroy(m.mat);
        }

        // a fault here must not take the frame down or flood the log: logged once, then the effect is off for the session
        private void LateUpdate()
        {
            if (failed) return;
            try { Draw(); }
            catch (System.Exception e)
            {
                failed = true;
                Debug.LogError("[PlumeTrails] the engine mist stopped after an error and stays off until the next flight: " + e);
                foreach (Mist m in mists) Show(m, false);
            }
        }

        private void Draw()
        {
            float now = Time.time;
            drawn = 0;
            if (nozzles.Count > 1000) nozzles.Clear();      // nozzles of vessels long gone
            if (SmokeTuning.AltitudeMist && ModSettings.Enabled && ShaderCache.AltitudeMistShader != null)
            {
                List<Vessel> loaded = FlightGlobals.VesselsLoaded;
                for (int vi = 0; vi < loaded.Count; vi++)
                {
                    Vessel v = loaded[vi];
                    if (v == null || v.packed || Height(v.altitude, SmokeTuning.AltitudeMistFrom * 1000.0, SmokeTuning.AltitudeMistCeiling * 1000.0) <= 0f) continue;
                    burning.Clear();
                    EngineClusterUtils.EnumerateEngines(v, (part, engine, prof, fx) => Collect(v, part, engine, prof, fx, now));
                    DrawVessel(v, now);
                }
            }
            for (int i = mists.Count - 1; i >= 0; i--)
            {
                if (mists[i].seen >= now) continue;
                Show(mists[i], false);
                if (now - mists[i].seen > 4f) { Kill(mists[i]); mists.RemoveAt(i); }
            }
        }

        private void Collect(Vessel v, Part part, ModuleEngines engine, EnginePlumeProfile prof, PartModule fx, float now)
        {
            if (engine.thrustTransforms == null || engine.atmosphereCurve == null) return;
            bool live = Blooms(engine, prof) && !EngineFlame.Wants(part, prof);
            float throttle = live ? Mathf.Clamp01(engine.currentThrottle) : 0f;
            for (int ti = 0; ti < engine.thrustTransforms.Count; ti++)
            {
                Transform t = engine.thrustTransforms[ti];
                if (t == null) continue;
                long key = t.GetInstanceID();      // a part can have two engines burning at once
                Nozzle n;
                if (!nozzles.TryGetValue(key, out n))
                {
                    if (!live) continue;
                    nozzles[key] = n = new Nozzle();
                }
                n.level = Mathf.Lerp(n.level, throttle, 1f - Mathf.Exp(-Time.deltaTime / Response));
                if (!live && n.level < 0.01f) continue;      // an engine that has just stopped keeps its last shape while its mist thins out
                bool moved = Mathf.Abs(throttle - n.readThrottle) > 0.01f;
                if (live && (n.t != t || now - n.read >= (moved ? ThrottleReadInterval : ReadInterval)))
                {
                    n.readThrottle = throttle;
                    n.part = part; n.engine = engine; n.prof = prof; n.fx = fx; n.t = t;
                    Read(v, n);
                    n.read = now;
                }
                burning.Add(key);
            }
        }

        private static void Read(Vessel v, Nozzle n)
        {
            ModuleEngines engine = n.engine;
            double ispVac = System.Math.Max(engine.atmosphereCurve.Evaluate(0f), 50f);
            double thrust = engine.maxThrust * 1000.0 / engine.thrustTransforms.Count;
            double pa = v.staticPressurekPa * 1000.0;
            PlumeState s = PlumePhysics.Compute(new EngineSpec
            {
                kind = PlumeCore.Kind(n.prof.kind),
                thrust = thrust,
                mdot = thrust / (ispVac * PlumePhysics.G0),
                throttle = Mathf.Clamp01(engine.currentThrottle),
                chamberPressure = n.prof.chamberPressure,
                expansionRatio = n.prof.expansionRatio,
                exitDiameter = n.prof.exitDiameter,
                ispVac = ispVac,
                ispSL = engine.atmosphereCurve.Evaluate(1f),
                nozzle = n.prof.nozzle,
                exitHalfAngleDeg = n.prof.exitHalfAngle
            }, System.Math.Max(pa, 1.0));
            n.de = Mathf.Max((float)s.De, 0.1f); n.pr = (float)s.PR;
            n.theta = (float)PlumePhysics.BoundaryAngle(s, v.dynamicPressurekPa * 1000.0);
            n.thrust = Mathf.Max(engine.finalThrust, 0f) * 1000f / engine.thrustTransforms.Count;

            n.flameLength = n.flameWidth = 0f;
            n.flame = n.prof.FlameColor;
            if (n.fx == null || !WaterfallBridge.Available) return;
            if (SmokeTuning.WaterfallIntegration) WaterfallBridge.Measure(n.fx, n.t.position, n.t.forward.normalized, out n.flameLength, out n.flameWidth);
        }

        // one mist for each group of nozzles that stand together
        private void DrawVessel(Vessel v, float now)
        {
            int count = burning.Count;
            if (count == 0) return;
            if (positions.Length < count) { positions = new Vector3[count * 2]; axes = new Vector3[count * 2]; sizes = new float[count * 2]; }
            for (int i = 0; i < count; i++)
            {
                Nozzle n = nozzles[burning[i]];
                positions[i] = n.t.position; axes[i] = n.t.forward.normalized; sizes[i] = n.de;
            }
            int[] label = Group(positions, axes, sizes, count);
            for (int first = 0; first < count && drawn < MaxMists; first++)
                if (label[first] == first) DrawGroup(v, label, first, count, now);
        }

        private void DrawGroup(Vessel v, int[] label, int first, int count, float now)
        {
            Vector3 centre = Vector3.zero, axis = Vector3.zero;
            float area = 0f, pr = 0f, water = 0f, throttle = 0f, flameEnd = 0f, theta = 0f, thrust = 0f;
            Color flame = Color.black;
            int members = 0;
            for (int i = first; i < count; i++)
            {
                if (label[i] != first) continue;
                Nozzle n = nozzles[burning[i]];
                float w = n.de * n.de;                       // by exit area
                centre += positions[i] * w; axis += axes[i] * w;
                theta += n.theta * w; thrust += n.thrust;
                pr += n.pr * w; water += WaterShare(n.prof.kind) * w; area += w; members++;
                float t = n.level;
                throttle = Mathf.Max(throttle, t);
                flame += n.flame * (n.prof.LightMul * t * w);
                flameEnd = Mathf.Max(flameEnd, n.flameLength * SmokeTuning.WaterfallHandoff);
            }
            centre /= area; axis.Normalize(); pr /= area; water /= area; theta /= area;
            flame *= SmokeTuning.NewTrailEngineLight / area;
            float de = Mathf.Sqrt(area);                     // one nozzle of the same exit area

            // as wide as the flames of the group together; the boundary starts at the nozzles
            float flameRadius = 0f, exitRadius = 0f;
            for (int i = first; i < count; i++)
            {
                if (label[i] != first) continue;
                float off = Vector3.ProjectOnPlane(positions[i] - centre, axis).magnitude;
                flameRadius = Mathf.Max(flameRadius, off + 0.5f * nozzles[burning[i]].flameWidth);
                exitRadius = Mathf.Max(exitRadius, off + 0.5f * nozzles[burning[i]].de);
            }

            Nozzle lead = nozzles[burning[first]];
            float r0 = Mathf.Clamp(flameRadius, 0.4f * de, 1.5f * de);
            float x0 = Mathf.Max(flameEnd, 1.5f * de);
            // 0 while the jet is hardly over the ambient pressure: it stays a part of the flame
            float strength = theta > 0f ? Mathf.Clamp01((pr - 1.3f) / 3f) : 0f;

            // KSP has no humidity: taken as moist air near the sea of a world that has one, drying out with height
            CelestialBody body = v.mainBody;
            float humidity = body.ocean
                ? Mathf.Exp(-Mathf.Max((float)v.altitude, 0f) / Mathf.Max(0.05f * (float)body.atmosphereDepth, 1f)) : 0f;
            float wall, density, ice;
            Character(pr, water, members - 1, humidity, (float)v.atmosphericTemperature, lead.prof.nozzle == NozzleType.Aerospike, out wall, out density, out ice);
            if (SmokeTuning.AltitudeMistWallManual) wall = SmokeTuning.AltitudeMistWall;

            // (the root of the number: one mist stands for several that would have lain over one another)
            strength *= Height(v.altitude, SmokeTuning.AltitudeMistFrom * 1000.0, SmokeTuning.AltitudeMistCeiling * 1000.0) * density * Mathf.Sqrt(members) * SmokeTuning.AltitudeMistAmount * throttle;
            if (strength < 0.01f) return;

            // the mist follows its nozzles: when some of them go out or separate, what is left goes on from how it looked
            Mist m = null;
            for (int i = first; i < count && m == null; i++)
                if (label[i] == first && nozzles[burning[i]].mist != null && nozzles[burning[i]].mist.go != null) m = nozzles[burning[i]].mist;
            if (m == null || m.seen >= now)      // none yet, or another part of the group has it already
            {
                Mist old = m;
                m = Create();
                if (old == null) { m.flameEnd = x0; m.flameRadius = r0; m.wall = wall; m.ice = ice; }
                else { m.flameEnd = old.flameEnd; m.flameRadius = old.flameRadius; m.wall = old.wall; m.ice = old.ice; m.strength = old.strength; m.throttle = old.throttle; m.bend = old.bend; m.seed = old.seed; }
                mists.Add(m);
            }
            for (int i = first; i < count; i++) if (label[i] == first) nozzles[burning[i]].mist = m;
            // the flame flickers and its measure jumps with it: eased, but hardly while the throttle moves
            bool throttling = Mathf.Abs(throttle - m.throttle) > 0.03f;
            m.throttle = Mathf.Lerp(m.throttle, throttle, 1f - Mathf.Exp(-Time.deltaTime / 0.4f));
            float ease = 1f - Mathf.Exp(-Time.deltaTime / (throttling ? Response : 0.4f));
            m.flameEnd = Mathf.Lerp(m.flameEnd, x0, ease);
            m.flameRadius = Mathf.Lerp(m.flameRadius, r0, ease);
            m.strength = Mathf.Lerp(m.strength, strength, ease);
            m.wall = Mathf.Lerp(m.wall, wall, ease);          // an engine of the cluster that goes out changes it gradually
            m.ice = Mathf.Lerp(m.ice, ice, ease);
            m.bend = Vector3.Lerp(m.bend, Bend(axis, (Vector3)v.srf_velocity, (float)(v.dynamicPressurekPa * 1000.0)), ease);
            m.seen = now;
            drawn++;

            float tan, x1, length, spread;
            Vector4 curve;
            // the radius goes with the root of the thrust: a width of w is a thrust of w * w
            float wide = SmokeTuning.AltitudeMistWidth, vacuumWide = Mathf.Max(SmokeTuning.AltitudeMistVacuumWidth, 0.1f);
            float pa = Mathf.Max((float)(v.staticPressurekPa * 1000.0), VacuumPressure / (vacuumWide * vacuumWide));
            float q = Mathf.Max((float)(v.dynamicPressurekPa * 1000.0), VacuumDynamicPressure / (vacuumWide * vacuumWide));
            Shape(exitRadius, thrust * wide * wide, pa, q, Mathf.Min(theta, WidestLipAngle), m.flameEnd,
                  out tan, out x1, out curve, out length, out spread);
            length *= SmokeTuning.AltitudeMistLength;
            Vector3 bend = Vector3.ProjectOnPlane(m.bend, axis);                                       // eased, so it lags behind a turn
            float rMax = 1.25f * Radius(length, tan, x1, curve) + 0.5f * bend.magnitude * length;      // the box is straight: room for the bent end
            Vector3 right = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up).normalized;
            m.go.transform.position = centre + axis * (length * 0.5f);
            m.go.transform.rotation = Quaternion.LookRotation(Vector3.Cross(axis, right), right);
            m.go.transform.localScale = new Vector3(length, 2f * rMax, 2f * rMax);
            Vector3 side = Vector3.ProjectOnPlane(lead.t.up, axis).normalized;
            // opened wide it has a thinner inside (unless the wall is set by hand)
            Fill(m.mb, centre, axis, length, rMax, m.flameRadius, tan, m.flameEnd, x1, curve, m.strength, m.seed,
                 // carried downstream; shown slower than the real jet, which would only flicker between frames. The noise repeats every 8: after 160 s
                 // both of its layers are back where they were
                 now % 160f, Mathf.Clamp(Mathf.RoundToInt(40f * SmokeQuality.Current.marchScale), 20, 96),
                 SmokeTuning.AltitudeMistWallManual ? m.wall : Mathf.Lerp(m.wall, 0.45f, spread), m.ice, spread,
                 side, bend);
            m.mb.SetMatrix("_MistBefore", m.carried.Before(body, centre, Quaternion.LookRotation(axis, side)));
            float bright = SmokeTuning.AltitudeMistBrightness;
            Light(m.mb, ScattererSun.TintAt(centre) * bright, new Color(0.20f, 0.28f, 0.42f) * bright,
                  flame * bright, Mathf.Max(2.5f * m.flameEnd, 2f * curve.x));      // a wide bloom is lit further out
            m.mr.SetPropertyBlock(m.mb);
            Show(m, true);

            if (SmokeTuning.DebugLogging && logged.Add(lead.part.partInfo.name))
                Debug.Log("[PlumeTrails] mist of " + lead.part.partInfo.name + ": " + members + " nozzle(s), exit " + de.ToString("F2") + " m, Pe/Pa "
                    + pr.ToString("F1") + ", flame end " + x0.ToString("F1") + " m, lip angle " + (theta * Mathf.Rad2Deg).ToString("F0") + " deg, r1 " + curve.x.ToString("F1") + " m, wall " + wall.ToString("F2")
                    + ", ice " + ice.ToString("F2"));
        }

        // also used by the offline preview, so that it draws what the game draws
        public static void Fill(MaterialPropertyBlock mb, Vector3 nozzle, Vector3 axis, float length, float rMax, float r0, float tan, float x0, float x1,
                                Vector4 curve, float strength, float seed, float flow, int steps, float wall, float ice, float glow, Vector3 side, Vector3 bend)
        {
            mb.SetVector("_MistFrame", new Vector4(nozzle.x, nozzle.y, nozzle.z, length));
            mb.SetVector("_MistAxis", new Vector4(axis.x, axis.y, axis.z, rMax));
            mb.SetVector("_MistShape", new Vector4(r0, tan, x0, x1));
            mb.SetVector("_MistCurve", curve);
            mb.SetVector("_MistLook", new Vector4(strength, seed, flow, steps));
            mb.SetFloat("_MistWall", Mathf.Clamp(wall, 0.08f, 1f));
            mb.SetFloat("_MistIce", ice);
            mb.SetFloat("_MistGlow", glow);
            mb.SetVector("_MistSide", side);
            bend /= 2f * length;
            mb.SetVector("_MistBend", new Vector4(bend.x, bend.y, bend.z, bend.magnitude * 2f * length));
        }

        public static void Light(MaterialPropertyBlock mb, Color sun, Color planet, Color flame, float flameReach)
        {
            mb.SetVector("_MistSun", new Vector4(sun.r, sun.g, sun.b, 0f));
            mb.SetVector("_MistPlanet", new Vector4(planet.r, planet.g, planet.b, 0f));
            mb.SetVector("_MistFlame", new Vector4(flame.r, flame.g, flame.b, flameReach));
        }

        private static void Show(Mist m, bool on)
        {
            if (m.go != null && m.go.activeSelf != on) m.go.SetActive(on);
            if (m.mr != null) SmokeRenderRegistry.SetActive(m.mr, on);
        }

        private static Mist Create()
        {
            Mist m = new Mist { seed = Random.value * 50f };
            m.go = new GameObject("PlumeTrails.Mist");
            m.go.AddComponent<MeshFilter>().sharedMesh = VolumeProxyMesh.Cube;
            m.mr = m.go.AddComponent<MeshRenderer>();
            m.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m.mr.receiveShadows = false;
            m.mat = new Material(ShaderCache.AltitudeMistShader);
            m.mat.renderQueue = 3005;
            m.mr.sharedMaterial = m.mat;
            // drawn by HalfResSmokeRenderer into the reduced-resolution buffer, not by the camera
            m.mr.enabled = false;
            SmokeRenderRegistry.Register(m.mr, m.mb);
            return m;
        }
    }
}
