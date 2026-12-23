using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The engines' own smoke is not drawn while ours is on: the particles of stock effects and of SmokeScreen, and the smoke effects of
    // Waterfall (those are meshes). Only the drawing is switched off (forceRenderingOff): the mods that own them keep running, nothing
    // they set can bring the smoke back, and it returns the moment the option or the mod is switched off.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    [DefaultExecutionOrder(110)]
    public class StockSmokeHider : MonoBehaviour
    {
        private static readonly string[] ParticleSmoke = { "smoke", "trail", "fume", "vapor", "vapour", "contrail", "dust" };
        private static readonly string[] EffectSmoke = { "smoke", "fume", "contrail" };      // Waterfall: its vapor cones are not engine smoke
        private static readonly string[] KeepWords = { "flame", "fire", "blaze", "spark", "chunk", "flare", "glow", "shock" };

        private readonly HashSet<Renderer> hidden = new HashSet<Renderer>();
        private readonly List<Renderer> found = new List<Renderer>();
        private float nextScan;
        // whether a particle renderer is smoke: its names are read once (reading a name allocates, and the scan comes round every second)
        private readonly Dictionary<ParticleSystemRenderer, bool> isSmoke = new Dictionary<ParticleSystemRenderer, bool>();
        private readonly List<ParticleSystemRenderer> particles = new List<ParticleSystemRenderer>();

        private static bool Has(string name, string[] words)
        {
            for (int i = 0; i < words.Length; i++) if (name.IndexOf(words[i], System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static bool IsSmokeEffect(string name)
        {
            if (name == null) return false;
            // the long orange cloud of Waterfall's solid boosters: flame by its name, smoke to the eye, so it has a switch of its own
            if (name.IndexOf("fireball", System.StringComparison.OrdinalIgnoreCase) >= 0) return !SmokeTuning.WaterfallFireball;
            return Has(name, EffectSmoke) && !Has(name, KeepWords);
        }

        // names = the object of the particle system and its parents inside the part: any of them may say smoke, any may say it is flame
        public static bool IsSmokeParticle(params string[] names)
        {
            bool smoke = false;
            foreach (string n in names)
            {
                if (Has(n, KeepWords)) return false;
                if (Has(n, ParticleSmoke)) smoke = true;
            }
            return smoke;
        }

        private readonly List<string> chain = new List<string>();

        private void Scan()
        {
            found.Clear();
            PadExits.CollectSmoke(found);
            if (SmokeTuning.GroundDust) GroundDust.CollectOthers(found);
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
                    ModuleRaymarchedPlumeTrails onOff = part.FindModuleImplementing<ModuleRaymarchedPlumeTrails>();
                    int first = found.Count;
                    part.GetComponentsInChildren(true, particles);
                    foreach (ParticleSystemRenderer r in particles)
                    {
                        bool smoke;
                        if (!isSmoke.TryGetValue(r, out smoke))
                        {
                            chain.Clear();
                            for (Transform x = r.transform; x != null && x != part.transform; x = x.parent) chain.Add(x.name);
                            isSmoke[r] = smoke = IsSmokeParticle(chain.ToArray());
                        }
                        if (smoke) found.Add(r);
                    }
                    WaterfallBridge.CollectSmoke(part, found);
                    // the mod is switched off on this engine: its own smoke is shown again
                    if (onOff == null || onOff.effects) continue;
                    for (int i = first; i < found.Count; i++) if (found[i] != null && hidden.Remove(found[i])) found[i].forceRenderingOff = false;
                    found.RemoveRange(first, found.Count - first);
                }
            }
        }

        private bool padSmoke, dust;

        private void RestoreAll()
        {
            foreach (Renderer r in hidden) if (r != null) r.forceRenderingOff = false;
            hidden.Clear();
            found.Clear();
            nextScan = 0f;
        }

        private bool fireball;      // the switch as it was at the last scan: what is hidden stays hidden until everything is restored

        private void LateUpdate()
        {
            if (fireball != SmokeTuning.WaterfallFireball || padSmoke != SmokeTuning.PadSmoke || dust != SmokeTuning.GroundDust)
            {
                fireball = SmokeTuning.WaterfallFireball; padSmoke = SmokeTuning.PadSmoke; dust = SmokeTuning.GroundDust;
                RestoreAll();
            }
            // without the trail shader there is nothing of ours to show instead
            bool on = SmokeTuning.HideStockSmoke && SmokeTuning.NewTrail && ModSettings.Enabled && CapsuleTrail.TrailShader != null;
            if (!on) { if (hidden.Count > 0) RestoreAll(); return; }
            if (Time.time >= nextScan)
            {
                nextScan = Time.time + 1f;
                if (isSmoke.Count > 4000) isSmoke.Clear();      // renderers of vessels long gone
                Scan();
                // what has left a vessel (smoke still hanging where a booster was) is in the set from before and stays off
                hidden.RemoveWhere(r => r == null);
                foreach (Renderer r in found) hidden.Add(r);
            }
            foreach (Renderer r in hidden) if (r != null) r.forceRenderingOff = true;      // every frame: others switch Waterfall renderers back on
        }

        private void OnDestroy() { RestoreAll(); }
    }
}
