using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Hide an engine's particles only after its replacement trail is submitted.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    [DefaultExecutionOrder(110)]
    public class StockSmokeHider : MonoBehaviour
    {
        private static readonly string[] SmokeWords = { "smoke", "trail", "fume", "vapor", "vapour", "contrail", "dust" };
        private static readonly string[] KeepWords = { "flame", "fire", "blaze", "spark", "chunk", "flare", "glow", "shock" };

        private static readonly Dictionary<uint, float> replacements = new Dictionary<uint, float>();
        private readonly Dictionary<ParticleSystemRenderer, uint> candidates = new Dictionary<ParticleSystemRenderer, uint>();
        private readonly HashSet<ParticleSystemRenderer> hidden = new HashSet<ParticleSystemRenderer>();
        private readonly List<ParticleSystemRenderer> toRestore = new List<ParticleSystemRenderer>();
        private float nextScan;

        internal static void ReportReplacement(uint partId)
        {
            if (SmokeTuning.HideStockSmoke)
                replacements[partId] = Time.fixedTime;
        }

        private static bool HasReplacement(uint partId)
        {
            float last;
            return replacements.TryGetValue(partId, out last) &&
                Time.fixedTime - last <= Mathf.Max(2f * Time.fixedDeltaTime, 0.08f);
        }

        private static bool IsSmoke(Transform t, Transform partRoot)
        {
            bool smoke = false;
            for (Transform x = t; x != null && x != partRoot; x = x.parent)
            {
                string n = x.name.ToLowerInvariant();
                for (int i = 0; i < KeepWords.Length; i++) if (n.Contains(KeepWords[i])) return false;
                for (int i = 0; i < SmokeWords.Length; i++) if (n.Contains(SmokeWords[i])) smoke = true;
            }
            return smoke;
        }

        private void Scan()
        {
            candidates.Clear();
            List<Vessel> vs = FlightGlobals.VesselsLoaded;
            if (vs == null) return;
            for (int v = 0; v < vs.Count; v++)
            {
                Vessel vessel = vs[v];
                if (vessel == null || vessel.parts == null) continue;
                for (int p = 0; p < vessel.parts.Count; p++)
                {
                    Part part = vessel.parts[p];
                    if (part == null || part.FindModuleImplementing<ModuleEngines>() == null) continue;
                    ParticleSystemRenderer[] rs = part.GetComponentsInChildren<ParticleSystemRenderer>(true);
                    for (int i = 0; i < rs.Length; i++)
                        if (rs[i] != null && IsSmoke(rs[i].transform, part.transform)) candidates[rs[i]] = part.flightID;
                }
            }
        }

        private void Restore(ParticleSystemRenderer renderer)
        {
            if (renderer != null) renderer.enabled = true;
            hidden.Remove(renderer);
        }

        private void RestoreAll()
        {
            foreach (ParticleSystemRenderer renderer in hidden)
                if (renderer != null) renderer.enabled = true;
            hidden.Clear();
        }

        private void LateUpdate()
        {
            bool on = SmokeTuning.HideStockSmoke && SmokeTuning.NewTrail && ModSettings.Enabled;
            if (!on || HalfResSmokeRenderer.TrailDrawFrame != Time.frameCount)
            {
                RestoreAll();
                if (!on) nextScan = 0f;
                return;
            }
            if (Time.time >= nextScan)
            {
                Scan();
                nextScan = Time.time + 2f;
            }

            toRestore.Clear();
            foreach (ParticleSystemRenderer renderer in hidden)
            {
                uint partId;
                if (renderer == null || !candidates.TryGetValue(renderer, out partId) || !HasReplacement(partId))
                    toRestore.Add(renderer);
            }
            foreach (ParticleSystemRenderer renderer in toRestore) Restore(renderer);

            foreach (KeyValuePair<ParticleSystemRenderer, uint> entry in candidates)
            {
                ParticleSystemRenderer renderer = entry.Key;
                if (renderer == null || !renderer.enabled || !HasReplacement(entry.Value)) continue;
                hidden.Add(renderer);
                renderer.enabled = false;
            }
        }

        private void OnDestroy()
        {
            RestoreAll();
            replacements.Clear();
        }
    }
}
