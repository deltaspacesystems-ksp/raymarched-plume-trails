using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE TAIL-OFF OF A SOLID MOTOR: a real SRB does not stop smoking when the thrust ends; the grain slivers and the hot insulation keep giving off a faint smoke for
    // some tens of seconds. Every firing solid nozzle is remembered here; when it burns out it keeps feeding its own chain with a very thin smoke that dies away.
    // The memory is static on purpose: a jettisoned booster becomes another vessel (with its own controller) and must go on smoking.
    public partial class LaunchSmokeController
    {
        private sealed class SolidNozzle
        {
            public Part part;
            public ModuleEngines engine;
            public Transform transform;
            public PartModule waterfall;
            public int key;
            public float capRadius, nozzleRadius, startRadius, density;
            public float jetRadius, exhaustSpeed;      // of the burning motor (see TrailJet)
            public float flameLength, flameWidth;      // the Waterfall flame while it still burned (0 without Waterfall)
            public Vector3 bend;                       // where the wind had bent the jet to while it burned (direction, in the frame of the nozzle)
            public float lastFired;
            public float burnout = -1f;
        }

        private static readonly Dictionary<int, SolidNozzle> solidNozzles = new Dictionary<int, SolidNozzle>();
        private static readonly List<int> solidNozzlesGone = new List<int>();

        private void RememberSolidNozzle(EngineSample s, int key, float capRadius, float nozzleRadius, float startRadius, float density, Vector3 spawnOffset)
        {
            SolidNozzle n;
            if (!solidNozzles.TryGetValue(s.nozzleId, out n) || n.part == null)
            {
                n = new SolidNozzle();
                for (int pi = 0; pi < vessel.parts.Count && n.part == null; pi++)
                {
                    Part p = vessel.parts[pi];
                    if (p.flightID != s.partId) continue;
                    List<ModuleEngines> engines = p.FindModulesImplementing<ModuleEngines>();
                    for (int e = 0; e < engines.Count; e++)
                        foreach (Transform t in engines[e].thrustTransforms)
                            if (t != null && t.GetInstanceID() == s.nozzleId) { n.part = p; n.engine = engines[e]; n.transform = t; }
                }
                if (n.part == null) return;
                n.waterfall = WaterfallBridge.FindModule(n.part, n.engine);
                solidNozzles[s.nozzleId] = n;
            }
            n.jetRadius = s.nozzleDiameter * 0.5f; n.exhaustSpeed = s.isp > 1f ? s.isp * 9.80665f : 2500f;
            n.key = key; n.capRadius = capRadius; n.nozzleRadius = nozzleRadius; n.startRadius = startRadius; n.density = density;
            if (s.flameLength > 0.5f) { n.flameLength = s.flameLength; n.flameWidth = s.flameWidth; }
            n.bend = n.transform.InverseTransformDirection(spawnOffset.normalized);
            n.lastFired = Time.time;
            n.burnout = -1f;
        }

        private void EmitTailOff()
        {
            float seconds = SmokeTuning.NewTrailTailSeconds;
            if (solidNozzles.Count == 0) return;
            float now = Time.time;
            solidNozzlesGone.Clear();
            foreach (KeyValuePair<int, SolidNozzle> pair in solidNozzles)
            {
                SolidNozzle n = pair.Value;
                if (n.part == null || n.engine == null || n.transform == null) { solidNozzlesGone.Add(pair.Key); continue; }
                ModuleRaymarchedPlumeTrails onOff = n.part.FindModuleImplementing<ModuleRaymarchedPlumeTrails>();
                if (onOff != null && !onOff.effects) { solidNozzlesGone.Add(pair.Key); continue; }
                if (n.part.vessel != vessel || now - n.lastFired < 0.1f) continue;
                if (n.burnout < 0f)
                {
                    // burnt out = no thrust left (a solid motor cannot be shut down)
                    bool stopped = n.engine.flameout || !n.engine.EngineIgnited || n.engine.finalThrust <= 0.002f * Mathf.Max(n.engine.maxThrust, 0.001f);
                    if (!stopped) continue;
                    n.burnout = now;
                    Debug.Log(string.Format("[PlumeTrails] SRB burnout: tail-off smoke for {0:F0} s on {1}", seconds, vessel.vesselName));
                }
                float age = seconds > 0f ? (now - n.burnout) / seconds : 1f;
                if (age >= 1f) { CapsuleTrail.Instance.EndChain(n.key, "tail-off over"); solidNozzlesGone.Add(pair.Key); continue; }
                float fade = Mathf.Pow(1f - age, 1.5f);

                Vector3 position = n.transform.position, forward = n.transform.forward.normalized;
                // THE SHAPE follows the flame: whatever Waterfall / Avalanche still draws after burnout is measured; when it draws nothing, the last burning flame shrinks away
                float length = 0f, width = 0f;
                if (SmokeTuning.WaterfallIntegration && n.waterfall != null) WaterfallBridge.Measure(n.waterfall, position, forward, out length, out width);
                if (length <= 0.5f)
                {
                    length = n.flameLength * Mathf.Lerp(0.6f, 0.2f, age);
                    width = n.flameWidth * Mathf.Lerp(0.7f, 0.35f, age);
                }
                float standoff = Mathf.Max(length * SmokeTuning.WaterfallHandoff, MinJetLength);
                float startRadius = width > 0.1f ? Mathf.Clamp(width * 0.3f, 0.4f, Mathf.Max(n.startRadius, 0.4f)) : n.startRadius * Mathf.Lerp(0.8f, 0.5f, age);
                // released where the burning motor released it: from the axis instead, the smoke jumped sideways at burnout in a turn
                Vector3 release = n.bend.sqrMagnitude > 0.5f ? n.transform.TransformDirection(n.bend) : forward;
                float surface = SurfaceProbe.Along(position, release, standoff * 2f + 5f, vessel.mainBody);
                if (surface > 0f) standoff = Mathf.Min(standoff, surface * 0.5f);
                Vector3 spawn = position + release * standoff;

                float relativeAir = RelativeAirDensity(vessel.mainBody, AmbientAt(spawn));
                float density = n.density * EmissionForAtmosphere(vessel.mainBody.atmosphere, relativeAir) * SmokeTuning.NewTrailTailDensity * fade;
                if (density < 0.005f) continue;
                // the dying motor still pushes the smoke out, but far more weakly
                Vector3 airVelocity = AirVelocityAt(vessel, n.part, position);
                CapsuleTrail.TrailMotion push = JetMotion(airVelocity, forward, n.exhaustSpeed, n.jetRadius,
                    standoff, SmokeTuning.NewTrailJetPush * 0.25f * (1f - age), relativeAir);
                push.direction = release;
                CapsuleTrail.OpenAlongFlame(ref push, standoff, length, startRadius, Mathf.Max(-Vector3.Dot(airVelocity, forward), 0f), 0f);
                CapsuleTrail trail = CapsuleTrail.Instance;
                trail.Push(n.key, vessel.mainBody, spawn, n.capRadius, density, false, startRadius, push, PlumeKind.Solid,
                    CapsuleTrail.TrailPhase.Independent);
                trail.Burn(n.key, n.transform, length, fade * (1f - age));
                if (SmokeTuning.NewTrailRoot) JetCurve(airVelocity, forward, position, spawn, CapsuleTrail.HeadPoints, jetPts);
                else { jetPts.Clear(); jetPts.Add(spawn); }
                trail.TrySetHead(n.key, jetPts, Mathf.Min(n.nozzleRadius, startRadius), n.capRadius, density, startRadius, true, n.transform, push.openFrom);
            }
            for (int i = 0; i < solidNozzlesGone.Count; i++) solidNozzles.Remove(solidNozzlesGone[i]);
        }
    }
}
