using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The openings of the flame trench under a launch pad. The trench cannot be found with rays (the colliders of the biggest pads are solid blocks), so the openings
    // are read from the pad itself: the stock LaunchPadFX has one particle system standing in each of them, pointing outward. A pad without LaunchPadFX has no trench.
    internal static class PadExits
    {
        // places and directions in the frame of the pad, so the floating origin and the turning planet do not matter
        internal sealed class Pad
        {
            public LaunchPadFX fx;
            public Vector3 centre;                       // on the deck, between the openings
            public float opening;                        // m: half of the hole in the deck
            public readonly List<Vector3> at = new List<Vector3>(), direction = new List<Vector3>();
            public float exitRadius;
            public bool Usable { get { return fx != null && fx.isActiveAndEnabled; } }
        }

        public static readonly List<Pad> Pads = new List<Pad>();
        private static readonly FieldInfo systems = typeof(LaunchPadFX).GetField("ps", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static float nextSearch;

        // looks through the whole scene, so only while a vessel stands on a launch site, and rarely
        public static void Search(Vessel vessel)
        {
            if (Time.time < nextSearch || systems == null) return;
            if (vessel.situation != Vessel.Situations.PRELAUNCH && string.IsNullOrEmpty(vessel.landedAt)) return;
            Pads.RemoveAll(p => p.fx == null);
            foreach (LaunchPadFX fx in Object.FindObjectsOfType<LaunchPadFX>())
            {
                if (Pads.Exists(p => p.fx == fx)) continue;      // read again it would be another pad, and its smoke would break off
                Pad pad = Read(fx, systems.GetValue(fx) as ParticleSystem[]);
                if (pad != null) Pads.Add(pad);
            }
            nextSearch = Time.time + (Pads.Count > 0 ? 30f : 3f);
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
            Pad pad = new Pad { fx = fx };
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
                pad.at.Add(level); pad.direction.Add(fx.transform.InverseTransformDirection(outward)); below.Add(ground);
                height += ground; reach += Vector3.Distance(level, centre);
            }
            int n = pad.at.Count;
            if (n == 0) return null;
            for (int i = 0; i < n; i++) pad.at[i] = fx.transform.InverseTransformPoint(pad.at[i] - up * (0.6f * below[i]));
            pad.exitRadius = Mathf.Clamp(0.5f * height / n, 0.8f, 4f);
            pad.opening = 0.45f * reach / n;
            Debug.Log(string.Format("[PlumeTrails] flame trench: {0}, {1} openings of {2:F1} m, hole {3:F1} m, deck {4:F1} m above the ground", fx.name, n, pad.exitRadius, pad.opening, height / n));
            return pad;
        }

        // the stock smoke of the pads that get ours
        public static void CollectSmoke(List<Renderer> found)
        {
            foreach (Pad pad in Pads)
                if (pad.Usable)
                    foreach (ParticleSystem s in (ParticleSystem[])systems.GetValue(pad.fx))
                        if (s != null) { Renderer r = s.GetComponent<Renderer>(); if (r != null) found.Add(r); }
        }
    }
}
