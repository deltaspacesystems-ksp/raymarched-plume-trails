using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The openings of the flame trench under a launch pad. The trench cannot be found with rays (the colliders of the biggest pads are solid blocks), so the openings
    // are read from the pad itself: the stock LaunchPadFX has one particle system standing in each of them, pointing outward. A pad without LaunchPadFX has no trench.
    // The pads of Kerbal Konstructs have a LaunchPadFX too (KKPadFX), but describe it their own way: ReadKonstructs.
    internal static class PadExits
    {
        // places and directions in the frame of the pad, so the floating origin and the turning planet do not matter
        internal sealed class Pad
        {
            public Transform frame;
            public Vector3 centre;                       // on the deck, between the openings
            public float halfX, halfZ;                   // m: half of the hole in the deck, along the axes of the frame; the same number twice = a round hole
            public readonly List<Transform> smoke = new List<Transform>();      // the pad's own emitters
            public readonly List<Vector3> at = new List<Vector3>(), direction = new List<Vector3>(), turned = new List<Vector3>();
            public readonly List<float> turnAt = new List<float>();             // after so many metres it runs on in the direction 'turned'; 0 = straight on
            public float exitRadius;
            public bool Usable { get { return frame != null && frame.gameObject.activeInHierarchy; } }
            public float Opening { get { return Mathf.Min(halfX, halfZ); } }
            // how far the exhaust misses the hole; offset = from the centre to where it lands, level
            public float Miss(Vector3 offset)
            {
                if (halfX == halfZ) return offset.magnitude;
                Vector3 o = frame.InverseTransformDirection(offset);
                return PadJet.Miss(o.x, o.z, halfX, halfZ);
            }
        }

        public static readonly List<Pad> Pads = new List<Pad>();
        private static readonly FieldInfo systems = typeof(LaunchPadFX).GetField("ps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private const float Reach = 250f;                // m
        public static bool Near(Vessel vessel) { return vessel.radarAltitude < Reach; }

        // the pads near 'at': the game finds a LaunchPadFX by a ray on these two layers (ModuleSurfaceFX), so it always stands on a collider there
        public static void Search(Vector3 at)
        {
            if (systems == null) return;
            Pads.RemoveAll(p => p.frame == null);
            foreach (Collider c in Physics.OverlapSphere(at, Reach, 1 << 15 | 1 << 30, QueryTriggerInteraction.Collide))
            {
                LaunchPadFX fx = c.GetComponent<LaunchPadFX>();
                if (fx == null) continue;
                Transform konstruct = Konstruct(fx.transform), frame = konstruct ?? fx.transform;
                if (Pads.Exists(p => p.frame == frame)) continue;      // read again it would be another pad, and its smoke would break off
                Pad pad = konstruct != null ? ReadKonstructs(konstruct) : Read(fx, systems.GetValue(fx) as ParticleSystem[]);
                if (pad != null) Pads.Add(pad);
            }
        }

        private static Pad Read(LaunchPadFX fx, ParticleSystem[] smoke)
        {
            if (smoke == null) return null;
            Vector3 up = FlightGlobals.getUpAxis(fx.transform.position), middle = Vector3.zero;
            List<Transform> exits = new List<Transform>();
            foreach (ParticleSystem s in smoke)
                if (s != null && Vector3.ProjectOnPlane(s.transform.forward, up).magnitude > 0.5f) { exits.Add(s.transform); middle += s.transform.position; }
            if (exits.Count == 0) return null;
            middle /= exits.Count;

            float deck = SurfaceProbe.Along(middle + up * 5f, -up, 15f);
            if (deck < 0f) return null;
            Pad pad = new Pad { frame = fx.transform };
            foreach (ParticleSystem s in smoke) if (s != null) pad.smoke.Add(s.transform);
            Vector3 centre = middle + up * (5f - deck);
            pad.centre = fx.transform.InverseTransformPoint(centre);
            float height = 0f, reach = 0f;
            List<float> below = new List<float>();
            foreach (Transform exit in exits)
            {
                // the ground a few metres in front of the opening: the block of the pad itself reaches a little past it
                Vector3 outward = Vector3.ProjectOnPlane(exit.forward, up).normalized;
                Vector3 level = exit.position - up * Vector3.Dot(exit.position - centre, up);      // the opening, at the height of the deck
                float ground = SurfaceProbe.Along(level + outward * 4f + up, -up, 30f) - 1f;
                if (ground < 0.5f) continue;
                pad.at.Add(level); pad.direction.Add(fx.transform.InverseTransformDirection(outward)); pad.turned.Add(Vector3.zero); pad.turnAt.Add(0f); below.Add(ground);
                height += ground; reach += Vector3.Distance(level, centre);
            }
            int n = pad.at.Count;
            if (n == 0) return null;
            for (int i = 0; i < n; i++) pad.at[i] = fx.transform.InverseTransformPoint(pad.at[i] - up * (0.6f * below[i]));
            pad.exitRadius = Mathf.Clamp(0.5f * height / n, 0.8f, 4f);
            pad.halfX = pad.halfZ = 0.45f * reach / n;
            Report(pad, fx.name);
            return pad;
        }

        private static void Report(Pad pad, string name)
        {
            Debug.Log(string.Format("[PlumeTrails] flame trench: {0}, {1} openings of {2:F1} m, hole {3:F1} x {4:F1} m", name, pad.at.Count, pad.exitRadius, 2f * pad.halfX, 2f * pad.halfZ));
        }

        // the static of Kerbal Konstructs this belongs to: the object that carries its module PadSmoke, one for every hole (LC-39B of Tundra has two)
        private static Transform Konstruct(Transform t)
        {
            while (t != null && t.GetComponent("PadSmoke") == null) t = t.parent;
            return t;
        }

        // Kerbal Konstructs: the collider that catches the exhaust IS the hole in the deck. Several emitters may stand in one trench, and deep inside it, so those that
        // point the same way are one opening, and it lies where the trench is no longer covered. (Checked on LC-39A of Katniss and nine pads of Tundra.)
        private static Pad ReadKonstructs(Transform frame)
        {
            Vector3 low = Vector3.one * float.MaxValue, high = -low, up = frame.up;
            Pad pad = new Pad { frame = frame };
            List<List<Transform>> openings = new List<List<Transform>>();
            foreach (LaunchPadFX fx in frame.GetComponentsInChildren<LaunchPadFX>())
            {
                Collider hole = fx.GetComponent<Collider>();
                MeshCollider mesh = hole as MeshCollider; BoxCollider box = hole as BoxCollider;
                Bounds b;
                if (mesh != null && mesh.sharedMesh != null) b = mesh.sharedMesh.bounds;
                else if (box != null) b = new Bounds(box.center, box.size);
                else continue;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                    corner = frame.InverseTransformPoint(fx.transform.TransformPoint(corner));
                    low = Vector3.Min(low, corner); high = Vector3.Max(high, corner);
                }
                Emitters(systems.GetValue(fx) as Component[], up, pad, openings);
                FieldInfo own = fx.GetType().GetField("kspPS", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (own != null) Emitters(own.GetValue(fx) as Component[], up, pad, openings);
            }
            if (openings.Count == 0) return null;
            float scale = frame.lossyScale.x;
            pad.centre = new Vector3(0.5f * (low.x + high.x), high.y, 0.5f * (low.z + high.z));
            pad.halfX = 0.5f * scale * (high.x - low.x); pad.halfZ = 0.5f * scale * (high.z - low.z);
            pad.exitRadius = Mathf.Clamp(0.65f * pad.Opening, 0.8f, 6f);
            // something solid high above that collider (LC-39A: an invisible cover level with the deck): it lies on the floor of an open trench
            Vector3 middle = frame.TransformPoint(pad.centre);
            bool open = SurfaceProbe.Along(middle + up * 15f, -up, 13f) >= 0f;
            foreach (List<Transform> emitters in openings)
            {
                Vector3 at = Vector3.zero, forward = Vector3.zero; float far = float.MinValue;
                foreach (Transform t in emitters) { at += t.position / emitters.Count; forward += t.forward; }
                Vector3 outward = Vector3.ProjectOnPlane(forward, up).normalized;
                foreach (Transform t in emitters) far = Mathf.Max(far, Vector3.Dot(t.position - at, outward));
                at += outward * far;
                int step = 0;
                while (step <= 30 && SurfaceProbe.Along(at + outward * step + up * 15f, -up, 14.5f) >= 0f) step++;
                if (step <= 30) at += outward * step; else outward = forward.normalized;      // a trench with a blind end: up through its grating, as its author aimed it
                Vector3 run = Vector3.ProjectOnPlane(outward, up).normalized, end = outward;
                float seen = open ? Vector3.Dot(at - middle, run) - 0.5f * pad.Opening : 0f;      // in an open trench the smoke is seen from under the rocket on, and turns at the end of it
                if (seen < pad.Opening) seen = 0f;
                else { at -= run * seen; outward = run; }
                pad.turnAt.Add(seen); pad.turned.Add(frame.InverseTransformDirection(end));
                pad.at.Add(frame.InverseTransformPoint(at)); pad.direction.Add(frame.InverseTransformDirection(outward));
            }
            Report(pad, frame.name);
            return pad;
        }

        private static void Emitters(Component[] emitters, Vector3 up, Pad pad, List<List<Transform>> openings)
        {
            if (emitters == null) return;
            foreach (Component e in emitters)
            {
                if (e == null) continue;
                pad.smoke.Add(e.transform);
                Vector3 outward = Vector3.ProjectOnPlane(e.transform.forward, up);
                if (outward.magnitude < 0.5f) continue;
                List<Transform> same = openings.Find(o => Vector3.Dot(Vector3.ProjectOnPlane(o[0].forward, up).normalized, outward.normalized) > 0.7f);
                if (same == null) openings.Add(same = new List<Transform>());
                same.Add(e.transform);
            }
        }

        // the dust stock engines raise from the ground, where ours runs: remembered place, read when the hider looks for smoke
        private static readonly FieldInfo dusts = typeof(SurfaceFX).GetField("fxs", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        private static Vector3 dustAt;
        private static float dustTime = -100f;
        public static void HideDust(Vector3 at) { dustAt = at; dustTime = Time.time; }

        // the stock smoke of the pads that get ours
        public static void CollectSmoke(List<Renderer> found)
        {
            List<SurfaceFX> dust = Time.time - dustTime < 2f && dusts != null ? dusts.GetValue(null) as List<SurfaceFX> : null;
            if (dust != null)
                foreach (SurfaceFX fx in dust)
                    if (fx != null && Vector3.Distance(fx.transform.position, dustAt) < 40f) found.AddRange(fx.GetComponentsInChildren<Renderer>(true));
            foreach (Pad pad in Pads)
                if (pad.Usable && SmokeTuning.PadSmoke)
                    foreach (Transform t in pad.smoke)
                        if (t != null) { Renderer r = t.GetComponent<Renderer>(); if (r != null) found.Add(r); }
        }
    }
}
