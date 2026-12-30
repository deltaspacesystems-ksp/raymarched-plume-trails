using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // What we draw, other mods do not draw as well: two of them on one vessel only cover each other. The player chooses with the switches of RPT. Nothing of it
    // reaches the settings or files of the other mods, and everything of theirs comes back when ours is switched off.
    // Glow of a reentry: Firefly and Billow. Trail of the engines: Billow, which would stop ours (its explosions, pad cloud, dust and smoke of wrecks stay).
    internal static class OtherMods
    {
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly object Never = int.MaxValue / 2, Soon = 1;
        private static bool looked, hidden, trailOurs;
        // Firefly: an effect per vessel, made again after a countdown of frames
        private static Type firefly; private static FieldInfo loaded, delay; private static MethodInfo remove; private static readonly object[] whole = { false };
        // Billow: the glowing cloud round each vessel
        private static FieldInfo nears, glow, coma, fuel, fuelName;

        // every frame while a flight runs
        public static void Hide(bool hide, bool trail)
        {
            trailOurs = trail;
            if (!looked) { looked = true; FindFirefly(); FindBillow(); }
            if (firefly != null && (hide || hidden))
                foreach (Vessel v in FlightGlobals.VesselsLoaded)
                {
                    if (v == null || v.vesselModules == null) continue;
                    foreach (VesselModule m in v.vesselModules)
                    {
                        if (m == null || m.GetType() != firefly) continue;
                        try
                        {
                            if (hide && (bool)loaded.GetValue(m)) remove.Invoke(m, whole);
                            delay.SetValue(m, hide ? Never : Soon);
                        }
                        catch (Exception e) { Debug.LogWarning("[PlumeTrails] the glow of Firefly can not be hidden: " + (e.InnerException ?? e).Message); firefly = null; return; }
                    }
                }
            hidden = hide;
        }

        private static Assembly Loaded(string name)
        {
            if (AssemblyLoader.loadedAssemblies == null) return null;       // outside the game
            foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies) if (a != null && a.name == name) return a.assembly;
            return null;
        }

        private static void FindFirefly()
        {
            Assembly a = Loaded("Firefly"); if (a == null) return;
            Type t = a.GetType("Firefly.AtmoFxModule");
            if (t != null) { loaded = t.GetField("isLoaded", All); delay = t.GetField("reloadDelayFrames", All); remove = t.GetMethod("RemoveVesselFx", All, null, new[] { typeof(bool) }, null); }
            if (loaded != null && delay != null && remove != null) { firefly = t; Debug.Log("[PlumeTrails] Firefly found: while the glowing air of RPT is on, Firefly does not draw its own"); }
            else Debug.LogWarning("[PlumeTrails] this version of Firefly is unknown: its glow is drawn over ours");
        }

        // Billow has no switch for the glow alone. It needs Harmony itself, so Harmony is there; by reflection, because without Billow it may not be.
        private static void FindBillow()
        {
            Assembly a = Loaded("Billow"); if (a == null) return;
            object id = null; MethodInfo patch = null; Func<string, object> own = null; Type core = null;
            try
            {
                Type harmony = null, wrap = null;
                foreach (Assembly h in AppDomain.CurrentDomain.GetAssemblies()) if (h.GetName().Name == "0Harmony") { harmony = h.GetType("HarmonyLib.Harmony", true); wrap = h.GetType("HarmonyLib.HarmonyMethod", true); break; }
                patch = harmony.GetMethod("Patch"); id = Activator.CreateInstance(harmony, "RaymarchedPlumeTrails.OtherMods");
                own = name => Activator.CreateInstance(wrap, typeof(OtherMods).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
                core = a.GetType("Billow.Core", true);
                // its engine smoke first: if that can not be switched off, ours stays off as Billow wants it, rather than two trails in one place
                MethodInfo engine = core.GetMethod("Engine", All); Type gun = engine.GetParameters()[0].ParameterType.GetGenericArguments()[0];
                fuel = gun.GetField("fuel", All); fuelName = fuel.FieldType.GetField("name", All); if (fuelName == null) throw new MissingMemberException("not as in 1.3");
                object[] off = new object[patch.GetParameters().Length]; off[0] = engine; off[1] = own("NoEngineSmoke"); patch.Invoke(id, off);
                Type kinds = harmony.Assembly.GetType("HarmonyLib.HarmonyPatchType", true);
                harmony.GetMethod("Unpatch", new[] { typeof(MethodBase), kinds, typeof(string) }).Invoke(id, new object[] { typeof(LaunchSmokeController).GetMethod("FixedUpdate", All), Enum.Parse(kinds, "Prefix"), "Billow" });
                Debug.Log("[PlumeTrails] Billow found: while the trail of RPT is on, Billow leaves no engine smoke; switch the trail off in the RPT window to see that of Billow");
            }
            catch (Exception e) { Debug.LogWarning("[PlumeTrails] the engine smoke of Billow can not be switched off, it replaces our trail: " + (e.InnerException ?? e).Message); }
            try
            {
                Type near = core.GetNestedType("Near", BindingFlags.NonPublic | BindingFlags.Public);
                nears = core.GetField("nears", All); glow = near.GetField("glow", All); coma = near.GetField("coma", All);
                MethodInfo feed = core.GetMethod("Feed", All), entry = core.GetMethod("Entry", All, null, Type.EmptyTypes, null);
                if (nears == null || glow == null || coma == null || feed == null || entry == null) throw new MissingMemberException("not as in 1.3");
                object[] first = new object[patch.GetParameters().Length], second = new object[first.Length];
                first[0] = feed; first[1] = own("NoShine"); second[0] = entry; second[2] = own("NoGlow");
                patch.Invoke(id, first); patch.Invoke(id, second);
                Debug.Log("[PlumeTrails] Billow found: while the glowing air of RPT is on, Billow draws no glow of its own at a reentry");
            }
            catch (Exception e) { Debug.LogWarning("[PlumeTrails] the glow of Billow can not be hidden: " + (e.InnerException ?? e).Message); }
        }

        // before Billow draws the smoke of a group of engines; a torn tank smokes the same way and stays
        private static bool NoEngineSmoke(object __0)
        {
            if (!trailOurs) return true;
            IList engines = (IList)__0;
            return engines.Count > 0 && (string)fuelName.GetValue(fuel.GetValue(engines[0])) == "wreck";
        }

        // before Billow adds to a trail: only trails of a reentry shine
        private static void NoShine(ref float shine) { if (hidden && shine > 0f) shine = 0f; }

        // after Billow has set up the glowing clouds of this frame
        private static void NoGlow(object __instance)
        {
            if (!hidden) return;
            foreach (object n in (IEnumerable)nears.GetValue(__instance)) { glow.SetValue(n, 0f); coma.SetValue(n, 0f); }
        }
    }
}
