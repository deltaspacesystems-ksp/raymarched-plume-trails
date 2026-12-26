using System.IO;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // static shader cache: Shader.Find won't find a
    // custom shader until the asset bundle loads
    public static class ShaderCache
    {
        public static Shader SmokeCompositeShader;
        public static Shader HeatHazeShader;
        public static Shader AltitudeMistShader;
        public static Shader PlumeCoreShader;
        public static Shader CryoFrostShader, ColdVapourShader, IceFallShader, ReentryPlasmaShader, WakeFlowShader, HullShapeShader;
        public static Shader EngineFlameShader;
        public static ComputeShader SmokeVolumeSplatCompute;
        public static RenderTexture NoiseTexture;
        // the noise volumes have mip levels and a read-back of one of them proved they are filled: only then may the shader read the coarser levels (see NoiseMips)
        public static volatile bool NoiseMipsOk;
        public static RenderTexture WorleyTexture;          // the noise of the new trail (inverted worley fbm)
    }

    // runs once on the main menu, before any vessel loads
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class AssetLoader : MonoBehaviour
    {
        private const string BundleFileName = "raymarchedplumetrails_bundle";
        // Legacy fallback only. A hardcoded folder name silently breaks for anyone who
        // RENAMES the mod folder: KSP loads the assembly regardless, so the DLL runs and
        // the UI appears while the bundle lookup goes nowhere - "installed, UI works,
        // nothing renders". ResolveBundlePath derives the folder from the assembly.
        private const string BundleRelativePath = "RaymarchedPlumeTrails/Bundles/" + BundleFileName;
        private const string SmokeVolumeSplatComputeAssetName = "SmokeVolumeSplat";
        private const string SmokeCompositeShaderAssetName = "SmokeComposite";

        // Directory this DLL was loaded from, i.e. <GameData>/<whatever>/Plugins.
        // A hot-reloaded DLL is loaded from memory and has no location of its own: the game's list of mods still knows the file.
        // Kept from the first call (the start of the mod): at the next reload the game's list already holds the NEW DLL, and the old one, which saves
        // the settings while it shuts down, would no longer find itself in it
        private static string assemblyDirectory;
        internal static string AssemblyDirectory()
        {
            if (assemblyDirectory != null) return assemblyDirectory;
            System.Reflection.Assembly self = System.Reflection.Assembly.GetExecutingAssembly();
            string file = self.Location;
            if (string.IsNullOrEmpty(file))
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                    if (a.assembly == self) file = a.path;
            if (string.IsNullOrEmpty(file)) return null;
            string dir = Path.GetDirectoryName(file);
            // a DLL hot-reloaded at an earlier reload lies in PluginData/HotReload: it belongs to the Plugins folder of the mod
            if (Path.GetFileName(dir) == "HotReload") dir = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(dir)), "Plugins");
            return assemblyDirectory = dir;
        }

        // Finds the bundle relative to the ASSEMBLY rather than a hardcoded folder name,
        // so renaming the mod folder cannot break it. Tries, in order:
        //   <pluginDir>/../Bundles/<file>   - the normal layout (Plugins and Bundles as
        //                                     siblings inside the mod folder)
        //   <pluginDir>/<file>              - bundle dropped in beside the DLL
        //   GameData/RaymarchedPlumeTrails/Bundles/<file> - legacy absolute path
        // Returns null if none exist.
        private static string ResolveBundlePath()
        {
            string pluginDir = AssemblyDirectory();

            if (!string.IsNullOrEmpty(pluginDir))
            {
                string modDir = Path.GetDirectoryName(pluginDir);
                if (!string.IsNullOrEmpty(modDir))
                {
                    string sibling = Path.Combine(Path.Combine(modDir, "Bundles"), BundleFileName);
                    if (File.Exists(sibling)) return sibling;
                }

                string beside = Path.Combine(pluginDir, BundleFileName);
                if (File.Exists(beside)) return beside;
            }

            string legacy = Path.Combine(
                Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), BundleRelativePath);
            if (File.Exists(legacy)) return legacy;

            return null;
        }

        private static bool assetsLoaded;

        private static bool sceneHooked;
        private void Awake()
        {
            if (!sceneHooked) { sceneHooked = true; CapsuleTrail.HookSceneChange(); }
            SmokeTuningConfig.Load();
            if (!ModSettings.Enabled) { Debug.Log("[PlumeTrails] switched off: no assets are loaded, nothing hooks into the game (switch it on in the settings window: the assets are loaded then)"); return; }
            LoadAssets();
        }

        // called when the mod is switched on while the game runs and nothing was loaded at the start
        public static void EnsureLoaded()
        {
            if (assetsLoaded) return;
            LoadAssets();
        }

        private static void LoadAssets()
        {
            if (assetsLoaded) return;
            assetsLoaded = true;
            // the first lines to look for in any "no smoke" report: what the mod runs on
            Debug.Log(string.Format("[PlumeTrails] version {0} on KSP {1}, Unity {2}, {3}", ModSettings.Version, Versioning.GetVersionString(), Application.unityVersion, SystemInfo.operatingSystem));
            Debug.Log(string.Format("[PlumeTrails] graphics: {0}, {1}, shader level {2}, {3} MB; compute shaders {4}, 3D textures {5}, ARGBHalf {6}",
                SystemInfo.graphicsDeviceName, SystemInfo.graphicsDeviceType, SystemInfo.graphicsShaderLevel, SystemInfo.graphicsMemorySize,
                SystemInfo.supportsComputeShaders, SystemInfo.supports3DTextures, SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)));

            // safe default ztest (LEqual), must be set before any smoke renders
            Shader.SetGlobalInt("_GlobalZTestMode", 4);
            Shader.SetGlobalInt("_ZTestMode", 4);

            string bundlePath = ResolveBundlePath();

            if (bundlePath == null)
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: the shader bundle '" + BundleFileName + "' was not found, neither next to the plugin ("
                    + AssemblyDirectory() + ") nor at GameData/" + BundleRelativePath + ". " + Reinstall);
                return;
            }

            FileInfo file = new FileInfo(bundlePath);
            string what = bundlePath + " (" + file.Length + " bytes, written " + file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") + ")";
            Debug.Log("[PlumeTrails] loading the shader bundle " + what);
            AssetBundle bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: Unity " + Application.unityVersion + " could not read the shader bundle " + what
                    + ". The file is damaged, was replaced while the game was starting, or this Unity version cannot read it. " + Reinstall);
                return;
            }

            // the composite shader has no material of its own, so it is loaded directly
            ShaderCache.SmokeCompositeShader = Load<Shader>(bundle, SmokeCompositeShaderAssetName, "no smoke at all");
            ShaderCache.PlumeCoreShader = Load<Shader>(bundle, "PlumeCore", "no physical plumes");
            ShaderCache.EngineFlameShader = Load<Shader>(bundle, "EngineFlame", "no real flames");
            CapsuleTrail.TrailShader = Load<Shader>(bundle, "TrailCapsules", "no smoke trails");
            ShaderCache.AltitudeMistShader = Load<Shader>(bundle, "AltitudeMist", "no engine mist");
            ShaderCache.HeatHazeShader = Load<Shader>(bundle, "HeatHaze", "no heat haze");
            ShaderCache.CryoFrostShader = Load<Shader>(bundle, "CryoFrost", "no rime on cold tanks");
            ShaderCache.ColdVapourShader = Load<Shader>(bundle, "ColdVapour", "no vapour round cold tanks");
            ShaderCache.IceFallShader = Load<Shader>(bundle, "IceFall", "no ice falls off cold tanks");
            ShaderCache.ReentryPlasmaShader = Load<Shader>(bundle, "ReentryPlasma", "no glowing air at a reentry");
            ShaderCache.WakeFlowShader = Load<Shader>(bundle, "WakeFlow", "no glowing air at a reentry");
            ShaderCache.HullShapeShader = Load<Shader>(bundle, "HullShape", "no glowing air at a reentry");
            ShaderCache.SmokeVolumeSplatCompute = Load<ComputeShader>(bundle, SmokeVolumeSplatComputeAssetName, "no smoke at all (no noise)");
            if (ShaderCache.SmokeVolumeSplatCompute != null) BakeNoiseTexture(ShaderCache.SmokeVolumeSplatCompute);

            // keep assets loaded (false) for the whole game session
            bundle.Unload(false);

            if (ShaderCache.SmokeCompositeShader != null && CapsuleTrail.TrailShader != null && ShaderCache.NoiseTexture != null)
                Debug.Log("[PlumeTrails] ready: shaders and noise loaded, smoke will be drawn in flight");
            else
                Debug.LogError("[PlumeTrails] NOT READY: the smoke will not be drawn. The reason is in the [PlumeTrails] errors above.");
        }

        private const string Reinstall = "Close the game and reinstall the mod (the Plugins and the Bundles folder); if it happens again, send the whole KSP.log.";

        private static T Load<T>(AssetBundle bundle, string name, string without) where T : UnityEngine.Object
        {
            T asset = bundle.LoadAsset<T>(name);
            if (asset == null) Debug.LogError("[PlumeTrails] '" + name + "' is missing from the shader bundle: " + without + ". " + Reinstall);
            return asset;
        }

        // RELOADING THE SHADERS WHILE THE GAME RUNS (Ctrl+Shift+B): the bundle file is read again, the new shaders are put into the materials that already exist
        // (they keep their values and stay in their command buffers, so nothing has to be built again) and the noise is baked again by the new compute shader.
        // Anything missing or unreadable: nothing is changed. Only the shaders: a change that also needs a new DLL needs a restart of the game.
        // shortcut: the old shaders stay in memory until the game is closed - fine for development.
        public static void ReloadShaders()
        {
            string result;
            try { result = Reload(); }
            catch (System.Exception e)
            {
                result = "FAILED: " + e.Message;
                Debug.LogError("[PlumeTrails] shader reload: " + e);
            }
            Debug.Log("[PlumeTrails] shader reload: " + result);
            ScreenMessages.PostScreenMessage("Plume Trails: " + result, 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        private static string Reload()
        {
            if (!assetsLoaded) return "nothing to reload, the assets were never loaded (the mod is off)";
            string path = ResolveBundlePath();
            if (path == null) return "FAILED: the bundle file was not found";
            // from memory: the file is read now and is not held open, it can be replaced again at any time
            AssetBundle bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(path));
            if (bundle == null) return "FAILED: the bundle could not be loaded (half written?), the old shaders stay";
            try
            {
                string[] names = { SmokeCompositeShaderAssetName, "PlumeCore", "TrailCapsules", "HeatHaze", "AltitudeMist", "CryoFrost", "ColdVapour", "IceFall", "ReentryPlasma", "WakeFlow", "HullShape", "EngineFlame" };
                Shader[] old = { ShaderCache.SmokeCompositeShader, ShaderCache.PlumeCoreShader, CapsuleTrail.TrailShader, ShaderCache.HeatHazeShader, ShaderCache.AltitudeMistShader, ShaderCache.CryoFrostShader, ShaderCache.ColdVapourShader, ShaderCache.IceFallShader, ShaderCache.ReentryPlasmaShader, ShaderCache.WakeFlowShader, ShaderCache.HullShapeShader, ShaderCache.EngineFlameShader };
                Shader[] fresh = new Shader[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    fresh[i] = bundle.LoadAsset<Shader>(names[i]);
                    if (fresh[i] == null || !fresh[i].isSupported) return "FAILED: shader " + names[i] + " is missing or broken, the old shaders stay";
                }
                ComputeShader compute = bundle.LoadAsset<ComputeShader>(SmokeVolumeSplatComputeAssetName);
                if (compute == null) return "FAILED: the compute shader is missing, the old shaders stay";

                int materials = 0;
                foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
                {
                    int i = System.Array.IndexOf(old, m.shader);
                    if (i < 0) continue;
                    int queue = m.renderQueue;
                    m.shader = fresh[i];
                    m.renderQueue = queue;
                    materials++;
                }
                ShaderCache.SmokeCompositeShader = fresh[0];
                ShaderCache.PlumeCoreShader = fresh[1];
                CapsuleTrail.TrailShader = fresh[2];
                ShaderCache.HeatHazeShader = fresh[3];
                ShaderCache.AltitudeMistShader = fresh[4];
                ShaderCache.CryoFrostShader = fresh[5];
                ShaderCache.ColdVapourShader = fresh[6];
                ShaderCache.IceFallShader = fresh[7];
                ShaderCache.ReentryPlasmaShader = fresh[8];
                ShaderCache.WakeFlowShader = fresh[9];
                ShaderCache.HullShapeShader = fresh[10];
                ShaderCache.EngineFlameShader = fresh[11];

                RenderTexture oldNoise = ShaderCache.NoiseTexture, oldWorley = ShaderCache.WorleyTexture;
                ShaderCache.SmokeVolumeSplatCompute = compute;
                BakeNoiseTexture(compute);
                if (oldNoise != null && ShaderCache.NoiseTexture != oldNoise) { oldNoise.Release(); Destroy(oldNoise); }
                if (oldWorley != null && ShaderCache.WorleyTexture != oldWorley) { oldWorley.Release(); Destroy(oldWorley); }
                TrailShadowMaps.Retry();
                return "shaders reloaded (" + materials + " materials, bundle of " + File.GetLastWriteTime(path).ToString("HH:mm:ss") + ")";
            }
            finally { bundle.Unload(false); }
        }

        // Bakes the tileable noise volume once per session, replacing the procedural
        // fbm/perlin-worley the fragment shader used to evaluate at every density sample
        // (~500 hash calls each, up to ~160 samples per pixel) with a few 3D fetches.
        private const int NoiseResolution = 128;
        // Lattice cells spanned by the texture, i.e. how far the noise runs before it
        // repeats - tens of metres of world space, longer than the trail is wide. The
        // repeat lives in a WARP field rather than in the silhouette, so it reads as
        // variation. Raising it lengthens the period at the cost of texel density.
        private const float NoisePeriod = 8f;

        private static void BakeNoiseTexture(ComputeShader compute)
        {
            // HARD requirements. Every density sample reads the baked volume, so without
            // it the smoke vanishes or renders as a blob - and all three fail SILENTLY:
            // Dispatch on an unsupported device is a no-op and Create() just returns false.
            // KSP forced to OpenGL or DX9 is the usual cause; this needs SM5.0.
            if (!SystemInfo.supportsComputeShaders)
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: this graphics mode (" + SystemInfo.graphicsDeviceType + ") has no compute shaders. The mod needs DirectX 11 or 12: "
                    + "remove -force-glcore, -force-opengl or -force-d3d9 from the launch options.");
                return;
            }

            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: the graphics card cannot make ARGBHalf render textures (" + SystemInfo.graphicsDeviceName + ", "
                    + SystemInfo.graphicsDeviceType + "). Update the graphics driver; if that does not help, the card is too old for the mod.");
                return;
            }

            // FindKernel throws on a missing kernel; one is missing when the bundle has no code for this graphics API
            if (!compute.HasKernel("BakeNoise"))
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: the shader bundle has no noise code for " + SystemInfo.graphicsDeviceType
                    + ". Start KSP with -force-d3d11, or install the newest version of the mod.");
                return;
            }
            int kernel = compute.FindKernel("BakeNoise");

            RenderTexture tex = new RenderTexture(NoiseResolution, NoiseResolution, 0, RenderTextureFormat.ARGBHalf)
            {
                dimension = UnityEngine.Rendering.TextureDimension.Tex3D,
                volumeDepth = NoiseResolution,
                enableRandomWrite = true,
                // Repeat is what makes the tiling work at all - the bake is periodic,
                // but only if sampling wraps instead of clamping at the faces
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                useMipMap = true,
                autoGenerateMips = false
            };
            // Create() returning false is the last silent failure in this chain - a
            // writable 3D target can be refused even where compute itself is supported.
            if (!tex.Create())
            {
                Debug.LogError("[PlumeTrails] NO SMOKE: the graphics card refused the " + NoiseResolution + "^3 noise volume (" + SystemInfo.graphicsDeviceName
                    + ", " + SystemInfo.graphicsDeviceType + ", shader level " + SystemInfo.graphicsShaderLevel + "). Update the graphics driver.");
                return;
            }

            compute.SetTexture(kernel, "_NoiseOut", tex);
            compute.SetInts("_NoiseResolution", NoiseResolution, NoiseResolution, NoiseResolution);
            compute.SetFloat("_NoisePeriod", NoisePeriod);
            compute.SetFloat("_NoiseGradient", SmokeTuning.GradientNoise ? 1f : 0f);

            int groups = NoiseResolution / 4; // kernel is [numthreads(4,4,4)]
            compute.Dispatch(kernel, groups, groups, groups);

            tex.GenerateMips();
            ShaderCache.NoiseTexture = tex;
            Shader.SetGlobalTexture("_RaymarchedPlumeTrailsNoise", tex);
            BakeWorleyTexture(compute);
            Shader.SetGlobalFloat("_NoiseTilePeriod", NoisePeriod);

            Debug.Log(string.Format(
                "[PlumeTrails] Baked {0}^3 noise texture, period {1} cells.",
                NoiseResolution, NoisePeriod));
        }

        // THE NOISE OF THE NEW TRAIL: an inverted worley fbm (round, billowy lobes - no perlin, whose ridges read as a bony spine with bits stuck to it),
        // stretched to 0..1 by the min / max of the whole volume (found with atomics on the GPU). 4 cells per tile in the first octave, 5 octaves.
        private const int WorleyCells = 3, WorleyOctaves = 8;        // like KSA: big base puffs (~1 radius) with 8 octaves of smaller puffs on them; 3 octaves showed plates and terraces at a sharp edge
        private static void BakeWorleyTexture(ComputeShader compute)
        {
            if (!compute.HasKernel("BakeWorley") || !compute.HasKernel("NormalizeWorley")) { Debug.LogError("[PlumeTrails] NO SMOKE: the shader bundle is from another version of the mod (no BakeWorley code). " + Reinstall); return; }
            int kb = compute.FindKernel("BakeWorley"), kn = compute.FindKernel("NormalizeWorley");
            RenderTexture wt = new RenderTexture(NoiseResolution, NoiseResolution, 0, RenderTextureFormat.RHalf)
            {
                dimension = UnityEngine.Rendering.TextureDimension.Tex3D,
                volumeDepth = NoiseResolution,
                enableRandomWrite = true,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                useMipMap = true,
                autoGenerateMips = false
            };
            if (!wt.Create()) { Debug.LogError("[PlumeTrails] NO SMOKE: the graphics card refused the billow noise volume (" + SystemInfo.graphicsMemorySize + " MB of graphics memory). Update the graphics driver or free graphics memory."); return; }
            ComputeBuffer stats = new ComputeBuffer(2, 4);
            stats.SetData(new uint[] { 0u, 0xffffffffu });
            compute.SetInts("_NoiseResolution", NoiseResolution, NoiseResolution, NoiseResolution);
            compute.SetInt("_WorleyCells", WorleyCells);
            compute.SetInt("_WorleyOctaves", WorleyOctaves);
            compute.SetFloat("_WorleySoftK", 24f);        // nearly the plain minimum: the creases between the cells are the valleys of the cauliflower (4 rounded them into clay)
            int groups = NoiseResolution / 4;
            compute.SetTexture(kb, "_WorleyOut", wt); compute.SetBuffer(kb, "_WorleyStats", stats);
            compute.Dispatch(kb, groups, groups, groups);
            compute.SetTexture(kn, "_WorleyOut", wt); compute.SetBuffer(kn, "_WorleyStats", stats);
            compute.Dispatch(kn, groups, groups, groups);
            stats.Release();
            wt.GenerateMips();
            VerifyNoiseMips(wt);
            ShaderCache.WorleyTexture = wt;
            Shader.SetGlobalTexture("_TrWorleyNoise", wt);
            Debug.Log("[PlumeTrails] Baked the " + NoiseResolution + "^3 worley noise of the trail (" + WorleyCells + " cells, " + WorleyOctaves + " octaves).");
        }

        // THE MIPS OF THE NOISE: the shader reads the noise at the level that matches the step of the ray (finer detail than a step can show only aliases into sparkle and
        // flicker). A render texture that was asked to make its mips may silently leave them empty on some devices, and an empty mip would turn the smoke transparent: so a level
        // is read back from the GPU and the coarser levels are used only when it holds noise (its mean is the mean of the normalised noise, far from zero).
        private static void VerifyNoiseMips(RenderTexture wt)
        {
            ShaderCache.NoiseMipsOk = false;
            if (!SystemInfo.supportsAsyncGPUReadback) { Debug.Log("[PlumeTrails] noise mips: no async read-back on this device, the noise is read at its finest level."); return; }
            UnityEngine.Rendering.AsyncGPUReadback.Request(wt, 3, request =>
            {
                if (request.hasError) { Debug.Log("[PlumeTrails] noise mips: the read-back failed, the noise is read at its finest level."); return; }
                var data = request.GetData<ushort>();
                int n = data.Length;
                if (n == 0) return;
                float sum = 0f;
                for (int i = 0; i < n; i++) sum += Mathf.HalfToFloat(data[i]);
                float mean = sum / n;
                ShaderCache.NoiseMipsOk = mean > 0.05f && mean < 0.95f;
                Debug.Log(string.Format("[PlumeTrails] noise mips: level 3 holds {0} values, mean {1:F3} -> {2}", n, mean, ShaderCache.NoiseMipsOk ? "used" : "NOT used (empty)"));
            });
        }

    }
}
