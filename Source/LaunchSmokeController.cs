using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The emitter of the volumetric trail. One tracked group per engine cluster; every physics tick each running group says where its smoke starts, how wide and
    // how dense it is, and the trail (CapsuleTrail) lays the nodes. Also reports the heat haze and the scene light of the flame.
    // (The pre-1.0 puff renderer that used to live here is in old/legacy_renderer.)
    public partial class LaunchSmokeController : VesselModule
    {
        public float clusterDistanceThreshold = 3.5f;
        public float spawnMaxAltitude = 120000f;
        public float minThrottle = 0.01f;      // the smoke thins out by itself down to here (EmissionForThrust): at 0.15 it still had a third of its density, and the trail broke into dashes

        private class TrackedGroup
        {
            public int id;
            public readonly Dictionary<int, int> nozzleKeys = new Dictionary<int, int>();
            // nozzles that have stopped, and when each one was lit again (Time.time)
            public readonly HashSet<int> stopped = new HashSet<int>();
            public readonly Dictionary<int, float> relit = new Dictionary<int, float>();
            public float throttle;
            public HashSet<uint> partIds;
            public readonly List<EngineSample> samples = new List<EngineSample>();
            public float smoothFactor;      // nozzle-size factor, smoothed
            public float smoothFlame;       // flame length reported by Waterfall, smoothed (m)
            public float smoothFlameW;      // flame width reported by Waterfall, smoothed (m)
            public float lastLoggedFactor;
            public Vector3? smoothedForward;
            // The jet's offset from the nozzle, low-passed; reset when emission stops so the next burn starts from where the jet is, not from a stale vector.
            public Vector3? smoothedJetOffset;
            public Quaternion? lastRotation;    // of the vessel, when the two vectors above were last filtered
        }

        // Thrust transforms carry SAS's constant gimbal corrections. The spawn point sits metres along that vector, so a tiny angle becomes a metre of lateral swing:
        // damping the direction filters the wobble while still tracking a gravity turn.
        private const float SpawnForwardSmoothRate = 16f;

        private readonly List<EngineSample> liveSampleBuffer = new List<EngineSample>();
        private readonly TrailMergeGroups trailMerges = new TrailMergeGroups();
        private readonly List<EngineSample> trailCandidates = new List<EngineSample>();
        private readonly HashSet<uint> lightPartScratch = new HashSet<uint>();
        private readonly List<TrackedGroup> trackedGroups = new List<TrackedGroup>();
        private int nextGroupId;
        private int lastRevision = -1;
        private bool hiddenWhenOff;
        private float debugLogTimer;
        private bool wasFiring;
        private int ignitionSamples;
        // a line in the log every few seconds while engines fire, so a report from a player says what the emitter did (not only that the shader ran)
        private float emitLogTimer;
        private int trailsPushed, trailsSkippedByType, groupsEmitting;

        private static int nextTrailKey = 1;

        // The chain belongs to the nozzle, not to the vessel: a stage that separates with its engines running goes on with its own smoke under its new vessel.
        private struct NozzleChain { public int key; public Part part; }
        private static readonly Dictionary<int, NozzleChain> nozzleChains = new Dictionary<int, NozzleChain>();

        private static int ChainOf(EngineSample nozzle)
        {
            NozzleChain chain;
            if (nozzleChains.TryGetValue(nozzle.nozzleId, out chain)) return chain.key;
            List<int> gone = null;
            foreach (KeyValuePair<int, NozzleChain> known in nozzleChains)
                if (known.Value.part == null) (gone ?? (gone = new List<int>())).Add(known.Key);
            if (gone != null) foreach (int id in gone) nozzleChains.Remove(id);
            nozzleChains[nozzle.nozzleId] = chain = new NozzleChain { key = nextTrailKey++, part = nozzle.part };
            return chain.key;
        }

        private bool LeftVessel(int nozzleId)
        {
            NozzleChain chain;
            return nozzleChains.TryGetValue(nozzleId, out chain) && chain.part != null && chain.part.vessel != vessel;
        }

        private void EndGroup(TrackedGroup g)
        {
            // as in EndStopped a solid nozzle keeps its chain: whoever has the nozzle now goes on with it (if nobody does, it times out)
            foreach (KeyValuePair<int, int> nozzle in g.nozzleKeys)
                if (!LeftVessel(nozzle.Key) && !solidNozzles.ContainsKey(nozzle.Key)) CapsuleTrail.Instance.EndChain(nozzle.Value, "the engine group is gone");
        }

        // An engine that stopped ends its trail in the same tick: lit again it starts a new one, and the gap stays a gap (waiting for the emitter
        // to time out joined the two across a quick off and on). A solid nozzle is left to SrbTailOff, which goes on smoking on the same chain.
        private void EndStopped(TrackedGroup g, bool emitting)
        {
            foreach (KeyValuePair<int, int> nozzle in g.nozzleKeys)
            {
                bool firing = false;
                for (int i = 0; emitting && !firing && i < g.samples.Count; i++) firing = g.samples[i].nozzleId == nozzle.Key;
                if (firing || solidNozzles.ContainsKey(nozzle.Key) || LeftVessel(nozzle.Key)) continue;
                CapsuleTrail.Instance.EndChain(nozzle.Value, "the engine stopped");
                g.stopped.Add(nozzle.Key);
            }
        }

        private void LogIgnition(int firingNozzles)
        {
            bool firing = firingNozzles > 0;
            if (firing && !wasFiring) ignitionSamples = 8;
            wasFiring = firing;
            if (ignitionSamples <= 0) return;
            ignitionSamples--;
            Debug.Log(string.Format("[PlumeTrails] ignition tick {0}/8 sim={1:F3}s altitude={2:F3}m vertical={3:F3}m/s surface={4:F3}m/s nozzles={5}",
                8 - ignitionSamples, Time.fixedTime, vessel.altitude, vessel.verticalSpeed, vessel.srfSpeed, firingNozzles));
        }

        private float SizeMultiplierForSpeed(float speed)
        {
            if (speed <= SmokeTuning.SpeedBillowMin) return 1f;
            if (speed >= SmokeTuning.SpeedThinTrailMax) return SmokeTuning.ThinTrailSizeMult;
            float t = (speed - SmokeTuning.SpeedBillowMin) / (SmokeTuning.SpeedThinTrailMax - SmokeTuning.SpeedBillowMin);
            return Mathf.Lerp(1f, SmokeTuning.ThinTrailSizeMult, t);
        }

        // How much smoke a motor puts out for the thrust it is delivering. Shape from Avalanche's SolidSmoke emission curve (power: 1 -> 1, 0.01 -> 0.2, 0 -> 0): a
        // motor still coughing out its last few percent of thrust is still visibly smoking.
        private static float EmissionForThrust(float thrustFraction)
        {
            if (thrustFraction <= 0f) return 0f;
            if (thrustFraction < 0.01f) return Mathf.Lerp(0f, 0.2f, thrustFraction / 0.01f);
            return Mathf.Lerp(0.2f, 1f, (thrustFraction - 0.01f) / 0.99f);
        }

        // Air density at the vessel as a fraction of the body's sea level, 0..1.
        private static float RelativeAirDensity(Vessel v)
        {
            if (v.mainBody == null || !v.mainBody.atmosphere) return 0f;
            double asl = v.mainBody.atmDensityASL;
            if (asl <= 0.0) return 0f;
            return Mathf.Clamp01((float)(v.atmDensity / asl));
        }

        // Avalanche's density curve (1 -> 2.5, 0.05 -> 2, 0 -> 0, normalised): nearly flat through the lower atmosphere, then falling to nothing in vacuum.
        private static float EmissionForAtmosphere(bool hasAtmosphere, float rel)
        {
            if (!hasAtmosphere) return SmokeTuning.AirlessBodyPlume ? 1f : 0f;
            if (rel < 0.05f) return Mathf.Lerp(0f, 0.8f, rel / 0.05f);
            return Mathf.Lerp(0.8f, 1f, (rel - 0.05f) / 0.95f);
        }

        private static Vector3 AirVelocityAt(Vessel v, Part part, Vector3 position)
        {
            Vector3 velocity = v.srf_velocity;
            Rigidbody rb = part != null ? part.rb : null;
            if (rb != null)
                velocity += Vector3.Cross(rb.angularVelocity, (Vector3)((Vector3d)position - v.CoMD));
            return velocity;
        }

        // Where a solid motor's exhaust comes to rest in the air, measured from the nozzle. Exhaust leaves the nozzle at ve = Isp * g0 relative to the ROCKET; relative to
        // the AIR it moves at u = vRocket + ve * exhaustDir and travels along u until drag stops it. At liftoff vRocket is ~0, so the smoke is thrown well clear of the
        // nozzle; climbing, the jet slows in the air frame and the smoke is laid closer and closer to the nozzle, until it is left hanging where the nozzle WAS. That is
        // why a real trail traces the flight path instead of the rocket's attitude. The stop distance scales with |u| and grows as the air thins (the plume flaring).
        private const float MinJetLength = 3f;
        private const float MaxThinAirStretch = 8f;

        private static void SolidJet(Vessel v, List<EngineSample> samples, Vector3 exhaustDir, Vector3 vel,
                                     out Vector3 jetDir, out float jetLength, out float airSpeed)
        {
            float ispSum = 0f;
            for (int i = 0; i < samples.Count; i++) ispSum += samples[i].isp;
            float isp = samples.Count > 0 ? ispSum / samples.Count : 0f;
            // An SRB in KSP sits around 250-270 s; if a part reports nothing usable, assume a typical one rather than collapsing the jet to zero.
            float ve = isp > 1f ? isp * 9.80665f : 2500f;

            float speed = vel.magnitude;

            Vector3 u = vel + exhaustDir * ve;
            airSpeed = u.magnitude;

            // DIRECTION: in the rocket's frame the exhaust leaves straight down the nozzle axis and the relative wind then bends it round to run along the wind. How
            // much of that happens near the nozzle is set by how much of the wind CROSSES the axis: flying straight nothing bends, in a hard turn the smoke is swept
            // sideways almost immediately. Bending toward the wind is the physically right sign.
            Vector3 windDir = speed > 1f ? -vel / speed : exhaustDir;
            Vector3 cross = vel - exhaustDir * Vector3.Dot(vel, exhaustDir);
            float crossSpeed = cross.magnitude;
            float bend = Mathf.Clamp01(SmokeTuning.SrbCrossflowBend * crossSpeed / (crossSpeed + 0.25f * ve));
            // Slerp is undefined for opposite vectors; that only happens flying tail-first, where there is no crossflow anyway.
            jetDir = Vector3.Dot(exhaustDir, windDir) > -0.9f ? Vector3.Slerp(exhaustDir, windDir, bend) : exhaustDir;

            float speedFraction = Mathf.Clamp01(airSpeed / ve);
            float rel = RelativeAirDensity(v);
            float thinAir = rel > 1e-4f ? Mathf.Clamp(1f / Mathf.Sqrt(rel), 1f, MaxThinAirStretch) : MaxThinAirStretch;
            jetLength = Mathf.Max(SmokeTuning.SpawnOffset * speedFraction * thinAir, MinJetLength);

            // THE BENT PLUME, from the motion of the gas. In the frame of the air the gas leaves at u0 = v + ve * e and flies straight on in that direction, slowing down
            // as it takes in air (u ~ r0 / (r0 + 0.1 s)); the time it needs for a path s is tau(s) = (s + 0.05 s^2 / r0) / u0 and the rocket has moved on by v * tau. In the
            // frame of the rocket the gas is at X(s) = u0_hat * s - v * tau(s): along the axis first, then turning over towards the wake. The chord of this curve, as long
            // as the jet is, sets the direction of the smoke's start.
            if (SmokeTuning.PhysicalJetBend && speed > 3f && airSpeed > 10f)
            {
                float sumD2 = 0f;
                for (int i = 0; i < samples.Count; i++) { float rd = 0.5f * Mathf.Max(samples[i].nozzleDiameter, 0.3f); sumD2 += rd * rd; }
                float r0 = Mathf.Clamp(Mathf.Sqrt(sumD2), 0.6f, 8f);
                Vector3 uHat = u / airSpeed;
                float k = Mathf.Max(SmokeTuning.SrbCrossflowBend, 0f) * 0.5f;       // 2 = the physical curve, less = a straighter plume
                float lo = 0f, hi = Mathf.Min(jetLength * 40f, 4000f);
                Vector3 xe = uHat * hi - vel * k * (hi + 0.05f * hi * hi / r0) / airSpeed;
                if (xe.magnitude > jetLength)
                {
                    for (int it = 0; it < 26; it++)
                    {
                        float mid = 0.5f * (lo + hi);
                        Vector3 xm = uHat * mid - vel * k * (mid + 0.05f * mid * mid / r0) / airSpeed;
                        if (xm.magnitude < jetLength) lo = mid; else hi = mid;
                    }
                    Vector3 xs = uHat * hi - vel * k * (hi + 0.05f * hi * hi / r0) / airSpeed;
                    if (xs.sqrMagnitude > 1e-6f) jetDir = Vector3.Slerp(jetDir, xs.normalized, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 15f, speed)));
                }
            }
        }

        // THE SHAPE OF THE JET from the nozzle to the emission point, for the root of the trail: it leaves the nozzle along the exhaust axis and arrives at the emission
        // point already running along the trail (against the flight path). A cubic Hermite curve with these two tangents: flying straight it is a straight line, in a hard
        // turn the exhaust leaves sideways and curls round into the track of the rocket.
        private static void JetCurve(Vector3 vel, Vector3 exhaustDir, Vector3 nozzle, Vector3 emission, int n, List<Vector3> pts)
        {
            pts.Clear();
            Vector3 chord = emission - nozzle;
            float len = chord.magnitude;
            float speed = vel.magnitude;
            Vector3 wake = speed > 0.01f ? Vector3.Slerp(exhaustDir, -vel / speed, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 20f, speed))) : exhaustDir;
            // The first capsule follows the current gimbal axis exactly.
            Vector3 basePoint = nozzle + exhaustDir * Mathf.Min(len * 0.18f, 3f);
            pts.Add(nozzle);
            Vector3 remainder = emission - basePoint;
            float remainingLength = remainder.magnitude;
            Vector3 m0 = exhaustDir * remainingLength, m1 = wake * remainingLength;
            for (int i = 0; i < n - 1; i++)
            {
                float t = i / (float)(n - 2), t2 = t * t, t3 = t2 * t;
                pts.Add(basePoint + (t3 - 2f * t2 + t) * m0 + (-2f * t3 + 3f * t2) * remainder + (t3 - t2) * m1);
            }
        }
        private readonly List<Vector3> jetPts = new List<Vector3>();

        // The radius the smoke is released with: the jet entrains air on its way to the release point (Ricou & Spalding), which dilutes and cools it; the mass of one
        // slice of it at the resulting density gives the radius. The equivalent nozzle exit comes from mass continuity (mdot = rho_e pi d^2 / 4 ve), so it follows the
        // thrust and Isp KSP reports, whatever size the part model has. The atmosphere depends only on altitude: cached on a 4 m grid, flushed twice a second.
        private readonly Dictionary<int, Vector2> ambCache = new Dictionary<int, Vector2>();
        private float ambCacheFlush;
        private CelestialBody ambCacheBody;

        private Vector2 AmbientAt(Vector3 releasePos)
        {
            CelestialBody body = vessel.mainBody;
            if (body == null || !body.atmosphere) return new Vector2(0f, 3f);
            if (ambCacheBody != body || Time.time - ambCacheFlush > 0.5f)
            {
                ambCache.Clear();
                ambCacheBody = body;
                ambCacheFlush = Time.time;
            }
            double altitude = body.GetAltitude(releasePos);
            if (altitude >= body.atmosphereDepth) return new Vector2(0f, 3f);
            double band = altitude * 0.25;
            int key = (int)System.Math.Floor(band);
            return Vector2.Lerp(AmbientSample(body, key), AmbientSample(body, key + 1), (float)(band - key));
        }

        private Vector2 AmbientSample(CelestialBody body, int key)
        {
            Vector2 pt;
            if (!ambCache.TryGetValue(key, out pt))
            {
                double aq = key * 4.0;
                pt = new Vector2(Mathf.Max((float)body.GetPressure(aq), 0f), Mathf.Max((float)body.GetTemperature(aq), 3f));
                ambCache[key] = pt;
            }
            return pt;
        }

        private static float RelativeAirDensity(CelestialBody body, Vector2 ambient)
        {
            if (body == null || !body.atmosphere || body.atmDensityASL <= 0.0 || ambient.x <= 0f) return 0f;
            return Mathf.Clamp01((float)(body.GetDensity(ambient.x, ambient.y) / body.atmDensityASL));
        }

        private static float PhysicalJetRadius(Vector2 ambient, float ve, float xs, float mdot0, float lookScale)
        {
            float P = Mathf.Max(ambient.x * 1000f, 0.5f), T = ambient.y;
            float rhoAir = Mathf.Max(P / (PuffPhysics.RAir * T), 1e-6f);
            float Te = SmokeTuning.PhysExhaustTemp;
            float rhoE = P / (PuffPhysics.RExhaust * Te);
            float dEff = Mathf.Sqrt(4f * Mathf.Max(mdot0, 1f) / (Mathf.PI * rhoE * Mathf.Max(ve, 100f)));
            float D0 = PuffPhysics.JetDilution(xs, dEff, rhoAir, rhoE, SmokeTuning.PhysMaxDilution);
            float T0 = (Te + (D0 - 1f) * T) / D0;
            float M0 = Mathf.Max(D0 * mdot0 * SmokeTuning.SpawnInterval, 1f);
            float Me = M0 / D0;
            float rho0 = PuffPhysics.Density(P, T0, Me, M0);
            return PuffPhysics.RadiusFromMass(M0, rho0) * SmokeTuning.PhysRadiusScale * lookScale;
        }

        private void FixedUpdate()
        {
            // the mod is off: the smoke is hidden once and nothing else is done (no timer, no log, no walk over the parts)
            if (!ModSettings.Enabled)
            {
                if (!hiddenWhenOff) { CapsuleTrail.Instance.HideWhenOff(); hiddenWhenOff = true; }
                return;
            }
            hiddenWhenOff = false;
            if (!HighLogic.LoadedSceneIsFlight) return;
            if (vessel == null || !vessel.loaded) return;
            // Debris is skipped only when it has no engines: a jettisoned booster becomes VesselType.Debris the moment it separates, and a blanket skip is why a
            // still-burning booster left no trail.
            if (vessel.vesselType == VesselType.Debris && !EngineClusterUtils.HasEngine(vessel)) return;

            int revision = EngineClusterUtils.Revision(vessel);
            if (revision != lastRevision)
            {
                RecomputeGroups();
                lastRevision = revision;
            }

            bool hasAir = SmokeTuning.AirlessBodyPlume || (vessel.mainBody != null && vessel.mainBody.atmosphere);
            // and not above the atmosphere of the body (spawnMaxAltitude is one fixed number; bodies differ)
            bool inAir = vessel.mainBody != null && (vessel.mainBody.atmosphere ? vessel.altitude < vessel.mainBody.atmosphereDepth : SmokeTuning.AirlessBodyPlume);
            bool canSpawn = hasAir && inAir && vessel.altitude <= spawnMaxAltitude;

            float dt0 = TimeWarp.fixedDeltaTime;
            bool logThisFrame = false;
            if (SmokeTuning.DebugLogging)
            {
                debugLogTimer -= TimeWarp.fixedDeltaTime;
                if (debugLogTimer <= 0f) { logThisFrame = true; debugLogTimer = 1f; }
            }

            liveSampleBuffer.Clear();
            List<EngineSample> liveSamples = canSpawn ? EngineClusterUtils.GatherEngineSamples(vessel, false, liveSampleBuffer) : liveSampleBuffer;
            if (SmokeTuning.DebugLogging && vessel == FlightGlobals.ActiveVessel)
                LogIgnition(liveSamples.Count);
            float sizeMultiplier = SizeMultiplierForSpeed((float)vessel.srfSpeed);
            if (logThisFrame)
                Debug.Log(string.Format("[PlumeTrails] vessel={0} alt={1:F0} speed={2:F0} sizeMult={3:F2} canSpawn={4} engines={5} groups={6}",
                    vessel.vesselName, vessel.altitude, vessel.srfSpeed, sizeMultiplier, canSpawn, liveSamples.Count, trackedGroups.Count));

            trailCandidates.Clear();
            foreach (TrackedGroup g in trackedGroups)
            {
                g.throttle = 0f;
                if (canSpawn)
                {
                    EngineClusterUtils.FilterSamplesByPartIds(liveSamples, g.partIds, g.samples);
                    g.throttle = EngineClusterUtils.ComputeMaxThrottle(g.samples);
                }
                if (!canSpawn || g.samples.Count == 0 || g.throttle < minThrottle)
                {
                    g.smoothedJetOffset = null;
                    continue;
                }
                if (SmokeTuning.NewTrail) trailCandidates.AddRange(g.samples);
            }

            // Smoke grouping is spatial and can span separate haze/light groups.
            trailMerges.Update(trailCandidates, CapsuleTrail.Instance, RelativeAirDensity(vessel), ref nextTrailKey);
            foreach (TrackedGroup g in trackedGroups)
            {
                bool emitting = canSpawn && g.samples.Count > 0 && g.throttle >= minThrottle;
                EndStopped(g, emitting);
                if (!emitting) continue;
                groupsEmitting++;
                EmitGroup(g, g.samples, g.throttle, sizeMultiplier);
            }
            trailMerges.Emit(CapsuleTrail.Instance, vessel.mainBody);
            if (canSpawn && SmokeTuning.NewTrail) EmitTailOff();
            if (canSpawn && SmokeTuning.NewTrail && SmokeTuning.PadSmoke) EmitPad(liveSamples);
            if (SmokeTuning.GroundDust && vessel.mainBody != null && GroundDust.Near(vessel))
            {
                EngineClusterUtils.Below under = EngineClusterUtils.Beneath(canSpawn ? liveSamples : EngineClusterUtils.GatherEngineSamples(vessel, false, liveSampleBuffer), vessel.upAxis);
                if (!OnSite(under.at)) dust.Emit(vessel, under, GroundDust.Air(vessel));
            }

            emitLogTimer -= dt0;
            if (emitLogTimer <= 0f && liveSamples.Count > 0)
            {
                emitLogTimer = 5f;
                int solid = 0;
                for (int i = 0; i < liveSamples.Count; i++) if (liveSamples[i].kind == PlumeKind.Solid) solid++;
                Debug.Log(string.Format("[PlumeTrails] emit: {0} firing nozzles ({1} solid), {2} groups, {3} emitting, trails pushed {4}, skipped by engine type {5} (trail only from solids: {6})",
                    liveSamples.Count, solid, trackedGroups.Count, groupsEmitting, trailsPushed, trailsSkippedByType, SmokeTuning.TrailOnlySolid));
                trailsPushed = 0; trailsSkippedByType = 0; groupsEmitting = 0;
            }

            for (int i = trackedGroups.Count - 1; i >= 0; i--)
                if (trackedGroups[i].partIds.Count == 0) { EndGroup(trackedGroups[i]); trackedGroups.RemoveAt(i); }
        }

        private readonly Dictionary<PadExits.Pad, int> padKeys = new Dictionary<PadExits.Pad, int>();      // the first chain key of the openings of a pad
        private float nextPadSearch;

        private static readonly Color trenchFire = new Color(1f, 0.7f, 0.32f);      // the light of the fire in the openings
        // the exhaust that falls into the flame trench of a pad comes out of its openings (PadJet), the rest runs out over the ground
        private void EmitPad(List<EngineSample> samples)
        {
            float air = RelativeAirDensity(vessel);
            if (air >= 0.05f && Time.time >= nextPadSearch && PadExits.Near(vessel)) { nextPadSearch = Time.time + 3f; PadExits.Search(vessel.CoM); }
            if (samples.Count == 0 || air < 0.05f) return;
            float inTrenches = 0f;
            foreach (PadExits.Pad pad in PadExits.Pads)
            {
                if (!pad.Usable) continue;
                Transform frame = pad.frame;
                Vector3 centre = frame.TransformPoint(pad.centre), up = FlightGlobals.getUpAxis(centre);
                float thrust = 0f, caught = 0f, solid = 0f;
                for (int i = 0; i < samples.Count; i++)
                {
                    EngineSample s = samples[i];
                    float down = -Vector3.Dot(s.forward.normalized, up);
                    if (down < 0.5f) continue;
                    float height = Vector3.Dot(s.position - centre, up);
                    float miss = pad.Miss(Vector3.ProjectOnPlane(s.position + s.forward.normalized * (height / down) - centre, up));
                    float into = s.thrustKN * PadJet.Share(pad.Opening, miss, 0.5f * s.nozzleDiameter, height);
                    thrust += s.thrustKN; caught += into;
                    if (s.isSolid) solid += into;
                }
                if (caught <= 0f) continue;
                inTrenches += caught;
                int exits = pad.at.Count;
                bool thick = solid > 0.5f * caught;
                float share = caught / thrust, speed = PadJet.ExitSpeed(caught, exits, pad.exitRadius), density = PadJet.Density(speed, share, thick);
                if (speed < PadJet.LeastSpeed || density < 0.02f) continue;      // the chains time out
                int first;
                if (!padKeys.TryGetValue(pad, out first)) { padKeys[pad] = first = nextTrailKey; nextTrailKey += exits; }
                for (int i = 0; i < exits; i++)
                {
                    float side, rise, pulse;
                    PadJet.Sway(Time.time, i, out side, out rise, out pulse);
                    Vector3 at = frame.TransformPoint(pad.at[i]), outward = frame.TransformDirection(pad.direction[i]);
                    CapsuleTrail.TrailMotion motion = default(CapsuleTrail.TrailMotion);
                    motion.direction = outward + Vector3.Cross(up, outward) * side + up * rise;
                    motion.turned = frame.TransformDirection(pad.turned[i]); motion.turnAt = pad.turnAt[i];
                    motion.jet = TrailJet.Make(pad.exitRadius, speed * pulse, 0f, air); motion.jet.mixingLoss = PadJet.Mixing;
                    motion.push = 1f;
                    motion.life = PadJet.Life(thick); motion.lift = PadJet.Lift(thick); motion.every = PadJet.Interval(exits);
                    motion.evaporation = PadJet.Evaporation(thick); motion.fire = PadJet.Fire(speed, share, thick);
                    CapsuleTrail.Instance.Push(first + i, vessel.mainBody, at, pad.exitRadius, density, false, pad.exitRadius, motion, PlumeKind.Solid,
                        CapsuleTrail.TrailPhase.Independent, PadJet.Expansion(motion.jet.stopRadius));
                    jetPts.Clear(); jetPts.Add(at);      // no root, only the link from the newest node to the opening
                    CapsuleTrail.Instance.TrySetHead(first + i, jetPts, pad.exitRadius, pad.exitRadius, density, Color.clear, pad.exitRadius, false);
                    EngineLights.Report(-1000000 - first - i, frame, at, trenchFire, PadJet.LampRange(pad.exitRadius), PadJet.LampPower * density);
                }
            }
            EmitGround(samples, inTrenches, air);
        }

        private double siteLatitude, siteLongitude, siteAltitude;        // where this vessel last stood on a launch site, or what was built where its exhaust hits
        private bool hasSite, bareSite; private CelestialBody siteBody;      // bareSite: the bare ground of a planet, its cloud is dust
        private readonly PadFlow flow = new PadFlow();                   // where the exhaust runs from there, measured from the site
        private Vector3d siteAt;
        private PadFlow.Ray siteRay;
        private const float SiteRadius = 150f, GroundReach = 250f;
        private readonly GroundDust dust = new GroundDust();

        // worked out afresh each time: the game moves its origin, and siteAt is only kept up to date in air
        private bool OnSite(Vector3 at)
        {
            if (!hasSite || !SmokeTuning.PadSmoke || siteBody != vessel.mainBody) return false;
            Vector3d site = siteBody.GetWorldSurfacePosition(siteLatitude, siteLongitude, siteAltitude);
            return Vector3.ProjectOnPlane((Vector3)(at - site), vessel.upAxis).magnitude <= SiteRadius;
        }

        private void SetSite(CelestialBody world, Vector3d place, bool bare = false)
        {
            bareSite = bare;
            world.GetLatLonAlt(place, out siteLatitude, out siteLongitude, out siteAltitude);
            siteAt = place; hasSite = true; siteBody = world;
            siteRay = (Vector3 from, Vector3 way, float length, out float d, out Vector3 n) => SurfaceProbe.Along((Vector3)(siteAt + from), way, length, out d, out n);
            flow.Forget();
        }

        // What misses the trench hits the ground under the rocket and runs on where the site lets it (PadFlow): smoke or steam on launch sites and on whatever is built (a
        // landing pad), on the bare ground of a planet the dust it tears loose (DustLaw).
        private void EmitGround(List<EngineSample> samples, float inTrenches, float air)
        {
            CelestialBody world = vessel.mainBody;
            siteAt = world.GetWorldSurfacePosition(siteLatitude, siteLongitude, siteAltitude);
            EngineClusterUtils.Below under = EngineClusterUtils.Beneath(samples, vessel.upAxis);
            float left = under.thrust - inTrenches;
            if (left <= 1f) return;
            Vector3 at = under.at, along = under.along, up = vessel.upAxis;
            float distance; Vector3 slope; Collider surface;
            if (!SurfaceProbe.Along(at, along, GroundReach, out distance, out slope, out surface)) return;
            bool built = surface.GetComponentInParent<PQ>() == null, stands = vessel.situation == Vessel.Situations.PRELAUNCH || !string.IsNullOrEmpty(vessel.landedAt);
            Vector3 hit = at + along * distance;
            if (bareSite && (built || (world.ocean && world.GetAltitude(hit) < 0.0))) hasSite = bareSite = false;      // from the ground onto a pad, or out over the sea
            if (built && stands && (!hasSite || (vessel.CoMD - siteAt).magnitude > 20.0)) SetSite(world, vessel.CoMD);
            else if (!OnSite(at))
            {
                if (!built && (!SmokeTuning.GroundDust || (world.ocean && world.GetAltitude(hit) < 0.0) || SurfaceProbe.OnShip(vessel, at, along, distance))) return;
                SetSite(world, hit, !built);
            }
            if (bareSite) CapsuleTrail.DustColour = dust.Colour(surface.GetComponentInParent<PQ>(), hit);

            bool thick = under.solid > 0.5f * under.thrust;
            float nozzle = Mathf.Sqrt(under.area), radius = PadJet.GroundRadius(nozzle, distance), trenches = 0f;
            flow.Update(siteRay, (Vector3)(at - siteAt), along, up, distance, PadJet.JetRadius(nozzle, distance));
            foreach (PadFlow.Way way in flow.Ways) if (PadJet.Trench(way.halfWidth, radius)) trenches += way.share;
            foreach (PadFlow.Way way in flow.Ways)
            {
                float width, speed, dense, fire, side, rise, pulse;
                bool trench = PadJet.WayJet(left, way.share, trenches, way.halfWidth, radius, thick, out width, out speed, out dense, out fire);
                if (bareSite) { dense = DustLaw.CloudDensity(left, nozzle, distance, air); fire = 0f; }
                way.shown = PadJet.GroundEase(way.shown, dense, TimeWarp.fixedDeltaTime);
                if (speed < PadJet.LeastSpeed || way.shown < PadJet.GroundTrace) continue;      // the chain times out
                if (way.key < 0) { way.key = nextTrailKey++; way.dense = dense; }
                way.dense = PadJet.Eased(way.dense, dense, TimeWarp.fixedDeltaTime);      // a steep fall along the cloud was seen as a jump whenever a node in it went
                if (!trench) { width *= PadJet.GroundWidth(way.shown); dense = Mathf.Max(way.dense, PadJet.LeastGround); } else dense = way.dense * way.shown;
                PadExits.HideDust(at + along * distance);
                Vector3 from = trench ? (Vector3)(siteAt + way.at) : at + along * distance + up * (0.3f * radius);      // in the open it is one cloud from where it hits
                PadJet.Sway(Time.time, way.key, out side, out rise, out pulse);
                CapsuleTrail.TrailMotion motion = default(CapsuleTrail.TrailMotion);
                motion.direction = way.direction.normalized + Vector3.Cross(up, way.direction.normalized) * (trench ? 0.3f * side : side);
                motion.turned = way.turned; motion.turnAt = way.turnAt;
                motion.jet = TrailJet.Make(width, speed * pulse, 0f, air); motion.jet.mixingLoss = trench ? PadJet.Mixing : PadJet.GroundMixing;
                motion.push = 1f;
                motion.life = PadJet.Life(thick); motion.lift = trench ? PadJet.Lift(thick) : PadJet.GroundLift(thick); motion.evaporation = PadJet.Evaporation(thick);
                motion.every = trench ? PadJet.Interval(flow.Ways.Count) : PadJet.GroundInterval; motion.fire = fire;
                if (bareSite) { motion.dust = 1f; motion.jet = TrailJet.Make(width, DustLaw.CloudSpeed * speed * pulse, 0f, air); motion.jet.mixingLoss = DustLaw.CloudMixing; motion.life = DustLaw.CloudLife; motion.lift = DustLaw.CloudLift; motion.evaporation = DustLaw.CloudThins; }
                CapsuleTrail.Instance.Push(way.key, world, from, width, dense, false, width, motion, PlumeKind.Solid, CapsuleTrail.TrailPhase.Independent, PadJet.Expansion(motion.jet.stopRadius));
                jetPts.Clear(); jetPts.Add(from);      // no root, only the link from the newest node
                CapsuleTrail.Instance.TrySetHead(way.key, jetPts, width, width, dense, Color.clear, width, false);
                if (trench && !bareSite) EngineLights.Report(-1000000 - way.key, world.bodyTransform, from, trenchFire, PadJet.LampRange(width), PadJet.LampPower * dense);
            }
        }

        private void EmitGroup(TrackedGroup g, List<EngineSample> groupSamples, float aggThrottle, float sizeMultiplier)
        {
            Vector3 centroid = EngineClusterUtils.ComputeCentroid(groupSamples);
            float dt = TimeWarp.fixedDeltaTime;

            float thrustSum = 0f;
            for (int si = 0; si < groupSamples.Count; si++) thrustSum += groupSamples[si].thrustFraction;
            float groupThrust = thrustSum / groupSamples.Count;
            float lookSize, lookDensity, steamShare, exhaustWater, visDilution;
            EngineClusterUtils.GroupLook(groupSamples, out lookSize, out lookDensity, out steamShare, out exhaustWater, out visDilution);
            float emitDensity = EmissionForThrust(groupThrust) * lookDensity;

            // The filtered vectors turn with the rocket: the filters damp gimbal jitter, they must not lag its rotation (filtered in the world frame, a spin of
            // 180 deg/s left the start of the smoke 19 degrees behind the nozzle).
            Quaternion rotation = vessel.transform.rotation;
            if (g.lastRotation.HasValue)
            {
                Quaternion turned = rotation * Quaternion.Inverse(g.lastRotation.Value);
                if (g.smoothedForward.HasValue) g.smoothedForward = turned * g.smoothedForward.Value;
                if (g.smoothedJetOffset.HasValue) g.smoothedJetOffset = turned * g.smoothedJetOffset.Value;
            }
            g.lastRotation = rotation;

            Vector3 rawForward = EngineClusterUtils.ComputeAverageForward(groupSamples);
            Vector3 avgForward = g.smoothedForward.HasValue
                ? Vector3.Slerp(g.smoothedForward.Value, rawForward, 1f - Mathf.Exp(-dt * SpawnForwardSmoothRate))
                : rawForward;
            g.smoothedForward = avgForward;

            // where the smoke starts: the jet stops in the air (SolidJet), the offset VECTOR low-passed (steering an attitude change straight into the spawn point makes the
            // newest smoke whip round the nozzle while the older smoke stays; filtering the vector handles direction and length together)
            Vector3 rawDir; float rawLen, jetAirSpeed;
            SolidJet(vessel, groupSamples, avgForward, AirVelocityAt(vessel, groupSamples[0].part, centroid),
                out rawDir, out rawLen, out jetAirSpeed);
            Vector3 target = rawDir * rawLen;
            float alpha = 1f - Mathf.Exp(-dt / Mathf.Clamp(SmokeTuning.SrbTurnSmoothing, 0.01f, 0.12f));
            g.smoothedJetOffset = g.smoothedJetOffset.HasValue ? Vector3.Lerp(g.smoothedJetOffset.Value, target, alpha) : target;
            Vector3 smoothed = g.smoothedJetOffset.Value;
            float standoff = Mathf.Max(smoothed.magnitude, MinJetLength);
            Vector3 offsetDir = smoothed.sqrMagnitude > 1e-6f ? smoothed.normalized : rawDir;

            // WATERFALL: the smoke continues from where the flame ends. The flame's own length (read from the engine's Waterfall effect) sets the earliest point the smoke may
            // start, and what the heat haze and the flame light wrap around. Smoothed, because the flame follows the throttle.
            float flameLen = 0f, flameWid = 0f;
            if (SmokeTuning.WaterfallIntegration) EngineClusterUtils.GroupFlame(groupSamples, out flameLen, out flameWid);
            g.smoothFlame += (flameLen - g.smoothFlame) * (1f - Mathf.Exp(-dt / 0.5f));
            if (g.smoothFlame < 0.05f) g.smoothFlame = 0f;
            g.smoothFlameW += (flameWid - g.smoothFlameW) * (1f - Mathf.Exp(-dt / 0.5f));
            if (g.smoothFlameW < 0.05f) g.smoothFlameW = 0f;
            float flameHandoff = g.smoothFlame * SmokeTuning.WaterfallHandoff;
            if (flameHandoff > standoff) standoff = flameHandoff;

            // Ground contact controls the impact light. The trail is released upstream
            // of that contact, so the emission point climbs with the nozzle from liftoff.
            float surfDist = SurfaceProbe.Along(centroid, offsetDir, standoff * 2.3f + 25f);
            bool surfaceClamped = surfDist > 0f && surfDist - 1f < standoff;
            float desiredStandoff = standoff;
            if (surfDist > 0f)
            {
                float clearanceLimit = surfDist * 0.5f;
                float blendWidth = Mathf.Max(desiredStandoff * 0.15f, 0.1f);
                float blend = Mathf.Clamp01(1f - Mathf.Abs(clearanceLimit - desiredStandoff) / blendWidth);
                standoff = Mathf.Min(clearanceLimit, desiredStandoff) - 0.25f * blendWidth * blend * blend;
            }
            bool trailNearSurface = standoff < desiredStandoff;
            // the flame is straight along the nozzle axis, only what lies beyond it bends with the air: the smoke then starts at the end of the flame, not beside it
            float straight = Mathf.Min(flameHandoff, standoff);
            Vector3 spawnOffset = avgForward * straight + offsetDir * (standoff - straight);
            Vector3 spawnPos = centroid + spawnOffset;

            // The nozzle-size factor follows the engines that are firing right now, so it jumps whenever one stops or a booster burns out; it is eased so the tip does not pop.
            float targetFactor = EngineClusterUtils.NozzleSizeFactor(groupSamples, g.partIds.Count) * lookSize;
            if (g.smoothFactor <= 0f) { g.smoothFactor = targetFactor; g.lastLoggedFactor = targetFactor; }
            if (Mathf.Abs(targetFactor - g.lastLoggedFactor) > 0.05f * Mathf.Max(g.lastLoggedFactor, 0.01f))
            {
                if (SmokeTuning.DebugLogging)
                    Debug.Log(string.Format("[PlumeTrails] nozzle size factor {0:F2} -> {1:F2} (firing engines={2}, group parts={3}, throttle={4:F2})",
                        g.lastLoggedFactor, targetFactor, groupSamples.Count, g.partIds.Count, aggThrottle));
                g.lastLoggedFactor = targetFactor;
            }
            g.smoothFactor += (targetFactor - g.smoothFactor) * (1f - Mathf.Exp(-dt / Mathf.Max(SmokeTuning.NozzleFactorEase, 0.05f)));
            float sizeFactor = g.smoothFactor;

            if (SmokeTuning.HeatHaze)
            {
                // the hot region is a cone from the nozzle: as wide as the nozzle at the exit, widening as it mixes; fades out in thin air (no air, no refraction) and with throttle
                float hazeD = Mathf.Max(EngineClusterUtils.NozzleSizeFactor(groupSamples, g.partIds.Count) * SmokeTuning.NozzleReferenceDiameter, 0.3f);
                float hazeAir = Mathf.Sqrt(Mathf.Clamp01((float)vessel.atmDensity));
                float hazeLen = Mathf.Clamp(hazeD * SmokeTuning.HeatHazeLengthDiameters, 4f, 150f);
                float hazeR0 = hazeD * 0.5f, hazeR1 = hazeD * 1.3f;
                if (g.smoothFlame > 0.5f)
                {
                    // wrap the flame that is actually on screen: a shimmer over the flame, not over the whole column
                    hazeLen = Mathf.Clamp(g.smoothFlame * SmokeTuning.WaterfallHazeLength, hazeD * 3f, 80f);
                    hazeR0 = Mathf.Clamp(flameWid * 0.2f, hazeD * 0.4f, 4f);
                    hazeR1 = Mathf.Clamp(flameWid * 0.4f, hazeR0 * 1.6f, 9f);
                }
                HeatHazeRegistry.Report(unchecked((int)vessel.persistentId * 31 + g.id), groupSamples[0].nozzleTransform, centroid, avgForward, hazeLen, hazeR0, hazeR1, aggThrottle * hazeAir * SmokeTuning.HeatHazeStrength);
            }

            // the colour of what is burning, for the glow of the trail's root and for a real light in the scene
            Color flameRgb; float lightMul;
            EngineClusterUtils.GroupFlameColor(groupSamples, out flameRgb, out lightMul);
            ReportLight(g, groupSamples, aggThrottle, flameRgb, centroid, avgForward, offsetDir, surfaceClamped, surfDist, sizeFactor);

            if (!SmokeTuning.NewTrail) return;
            Vector2 ambient = AmbientAt(spawnPos);
            float relativeAir = RelativeAirDensity(vessel.mainBody, ambient);
            // The radius the smoke is released with: from the jet physics (see PhysicalJetRadius), else a fixed fraction of the nozzle size.
            float currentRadius = SmokeTuning.StartSize * sizeFactor * sizeMultiplier;
            if (SmokeTuning.PhysicsMode)
            {
                float ispS = 0f, thrustN = 0f;
                for (int si = 0; si < groupSamples.Count; si++) { ispS += groupSamples[si].isp; thrustN += groupSamples[si].thrustKN * 1000f; }
                float ispAvg = ispS / groupSamples.Count;
                float ve = ispAvg > 1f ? ispAvg * 9.80665f : 2500f;
                float r = PhysicalJetRadius(ambient, ve, Mathf.Max(standoff, 3f), thrustN / ve, lookSize);
                if (r > 0.05f) currentRadius = r;
            }

            // WATERFALL: where the smoke takes over, it is as wide as the flame is there (high up the flame is a wide bell, far wider than the nozzle), capped so that
            // one oversized effect box cannot make a giant column
            if (g.smoothFlameW > 0f && SmokeTuning.WaterfallHandoffWidth > 0f)
                currentRadius = Mathf.Max(currentRadius, Mathf.Min(0.5f * g.smoothFlameW * SmokeTuning.WaterfallHandoffWidth, 0.5f * Mathf.Min(CapsuleTrail.JetRadius, SmokeTuning.NewTrailMaxRadius)));

            float groundEase = surfDist > 0f
                ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((surfDist - desiredStandoff - 1f) / 15f))
                : 1f;
            EmitTrail(g, groupSamples, aggThrottle, emitDensity, relativeAir, currentRadius, sizeFactor,
                avgForward, offsetDir, spawnOffset, flameRgb, trailNearSurface, groundEase);
        }

        // The scene light of the flame: with Waterfall it follows Waterfall's own flame light (read, not guessed from the thrust), without it a physical estimate;
        // where the jet meets the ground a second light lights the structure around it.
        private void ReportLight(TrackedGroup g, List<EngineSample> groupSamples, float aggThrottle, Color flameRgb, Vector3 centroid, Vector3 avgForward,
                                 Vector3 offsetDir, bool surfaceClamped, float surfDist, float sizeFactor)
        {
            // the luminous power of the flame from the jet power of the engines (F * ve / 2) times the share that leaves as visible light (the hot alumina of a solid
            // motor glows brightly, hydrogen hardly at all), inverse-square physics: the intensity is the illuminance at 10 m, the range is where the light drops below
            // what the eye notices
            float lumW = 0f;
            for (int li = 0; li < groupSamples.Count; li++)
            {
                PlumeKind lk = groupSamples[li].kind;
                if (SmokeTuning.TrailOnlySolid && lk != PlumeKind.Solid) continue;      // "Solid boosters" in the window: liquid engines get no light of ours
                float radFrac = lk == PlumeKind.Solid ? 0.06f : lk == PlumeKind.Kerolox ? 0.025f : lk == PlumeKind.Methalox ? 0.012f : lk == PlumeKind.Hypergolic ? 0.02f : 0.003f;
                float jetW = 0.5f * groupSamples[li].thrustKN * 1000f * Mathf.Max(groupSamples[li].isp, 150f) * 9.80665f;
                lumW += jetW * radFrac * Mathf.Clamp01(groupSamples[li].thrustFraction > 0f ? groupSamples[li].thrustFraction : aggThrottle);
            }
            if (lumW <= 0f) return;      // nothing that counts is burning: no lamp (the old one goes out by itself)
            float airDim = Mathf.Lerp(0.5f, 1f, Mathf.Clamp01((float)vessel.atmDensity * 2f));       // in thin air the flame is bigger but fainter
            float lightRange = Mathf.Clamp(Mathf.Sqrt(lumW / (4f * Mathf.PI * 0.35f)), 25f, 1500f);
            float lightPower = Mathf.Clamp(lumW / (4f * Mathf.PI * 100f) / 1.1e4f, 0f, 10f) * airDim;
            if (WaterfallBridge.Available)
            {
                float wi = 0f, wr = 0f; int wn = 0; HashSet<uint> seen = lightPartScratch; seen.Clear();
                for (int li = 0; li < groupSamples.Count; li++)
                {
                    uint pid = groupSamples[li].partId;
                    if (SmokeTuning.TrailOnlySolid && groupSamples[li].kind != PlumeKind.Solid) continue;
                    if (!seen.Add(pid)) continue;
                    Part wp = null;
                    for (int pi = 0; pi < vessel.parts.Count; pi++) if (vessel.parts[pi].flightID == pid) { wp = vessel.parts[pi]; break; }
                    Color c1; float i1, r1;
                    if (WaterfallBridge.ReadLight(wp, out c1, out i1, out r1) && i1 > 0f) { wi += i1; wr = Mathf.Max(wr, r1); wn++; }
                }
                if (wn > 0)
                {
                    lightPower = Mathf.Clamp(wi, 0f, 10f);
                    lightRange = Mathf.Clamp(wr, 25f, 1500f);
                }
            }
            int key = unchecked((int)vessel.persistentId * 31 + g.id);
            EngineLights.Report(key, groupSamples[0].nozzleTransform, centroid + avgForward * Mathf.Max(g.smoothFlame * 0.4f, 2f), flameRgb, lightRange, lightPower);
            if (surfaceClamped && surfDist > 2f)
            {
                Vector3 hitL = centroid + offsetDir * Mathf.Max(surfDist - 1.5f, 1f);
                float impactRange = Mathf.Clamp(Mathf.Max(lightRange * 0.85f, 16f * Mathf.Max(sizeFactor, 0.3f)), 45f, 360f);
                Color hot = Color.Lerp(flameRgb, new Color(1f, 0.92f, 0.78f), 0.2f);
                EngineLights.Report(key + 100003, null, hitL, hot, impactRange, lightPower);
            }
        }

        private void EmitTrail(TrackedGroup g, List<EngineSample> groupSamples, float aggThrottle, float emitDensity, float relativeAir, float currentRadius, float sizeFactor,
                               Vector3 avgForward, Vector3 offsetDir, Vector3 spawnOffset, Color flameRgb, bool trailNearSurface, float groundEase)
        {
            if (groupSamples.Count == 0) return;

            float glowK = Mathf.Clamp01(aggThrottle) * Mathf.Lerp(0.4f, 1f, Mathf.Clamp01((float)vessel.atmDensity * 3f));
            bool root = SmokeTuning.NewTrailRoot;

            float inverseNozzleScale = 1f / Mathf.Sqrt(groupSamples.Count);
            float capBase = Mathf.Max(currentRadius * inverseNozzleScale, 0.5f);
            float nozR1 = Mathf.Max(sizeFactor * SmokeTuning.NozzleReferenceDiameter * 0.5f * inverseNozzleScale, 0.3f);
            float baseD = Mathf.Clamp(emitDensity, 0f, 1.5f);
            float atmosphereEmission = EmissionForAtmosphere(vessel.mainBody.atmosphere, relativeAir);
            if (baseD <= 0f || atmosphereEmission <= 0f) return;
            float speed = (float)vessel.srfSpeed;
            // Ramp up ejection after liftoff. At low speed a full-strength kick
            // can move adjacent samples past one another as the pad fade changes.
            float takeoffEase = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 25f, speed));
            float push = Mathf.Max(SmokeTuning.NewTrailJetPush, 0f) * Mathf.Lerp(0.25f, 1f, takeoffEase) * groundEase;
            CapsuleTrail trail = CapsuleTrail.Instance;
            for (int si = 0; si < groupSamples.Count; si++)
            {
                EngineSample nozzle = groupSamples[si];
                int nozzleKey;
                float density = nozzle.TrailDensity;
                if (density < 0.02f)
                {
                    if (g.nozzleKeys.TryGetValue(nozzle.nozzleId, out nozzleKey))
                        trail.EndChain(nozzleKey, "no smoke for this propellant");
                    trailsSkippedByType++;
                    continue;
                }
                if (!g.nozzleKeys.TryGetValue(nozzle.nozzleId, out nozzleKey))
                {
                    // a separated or regrouped booster goes on with its own chain: a new one started a tick or more later and left a gap
                    nozzleKey = ChainOf(nozzle);
                    g.nozzleKeys.Add(nozzle.nozzleId, nozzleKey);
                }
                trailsPushed++;
                float capR1 = Mathf.Max(capBase * SmokeTuning.TrailSize(nozzle.kind), 0.5f);
                float capD1 = baseD * density * atmosphereEmission;
                // Each root leaves along its own current nozzle axis, including gimbal motion.
                Vector3 nozzleForward = nozzle.forward.normalized;
                float isp = nozzle.isp;
                float exhaustSpeed = isp > 1f ? isp * 9.80665f : 2500f;
                Quaternion tilt = trailNearSurface ? Quaternion.identity : Quaternion.FromToRotation(avgForward, nozzleForward);
                Vector3 nozzleSpawn = nozzle.position + tilt * spawnOffset;
                if (nozzle.kind == PlumeKind.Solid)
                    RememberSolidNozzle(nozzle, nozzleKey, capR1, nozR1, Mathf.Max(capR1 * 1.6f, 1.2f), baseD * density, flameRgb * glowK, tilt * spawnOffset);
                Vector3 airVelocity = AirVelocityAt(vessel, nozzle.part, nozzle.position);
                if (nozzle.kind != PlumeKind.Solid) capD1 *= PadJet.LeftBehind(Vector3.Dot(airVelocity, nozzleForward), trailNearSurface && SmokeTuning.PadSmoke);
                // the start radius of a trail from one nozzle is its own, not the 5 m minimum of the group trail: boosters a few metres apart would overlap into one
                // column from the first metre (the trails still merge as they widen, like the real plumes)
                float startRadius = Mathf.Max(capR1 * 1.6f, 1.2f);
                // THE JET of this nozzle, taken on where the smoke starts (the end of the flame): it moves through the air with the exhaust speed added to the speed of the rocket
                CapsuleTrail.TrailMotion motion = JetMotion(airVelocity, nozzleForward, exhaustSpeed, nozzle.nozzleDiameter * 0.5f,
                    Vector3.Distance(nozzle.position, nozzleSpawn), push, relativeAir);
                // thrown the way the emission point is bent: along the bare release axis the two laws met in a kink at an angle of attack
                motion.direction = tilt * offsetDir;
                // LIT AGAIN IN FLIGHT: the jet throws fresh smoke back as far as a couple of hundred metres, into the stretch flown with the engine off.
                // The throw grows with the distance flown since the engine was lit, so the gap stays empty. (Standing still there is no gap to keep.)
                float relitAt;
                if (g.stopped.Remove(nozzle.nozzleId)) g.relit[nozzle.nozzleId] = Time.time;
                if (g.relit.TryGetValue(nozzle.nozzleId, out relitAt))
                {
                    float flown = speed * (Time.time - relitAt) / Mathf.Max(motion.jet.MaxTravel, 1f);
                    motion.push *= Mathf.Lerp(1f, Mathf.Clamp01(flown), Mathf.InverseLerp(5f, 30f, speed));
                }
                bool merge = trailMerges.AddSample(nozzle.nozzleId, nozzle.kind, nozzleSpawn, ref motion, capD1, startRadius);
                bool flameOn = g.smoothFlame > 0.5f;
                trail.Push(nozzleKey, vessel.mainBody, nozzleSpawn, capR1, capD1, false, startRadius, motion, nozzle.kind,
                    merge ? CapsuleTrail.TrailPhase.Nozzle : CapsuleTrail.TrailPhase.Independent);
                if (root) JetCurve(airVelocity, nozzleForward, nozzle.position, nozzleSpawn, CapsuleTrail.HeadPoints, jetPts);
                else { jetPts.Clear(); jetPts.Add(nozzleSpawn); }
                trail.TrySetHead(nozzleKey, jetPts, nozR1, capR1, capD1, flameRgb * glowK, startRadius, flameOn, nozzle.nozzleTransform);
            }

        }

        // the release of the smoke by a nozzle: a rocket faster than its own exhaust throws nothing backwards
        private static CapsuleTrail.TrailMotion JetMotion(Vector3 airVelocity, Vector3 nozzleForward, float exhaustSpeed, float nozzleRadius, float startDistance, float push, float relativeAir)
        {
            Vector3 release = airVelocity + nozzleForward * exhaustSpeed;
            bool backwards = Vector3.Dot(release, nozzleForward) > 0f;
            CapsuleTrail.TrailMotion motion = default(CapsuleTrail.TrailMotion);
            motion.direction = backwards ? release.normalized : nozzleForward;
            motion.jet = TrailJet.Make(Mathf.Clamp(nozzleRadius, 0.2f, 8f), backwards ? release.magnitude : 0f, startDistance, relativeAir);
            motion.push = backwards ? push : 0f;
            return motion;
        }

        private void RecomputeGroups()
        {
            List<HashSet<uint>> newGroups = EngineClusterUtils.GroupEnginePartsStructurally(vessel, clusterDistanceThreshold, false);

            // snapshot count before the loop, trackedGroups grows inside it
            int originalGroupCount = trackedGroups.Count;
            bool[] claimed = new bool[originalGroupCount];

            foreach (HashSet<uint> newPartIds in newGroups)
            {
                int bestIndex = -1, bestOverlap = 0;
                for (int i = 0; i < originalGroupCount; i++)
                {
                    if (claimed[i]) continue;
                    int overlap = 0;
                    foreach (uint id in newPartIds) if (trackedGroups[i].partIds.Contains(id)) overlap++;
                    if (overlap > bestOverlap) { bestOverlap = overlap; bestIndex = i; }
                }
                if (bestIndex >= 0)
                {
                    trackedGroups[bestIndex].partIds = newPartIds;
                    claimed[bestIndex] = true;
                }
                else
                {
                    TrackedGroup g = new TrackedGroup { id = nextGroupId++, partIds = newPartIds };
                    trackedGroups.Add(g);
                    if (SmokeTuning.DebugLogging) Debug.Log(string.Format("[PlumeTrails] new engine group id={0} with {1} parts", g.id, newPartIds.Count));
                }
            }
            // a group whose parts left the vessel (staging) has no motor to taper: it is dropped by FixedUpdate and its chain ends
            for (int i = 0; i < originalGroupCount; i++)
                if (!claimed[i]) trackedGroups[i].partIds = new HashSet<uint>();
        }
    }
}
