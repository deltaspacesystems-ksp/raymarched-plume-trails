using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // What a vessel stirs up where it touches: dust behind rolling wheels (on the bare ground of a planet), a ring of it under a touchdown (paler and thinner on concrete),
    // a splash where something drops into the sea. Law: DustLaw, drawn by ColdVapour.
    public class ContactDust : VesselModule
    {
        private class Wheel { public ModuleWheelBase module; public float since; }
        private struct Burst { public Vector3 at; public float size, time; }

        private readonly List<Wheel> wheels = new List<Wheel>();
        private int knownParts = -1;
        private readonly HashSet<Part> touching = new HashSet<Part>();
        private readonly List<Burst> bursts = new List<Burst>();
        private readonly GroundDust.Ground ground = new GroundDust.Ground();
        private Vector3 velocity, spin;          // of the vessel one tick ago: when the game reports a contact the blow has already slowed it

        public override Activation GetActivation() { return Activation.FlightScene | Activation.LoadedVessels; }

        protected override void OnStart() { GameEvents.onCrash.Add(Crashed); GameEvents.onCrashSplashdown.Add(Crashed); }
        private void OnDestroy() { GameEvents.onCrash.Remove(Crashed); GameEvents.onCrashSplashdown.Remove(Crashed); }

        private bool On { get { return SmokeTuning.GroundDust && ModSettings.Enabled && vessel != null && vessel.loaded && !vessel.packed && vessel.mainBody != null; } }

        // a part that breaks on impact is gone before the next tick
        private void Crashed(EventReport report)
        {
            if (On && report.origin != null && report.origin.vessel == vessel && touching.Add(report.origin)) Hit(report.origin, report.eventType == FlightEvents.SPLASHDOWN_CRASH);
        }

        private void FixedUpdate()
        {
            if (!On) { touching.Clear(); velocity = spin = Vector3.zero; return; }
            if (touching.Count > 0) touching.RemoveWhere(p => p == null || !(p.GroundContact || p.WaterContact));
            foreach (Part p in vessel.GroundContacts) if (p != null && touching.Add(p)) Hit(p, false);
            if (vessel.Splashed) foreach (Part p in vessel.parts) if (p.WaterContact && touching.Add(p)) Hit(p, true);
            velocity = vessel.srf_velocity;
            spin = vessel.ReferenceTransform.rotation * vessel.angularVelocity;
            if (vessel.GroundContacts.Count > 0) Roll();
        }

        private void Hit(Part part, bool sea)
        {
            Vector3 up = vessel.upAxis, at = Foot(part), way = velocity + Vector3.Cross(spin, at - vessel.CoM);
            float down = -Vector3.Dot(way, up); Vector3 along = way + up * down;
            if (down < 1f) return;
            // a leg stops its share of the vessel; water stops more of it at one place
            float size = DustLaw.Burst(0.5f * (sea ? 0.5f : 0.25f) * (float)vessel.totalMass * (down * down + 0.2f * along.sqrMagnitude));
            if (size < DustLaw.LeastBurst) return;
            bursts.RemoveAll(b => Time.time - b.time > 1.5f);
            foreach (Burst b in bursts) if (size < 1.5f * b.size && (at - b.at).sqrMagnitude < 4f * b.size * b.size) return;      // the next part of the same place

            CelestialBody world = vessel.mainBody;
            Vector3 slope = up; Color colour = GroundDust.Spray; float dense = 1f;
            if (sea) at -= up * (float)world.GetAltitude(at);
            else
            {
                float distance; Collider surface;
                if (!SurfaceProbe.Along(at + up, -up, 20f, out distance, out slope, out surface) || SurfaceProbe.OnShip(vessel, at + up, -up, distance)) return;
                at += up * (1f - distance);
                PQ quad = surface.GetComponentInParent<PQ>();
                if (quad != null) colour = ground.At(quad, at); else { colour = new Color(0.7f, 0.69f, 0.67f); dense = 0.35f; }
            }
            bursts.Add(new Burst { at = at, size = size, time = Time.time });

            float air = GroundDust.Air(vessel), g = (float)vessel.graviticAcceleration.magnitude;
            Vector3 side = Vector3.Cross(slope, Mathf.Abs(slope.y) > 0.9f ? Vector3.right : Vector3.up).normalized, lean = Vector3.ProjectOnPlane(along, slope) / (along.magnitude + down);
            int puffs = DustLaw.BurstPuffs(sea);
            for (int i = 0; i < puffs; i++)
            {
                float rise = DustLaw.BurstRise(i, sea);
                Vector3 outward = Quaternion.AngleAxis((i + 0.7f * Random.value) * 360f / puffs, slope) * side;
                CryoLaw.Vapour law = DustLaw.BurstPuff(size, down, sea, air, g, Random.value, Random.value);
                ColdVapour.Emit(world, at + outward * (rise > 1f ? 0f : 0.5f * size) + slope * (0.35f * law.radius), (outward + lean + rise * slope).normalized, law, dense, 0f, colour, air);
            }
        }

        // where the part touches: the foot of a leg or a wheel, else its own place
        private static Vector3 Foot(Part part)
        {
            ModuleWheelBase wheel = part.FindModuleImplementing<ModuleWheelBase>();
            return wheel != null && wheel.Wheel != null && wheel.Wheel.wheelCollider != null ? wheel.Wheel.WheelBase : part.transform.position;
        }

        private void Roll()
        {
            if (knownParts != vessel.parts.Count)
            {
                knownParts = vessel.parts.Count; wheels.Clear();
                foreach (Part p in vessel.parts)
                    foreach (ModuleWheelBase m in p.FindModulesImplementing<ModuleWheelBase>()) if (m.wheelType != WheelType.LEG) wheels.Add(new Wheel { module = m });
            }
            float air = GroundDust.Air(vessel);
            if (wheels.Count == 0 || DustLaw.Rolled(velocity.magnitude, air) < 0.02f) return;
            Vector3 up = vessel.upAxis;
            foreach (Wheel w in wheels)
            {
                w.since += TimeWarp.fixedDeltaTime;
                if (w.since < Mathf.Max(0.1f, wheels.Count / (float)DustLaw.WheelPuffs)) continue;
                float time = w.since; w.since = 0f;
                if (w.module == null || !w.module.isGrounded || w.module.Wheel == null || w.module.Wheel.wheelCollider == null) continue;
                float radius = w.module.Wheel.WheelRadius, distance; Vector3 at = w.module.Wheel.WheelBase, slope; Collider surface;
                if (vessel.Splashed && vessel.mainBody.GetAltitude(at) < 0.0) continue;
                if (!SurfaceProbe.Along(at + up * radius, -up, 2f * radius + 0.5f, out distance, out slope, out surface)) continue;
                PQ quad = surface.GetComponentInParent<PQ>();
                if (quad == null || SurfaceProbe.OnShip(vessel, at + up * radius, -up, distance)) continue;
                Vector3 run = Vector3.ProjectOnPlane(velocity + Vector3.Cross(spin, at - vessel.CoM), slope);
                CryoLaw.Vapour law = DustLaw.WheelPuff(radius, run.magnitude, air, (float)vessel.graviticAcceleration.magnitude, Random.value, Random.value);
                Vector3 ahead = run.normalized, thrown = (slope + 0.3f * ahead + (0.8f * Random.value - 0.4f) * Vector3.Cross(slope, ahead)).normalized;
                ColdVapour.Emit(vessel.mainBody, at - run * (0.5f * time) + slope * (0.35f * law.radius), thrown, law, 1f, 0f, ground.At(quad, at), air, run * time);
            }
        }
    }
}
