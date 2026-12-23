using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RaymarchedPlumeTrails
{
    // The dust that the engines of one vessel blow off the bare ground of a planet, and the white spray off the sea (law: DustLaw, drawn by ColdVapour). Launch sites and
    // buildings have no dust, they get the smoke of LaunchSmokeController.EmitGround.
    internal class GroundDust
    {
        private const float Reach = 120f;                       // m from the engines to the ground
        private static float lastTime = -100f;                  // when engines last pressed on bare ground, for what is hidden meanwhile
        private float due;                                      // parts of a puff that are waiting
        private int count;
        private Color ground; private Vector3 groundAt; private float groundTime = -100f;      // the colour of the ground, read now and then

        public static bool Near(Vessel vessel) { return vessel.radarAltitude < 2f * Reach; }

        public void Emit(Vessel vessel, EngineClusterUtils.Below under, float air)
        {
            CelestialBody world = vessel.mainBody;
            float distance; Vector3 slope; Collider surface;
            if (under.thrust <= 1f) return;
            if (!SurfaceProbe.Along(under.at, under.along, Reach, out distance, out slope, out surface)) distance = float.MaxValue;
            // rays go through the sea: where it lies above its bed the exhaust stops at height 0
            float toSea = world.ocean ? (float)world.GetAltitude(under.at) / -Vector3.Dot(under.along, vessel.upAxis) : float.MaxValue;
            bool sea = toSea < distance;
            if (sea) { distance = toSea; slope = vessel.upAxis; }
            if (distance <= 0f || distance > Reach) return;
            PQ quad = sea ? null : surface.GetComponentInParent<PQ>();
            if ((!sea && quad == null) || SurfaceProbe.OnShip(vessel, under.at, under.along, distance)) return;
            Vector3 hit = under.at + under.along * distance;
            lastTime = Time.time;
            PadExits.HideDust(hit);

            float jet = DustLaw.JetRadius(Mathf.Sqrt(under.area), distance, air), raised = DustLaw.Raised(DustLaw.Pressure(under.thrust, jet), air);
            if (raised < 0.02f) { due = 0f; return; }
            if (sea) { ground = new Color(0.84f, 0.89f, 0.93f); groundTime = -100f; }
            else if (Time.time - groundTime > 2f || (hit - groundAt).sqrMagnitude > 100f) { ground = ColourOf(quad, hit); groundAt = hit; groundTime = Time.time; }
            // the flame lights it: without that the dust of a night landing is a black smear on ground that the game does light
            EngineLights.Report(unchecked((int)vessel.persistentId * 31 - 7), null, hit - under.along * Mathf.Min(0.5f * distance, 3f), new Color(1f, 0.8f, 0.6f), 25f + 5f * jet, raised);

            Vector3 side = Vector3.Cross(slope, Mathf.Abs(slope.y) > 0.9f ? Vector3.right : Vector3.up).normalized, lean = Vector3.ProjectOnPlane(under.along, slope);
            for (due += TimeWarp.fixedDeltaTime * DustLaw.PerSecond(air); due >= 1f; due -= 1f)
            {
                // the golden angle: neighbours in time are not neighbours on the ground. A jet that comes in at an angle throws more of it the way it points
                Vector3 way = (Quaternion.AngleAxis((count++ * 0.618034f + 0.08f * Random.value) * 360f % 360f, slope) * side + 1.2f * lean).normalized;
                ColdVapour.Emit(world, hit + way * (0.7f * jet), way, DustLaw.Puff(DustLaw.Size(under.thrust, jet), raised, air, Random.value, Random.value), 1f, 0f, ground, air);
            }
        }

        // the terrain keeps the colour of the ground in the corners of its mesh, on planets of mods too
        private static Color ColourOf(PQ quad, Vector3 at)
        {
            Color c = new Color(0.45f, 0.42f, 0.38f);
            Color[] colours = quad.mesh != null && quad.mesh.isReadable ? quad.mesh.colors : null;
            Vector3[] corners = colours != null && colours.Length > 0 ? quad.mesh.vertices : null;
            if (corners != null)
            {
                Vector3 p = quad.transform.InverseTransformPoint(at); float best = float.MaxValue;
                for (int i = 0; i < corners.Length && i < colours.Length; i++)
                {
                    float d = (corners[i] - p).sqrMagnitude;
                    if (d < best) { best = d; c = colours[i]; }
                }
            }
            DustLaw.Colour(ref c.r, ref c.g, ref c.b);
            return c;
        }

        private static readonly List<GameObject> roots = new List<GameObject>();

        // KerbalFX (ImpactPuffs) draws the same dust with flat particles: its engine puffs are not drawn while ours are. Its touchdown bursts stay.
        public static void CollectOthers(List<Renderer> found)
        {
            if (Time.time - lastTime > 2f || !ModCompat.ImpactPuffsPresent) return;
            SceneManager.GetActiveScene().GetRootGameObjects(roots);
            foreach (GameObject g in roots) if (g.name == "KerbalFX_EngineGroundPuff") found.AddRange(g.GetComponentsInChildren<Renderer>(true));
            roots.Clear();
        }
    }
}
