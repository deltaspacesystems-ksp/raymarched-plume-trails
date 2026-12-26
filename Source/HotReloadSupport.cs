using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // RELOADING THE DLL WHILE THE GAME RUNS (development, with the mod HotReloadKSP). Ctrl+Shift+N loads <mod>/PluginData/HotReload/RaymarchedPlumeTrails.dll over
    // the running one. From PluginData on purpose: the game loads no DLLs from there, and the DLL in use is never overwritten (Windows may hold it).
    // HotReloadKSP swaps the vessel modules itself. Its way with the other components (the new one gets the old one's fields, THEN the old one is destroyed) does
    // not fit this mod: the old one's cleanup would destroy the materials and command buffers the new one had just been given. So the new DLL first has the old one
    // take everything of its own down (nothing is left to copy), then starts its modules fresh, the way a scene load does.
    // The trail in the sky is lost at a reload. The old code stays in memory until the game is closed.
    internal static class HotReloadSupport
    {
        private const string DllName = "RaymarchedPlumeTrails.dll";

        internal static void Request()
        {
            try
            {
                Type loader = null;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a.name == "HotReloadKSP") loader = a.assembly.GetType("HotReloadKSP.HotReload");
                MethodInfo reload = loader == null ? null : loader.GetMethod("Reload", new[] { typeof(string) });
                if (reload == null) { Say("DLL reload needs the mod HotReloadKSP, it is not installed"); return; }
                string folder = AssetLoader.AssemblyDirectory();
                if (folder == null) { Say("DLL reload FAILED: the folder of the mod is unknown"); return; }
                string dll = Path.Combine(Path.GetDirectoryName(folder), "PluginData", "HotReload", DllName);
                if (!File.Exists(dll)) { Say("no new DLL to load (expected PluginData/HotReload/" + DllName + " in the mod folder)"); return; }
                // at the end of the frame, from the game's own object: the component that took the key press is destroyed by the reload
                HighLogic.fetch.StartCoroutine(NextFrame(reload, dll));
            }
            catch (Exception e) { Debug.LogError("[PlumeTrails] DLL reload: " + e); Say("DLL reload FAILED: " + e.Message); }
        }

        private static System.Collections.IEnumerator NextFrame(MethodInfo reload, string dll)
        {
            yield return null;
            try { reload.Invoke(null, new object[] { dll }); }
            catch (Exception e)
            {
                Debug.LogError("[PlumeTrails] DLL reload: " + e);
                Say("DLL reload FAILED - restart the game (see the log)");
            }
        }

        private static void Say(string text)
        {
            Debug.Log("[PlumeTrails] " + text);
            ScreenMessages.PostScreenMessage("Plume Trails: " + text, 6f, ScreenMessageStyle.UPPER_CENTER);
        }

        // HotReloadKSP calls this in the NEW DLL, before it touches any component
        private static void OnHotLoad(Assembly oldAssembly)
        {
            if (oldAssembly == null) return;
            Type old = oldAssembly.GetType(typeof(HotReloadSupport).FullName);
            MethodInfo shutdown = old == null ? null : old.GetMethod("Shutdown", BindingFlags.Static | BindingFlags.NonPublic);
            if (shutdown == null) { Say("DLL reload FAILED: the running DLL cannot shut itself down - restart the game"); return; }
            shutdown.Invoke(null, null);
            StartModules();
            Step("test link", StartTestLink);
            object[] build = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
            Say("DLL reloaded" + (build.Length > 0 ? ", " + ((AssemblyInformationalVersionAttribute)build[0]).InformationalVersion : ""));
        }

        // The link for test builds (GameData/AstraDeltaLink), copied in while the game ran: the game itself would only load it at its next start.
        private static void StartTestLink()
        {
            string dll = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/AstraDeltaLink/AstraDeltaLink.dll");
            if (!File.Exists(dll)) return;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "AstraDeltaLink") return;      // runs already
            new GameObject("AstraDeltaLink").AddComponent(Assembly.Load(File.ReadAllBytes(dll)).GetType("AstraDeltaLink.Link", true));
        }

        // runs in the OLD DLL: everything it put into the game is taken out again
        private static void Shutdown()
        {
            Step("settings", SmokeTuningConfig.Save);          // what was changed in the window is kept over the reload
            Step("trail", CapsuleTrail.Shutdown);
            Assembly self = Assembly.GetExecutingAssembly();
            foreach (MonoBehaviour b in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (b == null || b.GetType().Assembly != self || b is VesselModule || b is PartModule || b is ScenarioModule || !b.gameObject.scene.IsValid()) continue;
                MonoBehaviour component = b;
                Step(component.GetType().Name, () => UnityEngine.Object.DestroyImmediate(component));      // OnDestroy removes its buffers, buttons, lights
            }
            Step("shadow maps", TrailShadowMaps.Release);
            Step("noise", () =>
            {
                if (ShaderCache.NoiseTexture != null) ShaderCache.NoiseTexture.Release();
                if (ShaderCache.WorleyTexture != null) ShaderCache.WorleyTexture.Release();
            });
        }

        // one part failing must not leave the rest hanging on the cameras
        private static void Step(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Debug.LogError("[PlumeTrails] DLL reload, shutting down " + what + ": " + e); }
        }

        // what the game would do at a scene load: the asset loader (settings, shaders, noise) first, then in flight every flight module
        private static void StartModules()
        {
            new GameObject("AssetLoader").AddComponent<AssetLoader>();
            if (!HighLogic.LoadedSceneIsFlight) return;
            foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
            {
                object[] addon = type.GetCustomAttributes(typeof(KSPAddon), false);
                if (addon.Length > 0 && ((KSPAddon)addon[0]).startup == KSPAddon.Startup.Flight) new GameObject(type.Name).AddComponent(type);
            }
        }
    }
}
