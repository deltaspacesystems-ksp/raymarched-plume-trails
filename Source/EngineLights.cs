using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Real scene lights for engine flames. The smoke already gets a warm glow in its own shader; these Unity point lights
    // light everything else - the pad, the ground, the rocket's own tanks, nearby scenery - in the colour of the exhaust
    // (orange kerosene, pale blue-violet hydrogen, sooty orange solids), flickering a little the way a flame does.
    // Same reporting pattern as HeatHazeRegistry: a group reports every tick, lights nobody reported for a moment are removed.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class EngineLights : MonoBehaviour
    {
        private class Entry
        {
            public Light light;
            public Vector3 pos; public Color color; public float range, intensity;
            public float shownIntensity, smokeIntensity;
            public float lastReport;
            public float seed;
            public float born;
        }

        private static readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
        private static readonly List<int> dead = new List<int>();

        public const int SmokeLamps = 4;
        private static readonly float[] lampScore = new float[SmokeLamps];

        // the smoke's lamps keep this strength whatever the light on the ground is set to (EngineLightIntensity)
        private const float SmokeLampStrength = 1.5f;

        // The lamps as the smoke sees them: the brightest few, in the trail's frame (body-fixed, from the anchor). at.w = range, colour = colour * intensity.
        public static void FillSmokeLamps(Vector4[] at, Vector4[] colour, QuaternionD worldToBody, Vector3d bodyPosition, Vector3d anchor, float gain)
        {
            for (int i = 0; i < SmokeLamps; i++) { at[i] = colour[i] = Vector4.zero; lampScore[i] = 0f; }
            foreach (Entry e in entries.Values)
            {
                if (e.light == null || e.smokeIntensity <= 0.02f) continue;
                float score = e.smokeIntensity * e.light.range;
                int weakest = 0;
                for (int i = 1; i < SmokeLamps; i++) if (lampScore[i] < lampScore[weakest]) weakest = i;
                if (score <= lampScore[weakest]) continue;
                lampScore[weakest] = score;
                Vector3 p = (Vector3)(worldToBody * ((Vector3d)e.light.transform.position - bodyPosition) - anchor);
                at[weakest] = new Vector4(p.x, p.y, p.z, e.light.range);
                colour[weakest] = (Vector4)(e.light.color * (e.smokeIntensity * gain));
            }
        }

        public static void Report(int key, Vector3 pos, Color color, float range, float intensity)
        {
            if (!SmokeTuning.EngineLights || !ModSettings.Enabled) return;
            Entry e;
            if (!entries.TryGetValue(key, out e))
            {
                GameObject go = new GameObject("PlumeTrails.EngineLight");
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.bounceIntensity = 0f;
                e = new Entry { light = l, seed = Random.value * 50f, born = Time.time };
                entries[key] = e;
            }
            e.pos = pos; e.color = color; e.range = range; e.intensity = intensity;
            e.lastReport = Time.time;
        }

        private void LateUpdate()
        {
            if (!SmokeTuning.EngineLights || !SmokeTuning.WaterfallLight || !ModSettings.Enabled) WaterfallBridge.RestoreLights();
            float now = Time.time;
            dead.Clear();
            foreach (KeyValuePair<int, Entry> kv in entries)
            {
                Entry e = kv.Value;
                if (e.light == null || now - e.lastReport > 0.3f || !SmokeTuning.EngineLights || !ModSettings.Enabled) { dead.Add(kv.Key); continue; }
                // eases in and out (ignition, throttle changes) and flickers; the flicker is two uncorrelated slow noises
                e.shownIntensity = Mathf.Lerp(e.shownIntensity, e.intensity, 1f - Mathf.Exp(-Time.deltaTime * 8f));
                // three octaves: a slow swell of the whole flame, the quicker flutter of its tongues, and a fast crackle; plus the flash of the ignition,
                // a brighter first half second (the pressure of the start) that settles
                float flick = 1f + 0.10f * (Mathf.PerlinNoise(now * 3.1f, e.seed + 31f) - 0.5f) * 2f
                                 + 0.07f * (Mathf.PerlinNoise(now * 9f, e.seed) - 0.5f) * 2f
                                 + 0.04f * (Mathf.PerlinNoise(now * 23f, e.seed + 9f) - 0.5f) * 2f;
                flick *= 1f + 0.9f * Mathf.Exp(-(now - e.born) / 0.45f);
                e.light.transform.position = e.pos;
                e.light.color = e.color;
                e.light.range = e.range * SmokeTuning.EngineLightRange;
                e.light.intensity = e.shownIntensity * flick * SmokeTuning.EngineLightIntensity;
                e.smokeIntensity = e.shownIntensity * flick * SmokeLampStrength;
                e.light.enabled = e.light.intensity > 0.02f;
            }
            for (int i = 0; i < dead.Count; i++)
            {
                Entry e = entries[dead[i]];
                if (e.light != null) Destroy(e.light.gameObject);
                entries.Remove(dead[i]);
            }
        }

        private void OnDestroy()
        {
            foreach (Entry e in entries.Values) if (e.light != null) Destroy(e.light.gameObject);
            entries.Clear();
        }
    }
}
