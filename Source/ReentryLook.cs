using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The colours of a reentry. Read from the configs of Firefly (ATMOFX_BODY of a planet, ATMOFX_PART of a heat shield), so every planet pack made for it has its own here too;
    // they are plain nodes in GameData and work without Firefly itself.
    internal sealed class ReentryLook
    {
        // rgb: 1 = the brightest channel of the hot air, times how bright the config makes this one against it
        public Color hot = new Color(1f, 0.50f, 0.24f), warm = new Color(1f, 0.30f, 0.08f), cool = new Color(0.55f, 0.24f, 0.42f), streak = new Color(1f, 0.55f, 0.30f), shock = new Color(1f, 0.42f, 0.20f);
        public float strength = 1f, length = 1f, opacity = 1f;

        private static readonly Dictionary<string, ReentryLook> bodies = new Dictionary<string, ReentryLook>();
        private static Dictionary<string, Color> parts;

        public static ReentryLook Of(CelestialBody body)
        {
            ReentryLook look;
            if (bodies.TryGetValue(body.bodyName, out look)) return look;
            ConfigNode found = null;
            foreach (ConfigNode n in Nodes("ATMOFX_BODY"))
            {
                string name = n.GetValue("name");
                if (name == body.bodyName) { found = n; break; }
                if (name == "Default") found = n;
            }
            look = found == null ? new ReentryLook() : Read(found);
            Debug.Log("[PlumeTrails] reentry colours of " + body.bodyName + ": " + (found == null ? "our own (no Firefly config)" : "Firefly config '" + found.GetValue("name") + "'"));
            return bodies[body.bodyName] = look;
        }

        // the colour of the streaks a heat shield leaves; false = it has none of its own
        public static bool OfPart(Part part, out Color streak)
        {
            if (parts == null)
            {
                parts = new Dictionary<string, Color>();
                foreach (ConfigNode n in Nodes("ATMOFX_PART"))
                {
                    ConfigNode c = n.GetNode("Color"); Color made; float bright;
                    if (n.HasValue("name") && c != null && Parse(c.GetValue("trail_streak"), out made, out bright)) parts[n.GetValue("name").Replace('_', '.')] = made;
                }
            }
            streak = Color.white;
            return parts.Count > 0 && part.partInfo != null && parts.TryGetValue(part.partInfo.name.Replace('_', '.'), out streak);
        }

        private static ConfigNode[] Nodes(string type) { return GameDatabase.Instance == null ? new ConfigNode[0] : GameDatabase.Instance.GetConfigNodes(type); }

        internal static ReentryLook Read(ConfigNode n)
        {
            ReentryLook look = new ReentryLook { strength = Number(n, "strength_multiplier"), length = Number(n, "length_multiplier"), opacity = Number(n, "opacity_multiplier") };
            ConfigNode c = n.GetNode("Color"); Color hot; float reference;
            if (c == null || !Parse(c.GetValue("trail_primary"), out hot, out reference)) return look;
            look.hot = hot;
            Take(c, "trail_secondary", reference, ref look.warm); Take(c, "trail_tertiary", reference, ref look.cool); Take(c, "trail_streak", reference, ref look.streak); Take(c, "shockwave", reference, ref look.shock);
            // Firefly lays these thinly over the hull; in a volume of light the pure blue of its defaults looks like neon, so they only tint the hot air
            look.cool = Color.Lerp(look.warm, look.cool, 0.30f); look.streak = Color.Lerp(look.hot, look.streak, 0.15f); look.shock = Color.Lerp(look.hot, look.shock, 0.22f);
            return look;
        }

        private static void Take(ConfigNode c, string key, float reference, ref Color into)
        {
            Color made; float bright;
            if (Parse(c.GetValue(key), out made, out bright)) into = made * Mathf.Clamp(bright / reference, 0.35f, 1.5f);
        }

        // "191 99 72 3": red, green, blue 0..255 and the exponent of their brightness
        internal static bool Parse(string text, out Color hue, out float bright)
        {
            hue = Color.white; bright = 1f;
            string[] p = (text ?? "").Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries); float[] v = new float[4];
            if (p.Length < 3) return false;
            for (int i = 0; i < Math.Min(p.Length, 4); i++) if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return false;
            float most = Mathf.Max(v[0], Mathf.Max(v[1], v[2]));
            if (!(most > 0f)) return false;
            float pale = 0.75f * Mathf.Min(v[0], Mathf.Min(v[1], v[2]));      // ours adds up along the ray and pales by itself: deeper hues, half of the exponent
            hue = new Color((v[0] - pale) / (most - pale), (v[1] - pale) / (most - pale), (v[2] - pale) / (most - pale)); bright = most / 255f * Mathf.Pow(2f, 0.5f * v[3]);
            return true;
        }

        private static float Number(ConfigNode n, string key)
        {
            float v; return float.TryParse(n.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? Mathf.Clamp(v, 0f, 5f) : 1f;
        }
    }
}
