using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE RIME THAT FALLS OFF a cold tank when the engines light: thin plates that tumble down (how many and how large: CryoLaw). An ordinary particle system of Unity,
    // opaque, so the smoke covers the plates like any other thing. No types of the game here: the offline preview runs this code too.
    internal static class IceFall
    {
        private static Mesh plate;
        private static Material skin;

        public static ParticleSystem Make(Shader shader)
        {
            GameObject go = new GameObject("PlumeTrails.IceFall");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 2000; main.playOnAwake = false; main.startSpeed = 0f;
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var force = ps.forceOverLifetime; force.enabled = true; force.space = ParticleSystemSimulationSpace.World;
            var air = ps.limitVelocityOverLifetime; air.enabled = true; air.dampen = 0.15f; air.limit = CryoLaw.IceFalls;
            var flutter = ps.noise; flutter.enabled = true; flutter.strength = 0.8f; flutter.frequency = 0.25f; flutter.quality = ParticleSystemNoiseQuality.Low;
            ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh; r.alignment = ParticleSystemRenderSpace.World; r.mesh = Plate();      // SetMeshes with several of them drew nothing
            if (skin == null) skin = new Material(shader);
            r.sharedMaterial = skin;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; r.receiveShadows = true;
            return ps;
        }

        // gravity in m/s2 (world), life in s
        public static void Drop(ParticleSystem ps, Vector3 at, Vector3 velocity, Vector3 gravity, float size, float life)
        {
            var force = ps.forceOverLifetime; force.x = gravity.x; force.y = gravity.y; force.z = gravity.z;
            ps.Emit(new ParticleSystem.EmitParams
            {
                position = at, velocity = velocity, startSize3D = size * new Vector3(Random.Range(0.6f, 1.2f), 1f, Random.Range(0.6f, 1.2f)), startLifetime = life, startColor = Color.white, rotation3D = 360f * new Vector3(Random.value, Random.value, Random.value),
                angularVelocity3D = 400f * Random.insideUnitSphere
            }, 1);
            if (!ps.isPlaying) ps.Play();
        }

        // a broken plate about 1 m wide, bent along one line
        private static Mesh Plate()
        {
            if (plate != null) return plate;
            Vector3[] rim = { new Vector3(0.5f, 0.12f, 0.08f), new Vector3(-0.05f, 0f, 0.42f), new Vector3(-0.45f, 0.1f, -0.1f), new Vector3(0.12f, 0.02f, -0.36f) };
            List<Vector3> v = new List<Vector3>(), n = new List<Vector3>(); List<int> t = new List<int>();
            for (int i = 0; i < rim.Length; i++)
            {
                Vector3 a = rim[i], b = rim[(i + 1) % rim.Length];
                foreach (Vector3 p in new[] { Vector3.zero, a, b }) { t.Add(v.Count); v.Add(p); n.Add(Vector3.Cross(a, b).normalized); }
            }
            return plate = new Mesh { name = "PlumeTrails.Ice", vertices = v.ToArray(), normals = n.ToArray(), uv = new Vector2[v.Count], triangles = t.ToArray() };
        }
    }
}
