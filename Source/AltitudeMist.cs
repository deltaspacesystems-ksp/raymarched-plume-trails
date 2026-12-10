using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // ALTITUDE MIST. A liquid engine in thin air blooms: the jet leaves the nozzle at a pressure far above the air around it and spreads into a
    // wide, thin mist behind the flame. This is a second, small effect beside the trail: it rides on the nozzle (it is not left behind like the
    // trail), starts where the flame ends and works at any altitude. Solid boosters have none - their smoke is the trail.
    // Nozzles standing close together get ONE mist: their jets run into each other, and eight overlapping volumes cost eight times as much.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class AltitudeMist : MonoBehaviour
    {
        private const int MaxMists = 8;
        private const float ReadInterval = 0.2f;      // physics and flame size of a nozzle: read this often, not every frame

        private class Nozzle
        {
            public Part part; public ModuleEngines engine; public EnginePlumeProfile prof; public PartModule fx; public Transform t;
            public float read, de, pr, flameLength, flameWidth;
            public Color flame;
        }

        private class Mist
        {
            public GameObject go;
            public MeshRenderer mr;
            public Material mat;
            public MaterialPropertyBlock mb = new MaterialPropertyBlock();
            public float seen, seed, flameEnd, flameRadius, strength, wall, ice, fan;
        }

        private readonly Dictionary<long, Mist> mists = new Dictionary<long, Mist>();
        private readonly List<long> stale = new List<long>();
        private static readonly HashSet<string> logged = new HashSet<string>();
        private readonly Dictionary<long, Nozzle> nozzles = new Dictionary<long, Nozzle>();
        private readonly List<long> burning = new List<long>();            // the nozzles of the vessel being drawn
        private Vector3[] positions = new Vector3[16], axes = new Vector3[16];
        private float[] sizes = new float[16];
        private int drawn;
        private bool failed;

        // The shape for a nozzle of exit diameter de whose exit pressure is pr times the ambient. The bloom grows with the square root of
        // that ratio (momentum against back pressure); the factor 4 is a visual choice, not physics. strength: 0 while the jet is pressed to the flame.
        public static void Shape(float de, float pr, float flameRadius, float flameEnd, float size,
                                 out float r0, out float rb, out float x0, out float lb, out float length, out float strength)
        {
            r0 = Mathf.Clamp(flameRadius, 0.4f * de, Mathf.Max(1.5f * de, 0.4f * de));
            x0 = Mathf.Max(flameEnd, 1.5f * de);
            rb = Mathf.Clamp(r0 + 2f * de * (Mathf.Sqrt(Mathf.Max(pr, 1f)) - 1f) * size, r0, 80f);
            lb = Mathf.Max(3f * rb, 4f * de);
            length = x0 + lb + 9f * rb;
            strength = Mathf.Clamp01((pr - 1.3f) / 3f);
        }

        // Where the mist is at all. air: 1 inside the atmosphere, fading out at its top (no mist in vacuum). fan: how far the upper-atmosphere
        // fan is open - from 2 kPa of air pressure in an atmosphere as deep as Kerbin's (70 km), from 0.1 kPa in one as deep as the Earth's
        // (140 km, about 48 km up), in between by the depth; fully open at a fifth of that pressure.
        public static void Air(double altitude, double depth, double pressure, out float air, out float fan)
        {
            air = depth > 0.0 ? Mathf.Clamp01((float)((depth - altitude) / (0.15 * depth))) : 0f;
            float start = 2000f * Mathf.Pow(0.05f, Mathf.Clamp01((float)((depth - 70000.0) / 70000.0)));
            fan = air > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log10(start), Mathf.Log10(start / 5f), Mathf.Log10(Mathf.Max((float)pressure, 1f)))) : 0f;
        }

        // the shape of Shape() opened into a fan: much wider, shorter for its width, and widening on behind the flare (slope)
        public static void Fan(float fan, float de, float x0, ref float rb, ref float lb, ref float length, out float slope)
        {
            slope = Mathf.Lerp(0.08f, 0.4f, fan);
            if (fan <= 0f) return;
            rb = Mathf.Lerp(rb, Mathf.Min(3f * rb + 6f * de, 250f), fan);
            lb = Mathf.Max(3f * rb, 4f * de);
            length = x0 + lb + Mathf.Lerp(9f, 4f, fan) * rb;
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
            foreach (Mist m in mists.Values) Kill(m);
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
                Debug.LogError("[PlumeTrails] altitude mist switched off: " + e);
                foreach (Mist m in mists.Values) Show(m, false);
            }
        }

        private void Draw()
        {
            float now = Time.time;
            drawn = 0;
            if (SmokeTuning.AltitudeMist && ModSettings.Enabled && ShaderCache.AltitudeMistShader != null)
            {
                List<Vessel> loaded = FlightGlobals.VesselsLoaded;
                for (int vi = 0; vi < loaded.Count; vi++)
                {
                    Vessel v = loaded[vi];
                    if (v == null || v.packed || !v.mainBody.atmosphere || v.altitude >= v.mainBody.atmosphereDepth) continue;
                    burning.Clear();
                    EngineClusterUtils.EnumerateEngines(v, (part, engine, prof, fx) => Collect(v, part, engine, prof, fx, now));
                    DrawVessel(v, now);
                }
            }
            stale.Clear();
            foreach (KeyValuePair<long, Mist> kv in mists)
                if (kv.Value.seen < now) { Show(kv.Value, false); if (now - kv.Value.seen > 4f) stale.Add(kv.Key); }
            for (int i = 0; i < stale.Count; i++) { Kill(mists[stale[i]]); mists.Remove(stale[i]); }
        }

        private void Collect(Vessel v, Part part, ModuleEngines engine, EnginePlumeProfile prof, PartModule fx, float now)
        {
            if (!Blooms(engine, prof) || engine.thrustTransforms.Count == 0 || engine.atmosphereCurve == null) return;
            for (int ti = 0; ti < engine.thrustTransforms.Count; ti++)
            {
                Transform t = engine.thrustTransforms[ti];
                if (t == null) continue;
                long key = ((long)part.flightID << 8) + ti;
                Nozzle n;
                if (!nozzles.TryGetValue(key, out n)) nozzles[key] = n = new Nozzle();
                if (n.t != t || now - n.read >= ReadInterval)
                {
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

            n.flameLength = n.flameWidth = 0f;
            n.flame = n.prof.FlameColor;
            if (n.fx == null || !WaterfallBridge.Available) return;
            if (SmokeTuning.WaterfallIntegration) WaterfallBridge.Measure(n.fx, n.t.position, n.t.forward.normalized, out n.flameLength, out n.flameWidth);
            // the flame's own light: Waterfall's real light colour where there is one, else the colour of the propellant
            Color colour; float intensity, range;
            if (WaterfallBridge.ReadLight(n.part, out colour, out intensity, out range) && intensity > 0f) n.flame = colour;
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
            float area = 0f, pr = 0f, water = 0f, throttle = 0f, flameEnd = 0f;
            Color flame = Color.black;
            int members = 0;
            for (int i = first; i < count; i++)
            {
                if (label[i] != first) continue;
                Nozzle n = nozzles[burning[i]];
                float w = n.de * n.de;                       // by exit area
                centre += positions[i] * w; axis += axes[i] * w;
                pr += n.pr * w; water += WaterShare(n.prof.kind) * w; area += w; members++;
                float t = Mathf.Clamp01(n.engine.currentThrottle);
                throttle = Mathf.Max(throttle, t);
                flame += n.flame * (n.prof.LightMul * t * w);
                flameEnd = Mathf.Max(flameEnd, n.flameLength * SmokeTuning.WaterfallHandoff);
            }
            centre /= area; axis.Normalize(); pr /= area; water /= area;
            flame *= SmokeTuning.NewTrailEngineLight / area;
            float de = Mathf.Sqrt(area);                     // one nozzle of the same exit area

            // as wide as the flames of the group together
            float flameRadius = 0f;
            for (int i = first; i < count; i++)
                if (label[i] == first)
                    flameRadius = Mathf.Max(flameRadius, Vector3.ProjectOnPlane(positions[i] - centre, axis).magnitude + 0.5f * nozzles[burning[i]].flameWidth);

            Nozzle lead = nozzles[burning[first]];
            float r0, rb, x0, lb, length, strength;
            Shape(de, pr, flameRadius, flameEnd, SmokeTuning.AltitudeMistSize, out r0, out rb, out x0, out lb, out length, out strength);

            // KSP has no humidity: taken as moist air near the sea of a world that has one, drying out with height
            CelestialBody body = v.mainBody;
            float humidity = body.ocean
                ? Mathf.Exp(-Mathf.Max((float)v.altitude, 0f) / Mathf.Max(0.05f * (float)body.atmosphereDepth, 1f)) : 0f;
            float wall, density, ice;
            Character(pr, water, members - 1, humidity, (float)v.atmosphericTemperature, lead.prof.nozzle == NozzleType.Aerospike, out wall, out density, out ice);
            if (SmokeTuning.AltitudeMistWallManual) wall = SmokeTuning.AltitudeMistWall;

            float air, fan;
            Air(v.altitude, body.atmosphereDepth, v.staticPressurekPa * 1000.0, out air, out fan);
            if (!SmokeTuning.AltitudeMistFan) fan = 0f;
            // (the root of the number: one mist stands for several that would have lain over one another)
            strength *= air * density * Mathf.Sqrt(members) * SmokeTuning.AltitudeMistAmount * throttle;
            if (strength < 0.01f) return;

            long key = burning[first];
            Mist m;
            if (!mists.TryGetValue(key, out m) || m.go == null)
            {
                m = Create();
                m.flameEnd = x0; m.flameRadius = r0; m.wall = wall; m.ice = ice; m.fan = fan;
                mists[key] = m;
            }
            // the flame flickers and its measure jumps with it: eased, and the mist comes and goes over half a second
            float ease = 1f - Mathf.Exp(-Time.deltaTime / 0.4f);
            m.flameEnd = Mathf.Lerp(m.flameEnd, x0, ease);
            m.flameRadius = Mathf.Lerp(m.flameRadius, r0, ease);
            m.strength = Mathf.Lerp(m.strength, strength, ease);
            m.wall = Mathf.Lerp(m.wall, wall, ease);          // an engine of the cluster that goes out changes it gradually
            m.ice = Mathf.Lerp(m.ice, ice, ease);
            m.fan = Mathf.Lerp(m.fan, fan, ease);
            m.seen = now;
            drawn++;

            float slope;
            Fan(m.fan, de, m.flameEnd, ref rb, ref lb, ref length, out slope);
            float rMax = 1.25f * (rb + slope * (length - m.flameEnd));
            Vector3 right = Vector3.Cross(axis, Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up).normalized;
            m.go.transform.position = centre + axis * (length * 0.5f);
            m.go.transform.rotation = Quaternion.LookRotation(Vector3.Cross(axis, right), right);
            m.go.transform.localScale = new Vector3(length, 2f * rMax, 2f * rMax);
            // a fan is a thin shell (unless the wall is set by hand), and it is spread so far that it needs more light to be seen
            Fill(m.mb, centre, axis, length, rMax, m.flameRadius, rb, m.flameEnd, lb, m.strength * (1f + m.fan), m.seed,
                 // carried downstream; shown slower than the real jet, which would only flicker between frames
                 (now % 300f) * Mathf.Max(6f * rb, 20f), Mathf.Clamp(Mathf.RoundToInt(40f * SmokeQuality.Current.marchScale), 20, 96),
                 SmokeTuning.AltitudeMistWallManual ? m.wall : Mathf.Lerp(m.wall, 0.25f, m.fan), m.ice, slope, m.fan);
            Light(m.mb, ScattererSun.TintAt(centre), new Color(0.20f, 0.28f, 0.42f),
                  flame, Mathf.Max(2.5f * m.flameEnd, 2f * rb));      // a wide bloom is lit further out
            m.mr.SetPropertyBlock(m.mb);
            Show(m, true);

            if (SmokeTuning.DebugLogging && logged.Add(lead.part.partInfo.name))
                Debug.Log("[PlumeTrails] mist of " + lead.part.partInfo.name + ": " + members + " nozzle(s), exit " + de.ToString("F2") + " m, Pe/Pa "
                    + pr.ToString("F1") + ", flame end " + x0.ToString("F1") + " m, bloom radius " + rb.ToString("F1") + " m, wall " + wall.ToString("F2")
                    + ", ice " + ice.ToString("F2"));
        }

        // also used by the offline preview, so that it draws what the game draws
        public static void Fill(MaterialPropertyBlock mb, Vector3 nozzle, Vector3 axis, float length, float rMax, float r0, float rb, float x0, float lb,
                                float strength, float seed, float flow, int steps, float wall, float ice, float slope, float glow)
        {
            mb.SetVector("_MistFrame", new Vector4(nozzle.x, nozzle.y, nozzle.z, length));
            mb.SetVector("_MistAxis", new Vector4(axis.x, axis.y, axis.z, rMax));
            mb.SetVector("_MistShape", new Vector4(r0, rb, x0, lb));
            mb.SetVector("_MistLook", new Vector4(strength, seed, flow, steps));
            mb.SetFloat("_MistWall", Mathf.Clamp(wall, 0.08f, 1f));
            mb.SetFloat("_MistIce", ice);
            mb.SetFloat("_MistSlope", slope);
            mb.SetFloat("_MistGlow", glow);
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
