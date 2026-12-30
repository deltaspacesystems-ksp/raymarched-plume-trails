using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The flame of an engine without Waterfall: the particles of the stock game and of ReStock. Which renderers belong to it and how long and wide it is, so the smoke
    // treats it like a Waterfall flame (it starts inside it and does not cover it).
    internal static class ParticleFlame
    {
        private static readonly List<ParticleSystemRenderer> found = new List<ParticleSystemRenderer>();
        private static readonly List<string> names = new List<string>();
        private static ParticleSystem.Particle[] particles = new ParticleSystem.Particle[256];
        private static readonly List<float> ends = new List<float>();

        public static void Collect(Part part, List<Renderer> into)
        {
            part.GetComponentsInChildren(true, found);
            foreach (ParticleSystemRenderer r in found)
            {
                names.Clear();
                for (Transform x = r.transform; x != null && x != part.transform; x = x.parent) names.Add(x.name);
                if (!StockSmokeHider.IsSmokeParticle(names.ToArray())) into.Add(r);
            }
        }

        // length = how far past the nozzle nine of ten particles reach, width = the widest diameter: 0 when nothing burns
        public static bool Measure(List<Renderer> renderers, Vector3 nozzle, Vector3 direction, out float length, out float width)
        {
            length = 0f; width = 0f;
            ends.Clear();
            float wide = 0f;
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                ParticleSystem system = r.GetComponent<ParticleSystem>();
                if (system == null || system.particleCount == 0) continue;
                if (particles.Length < system.particleCount) particles = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(system.particleCount)];
                int n = system.GetParticles(particles);
                ParticleSystem.MainModule main = system.main;
                Transform space = main.simulationSpace == ParticleSystemSimulationSpace.Local ? system.transform
                    : main.simulationSpace == ParticleSystemSimulationSpace.Custom ? main.customSimulationSpace : null;
                float scale = main.scalingMode == ParticleSystemScalingMode.Hierarchy ? system.transform.lossyScale.x
                    : main.scalingMode == ParticleSystemScalingMode.Local ? system.transform.localScale.x : 1f;
                float across = 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector3 way = (space != null ? space.TransformPoint(particles[i].position) : particles[i].position) - nozzle;
                    float along = Vector3.Dot(way, direction);
                    ends.Add(along);
                    across += (way - direction * along).magnitude + 0.5f * particles[i].GetCurrentSize(system) * scale;
                }
                wide = Mathf.Max(wide, 2f * across / n);
            }
            if (ends.Count == 0) return false;
            ends.Sort();
            length = Mathf.Min(ends[ends.Count * 9 / 10], 200f);
            width = Mathf.Min(wide, 0.5f * Mathf.Max(length, 0f));
            return length > 0.2f;
        }
    }
}
