using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The light of the engine flames as the smoke and the mist see it. No Unity light is created: nothing in the scene (the ground, the ocean,
    // the rocket) is lit by this mod, the values only go to our shaders. Same reporting pattern as HeatHazeRegistry: a group reports every
    // tick, what nobody reported for a moment is forgotten.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class EngineLights : MonoBehaviour
    {
        private class Entry
        {
            public Transform on; public Vector3 pos;      // pos in the frame of the nozzle, or of the world without one (the light where the jet hits the ground)
            public Color color; public float range, intensity;
            public float shownIntensity, lampIntensity;
            public float lastReport;
            public float seed;
            public float born;
            public bool attached;
        }

        private static readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        private static readonly List<int> dead = new List<int>();

        public const int SmokeLamps = 4;
        private static readonly float[] lampScore = new float[SmokeLamps];
        private const float LampStrength = 1.5f;

        // The brightest few lamps, in the frame asked for (the trail: body-fixed, from the anchor; identity and zeros: the world). at.w = range,
        // colour = colour * intensity.
        public static void FillSmokeLamps(Vector4[] at, Vector4[] colour, QuaternionD worldToBody, Vector3d bodyPosition, Vector3d anchor, float gain)
        {
            for (int i = 0; i < SmokeLamps; i++) { at[i] = colour[i] = Vector4.zero; lampScore[i] = 0f; }
            foreach (Entry e in entries.Values)
            {
                if (e.lampIntensity <= 0.02f || (e.attached && e.on == null)) continue;
                float score = e.lampIntensity * e.range;
                int weakest = 0;
                for (int i = 1; i < SmokeLamps; i++) if (lampScore[i] < lampScore[weakest]) weakest = i;
                if (score <= lampScore[weakest]) continue;
                lampScore[weakest] = score;
                Vector3 p = (Vector3)(worldToBody * ((Vector3d)(e.on != null ? e.on.TransformPoint(e.pos) : e.pos) - bodyPosition) - anchor);
                at[weakest] = new Vector4(p.x, p.y, p.z, e.range);
                colour[weakest] = (Vector4)(e.color * (e.lampIntensity * gain));
            }
        }

        public static void Report(int key, Transform on, Vector3 pos, Color color, float range, float intensity)
        {
            if (!ModSettings.Enabled) return;
            Entry e;
            if (!entries.TryGetValue(key, out e))
            {
                e = new Entry { seed = Random.value * 50f, born = Time.time };
                entries[key] = e;
            }
            e.on = on; e.attached = on != null;
            e.pos = on != null ? on.InverseTransformPoint(pos) : pos; e.color = color; e.range = range; e.intensity = intensity;
            e.lastReport = Time.time;
        }

        private void LateUpdate()
        {
            float now = Time.time;
            dead.Clear();
            foreach (KeyValuePair<int, Entry> kv in entries)
            {
                Entry e = kv.Value;
                if (now - e.lastReport > 0.3f || !ModSettings.Enabled) { dead.Add(kv.Key); continue; }
                // eases in and out (ignition, throttle changes) and flickers; the flicker is two uncorrelated slow noises
                e.shownIntensity = Mathf.Lerp(e.shownIntensity, e.intensity, 1f - Mathf.Exp(-Time.deltaTime * 8f));
                // three octaves: a slow swell of the whole flame, the quicker flutter of its tongues, and a fast crackle; plus the flash of the ignition,
                // a brighter first half second (the pressure of the start) that settles
                float flick = 1f + 0.10f * (Mathf.PerlinNoise(now * 3.1f, e.seed + 31f) - 0.5f) * 2f
                                 + 0.07f * (Mathf.PerlinNoise(now * 9f, e.seed) - 0.5f) * 2f
                                 + 0.04f * (Mathf.PerlinNoise(now * 23f, e.seed + 9f) - 0.5f) * 2f;
                flick *= 1f + 0.9f * Mathf.Exp(-(now - e.born) / 0.45f);
                e.lampIntensity = e.shownIntensity * flick * LampStrength;
            }
            for (int i = 0; i < dead.Count; i++) entries.Remove(dead[i]);
        }

        private void OnDestroy() { entries.Clear(); }
    }
}
