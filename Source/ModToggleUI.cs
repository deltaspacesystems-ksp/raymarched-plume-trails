using System.Collections.Generic;
using System.IO;
using UnityEngine;
using KSP.UI.Screens;

namespace RaymarchedPlumeTrails
{
    // global on/off switch, read by LaunchSmokeController every FixedUpdate
    public static class ModSettings
    {
        public static bool Enabled { get { return SmokeTuning.ModEnabled; } set { SmokeTuning.ModEnabled = value; } }

        // One place for the name, so the window title, the launcher tooltip and anything
        // else that shows it cannot drift apart. The GameData folder and the assembly keep
        // their original names on purpose - renaming those breaks existing installs.
        public const string DisplayName = "Raymarched Plume Trails";
        // from the assembly (the csproj <Version>), so the window cannot show a different number than the build
        public static readonly string Version = typeof(ModSettings).Assembly.GetName().Version.ToString(3);
    }

    // toolbar button + tiny window to flip ModSettings.Enabled during flight
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ModToggleUI : MonoBehaviour
    {
        private ApplicationLauncherButton button;
        private bool showWindow;
        // The tuning sliders are a developer surface, not something a player wants in
        // their face on every launch, so the panel opens as just the on/off switch and
        // everything else lives behind one button.
        private Vector2 scroll;
        private Texture2D iconOn;
        private Texture2D iconOff;

        private void Start()
        {
            Texture2D logo = LoadLogo();
            if (logo != null)
            {
                iconOn = logo;
                iconOff = Dim(logo, 0.4f);
            }
            else
            {
                // Plain colours if the icon is missing, so a bad install still gets a
                // usable button instead of no button at all.
                iconOn = MakeIcon(new Color(0.85f, 0.9f, 1f));
                iconOff = MakeIcon(new Color(0.35f, 0.35f, 0.35f));
            }
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            if (ApplicationLauncher.Ready) AddButton();      // started later than the toolbar (a reloaded DLL): the event will not come again
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (button != null && ApplicationLauncher.Instance != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(button);
            }
        }

        // Icons/logo.png, found relative to the ASSEMBLY rather than a fixed folder name -
        // same reasoning as AssetLoader.ResolveBundlePath, since renaming the mod folder
        // has broken asset lookup here once before.
        // 256, well above the ~38px the launcher actually draws.
        //
        // KSP hands the button texture to a UI shader that samples it with bilinear
        // filtering, so supplying it already reduced to button size throws away the detail
        // before the GPU ever gets it and the logo comes out as mush. Downscaling from the
        // source to 256 keeps enough for the final reduction to stay sharp, and a 256px
        // RGBA texture is a quarter of a megabyte - irrelevant next to the 3D noise volume.
        private const int IconSize = 256;

        private static Texture2D LoadLogo()
        {
            string path = ResolveLogoPath();
            if (path == null)
            {
                Debug.LogWarning("[HairyBlob] Icons/logo.png not found - using a plain button icon.");
                return null;
            }

            Texture2D full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!full.LoadImage(File.ReadAllBytes(path)))
            {
                Debug.LogWarning("[HairyBlob] Icons/logo.png could not be decoded.");
                Destroy(full);
                return null;
            }

            Texture2D icon = Downscale(full, IconSize);
            Destroy(full);
            return icon;
        }

        private static string ResolveLogoPath()
        {
            string pluginDir = AssetLoader.AssemblyDirectory();
            if (string.IsNullOrEmpty(pluginDir)) return null;

            string modDir = Path.GetDirectoryName(pluginDir);
            if (!string.IsNullOrEmpty(modDir))
            {
                string sibling = Path.Combine(Path.Combine(modDir, "Icons"), "logo.png");
                if (File.Exists(sibling)) return sibling;
            }

            string beside = Path.Combine(pluginDir, "logo.png");
            return File.Exists(beside) ? beside : null;
        }

        // Box-filter downscale to IconSize. The art is ~900px square, so point sampling
        // would drop almost all of it and alias badly.
        //
        // Averaging is done on PREMULTIPLIED colour: the transparent pixels around the
        // artwork are transparent BLACK, so averaging straight RGB across an edge pulls
        // it toward black and leaves a dark fringe.
        private static Texture2D Downscale(Texture2D src, int size)
        {
            Color[] source = src.GetPixels();
            int sw = src.width;
            int sh = src.height;
            Color[] dest = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                int y0 = y * sh / size;
                int y1 = Mathf.Max(y0 + 1, (y + 1) * sh / size);
                for (int x = 0; x < size; x++)
                {
                    int x0 = x * sw / size;
                    int x1 = Mathf.Max(x0 + 1, (x + 1) * sw / size);

                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    int n = 0;
                    for (int sy = y0; sy < y1; sy++)
                    {
                        for (int sx = x0; sx < x1; sx++)
                        {
                            Color c = source[sy * sw + sx];
                            r += c.r * c.a;
                            g += c.g * c.a;
                            b += c.b * c.a;
                            a += c.a;
                            n++;
                        }
                    }

                    if (n == 0 || a <= 0.0001f)
                    {
                        dest[y * size + x] = new Color(0f, 0f, 0f, 0f);
                        continue;
                    }

                    // divide by the accumulated alpha to undo the premultiply
                    dest[y * size + x] = new Color(r / a, g / a, b / a, a / n);
                }
            }

            Texture2D icon = new Texture2D(size, size, TextureFormat.RGBA32, false);
            icon.SetPixels(dest);
            icon.Apply();
            return icon;
        }

        // Greyed-out copy for the disabled state. Alpha is untouched so the silhouette
        // stays identical and only the button's brightness changes.
        private static Texture2D Dim(Texture2D src, float amount)
        {
            Color[] pixels = src.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
            {
                float lum = pixels[i].grayscale * amount;
                pixels[i] = new Color(lum, lum, lum, pixels[i].a);
            }

            Texture2D dimmed = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            dimmed.SetPixels(pixels);
            dimmed.Apply();
            return dimmed;
        }

        private static Texture2D MakeIcon(Color color)
        {
            Texture2D tex = new Texture2D(IconSize, IconSize);
            Color[] pixels = new Color[IconSize * IconSize];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        // closing the window saves what was changed (only the changed values: see SmokeTuningConfig)
        private void Close()
        {
            if (showWindow) SmokeTuningConfig.Save();
            showWindow = false;
        }

        private void AddButton()
        {
            if (button != null) return;
            button = ApplicationLauncher.Instance.AddModApplication(
                () => showWindow = true,
                () => Close(),
                null, null, null, null,
                ApplicationLauncher.AppScenes.FLIGHT,
                ModSettings.Enabled ? iconOn : iconOff);
        }

        // ------------------------------------------------------------------------------------------------------------
        //  Window: Unity's default IMGUI look, nothing custom. A plain window with its title; on top the Simple / Advanced
        //  switch (and in Advanced the search box and the tab bar); in Advanced the sections of the tab on the left as
        //  plain buttons that scroll to them; the controls in a scroll view; a corner box to resize.
        // ------------------------------------------------------------------------------------------------------------
        private static readonly string[] TabNames = { "General", "Engines", "Physics", "Legacy shape", "Legacy light", "Effects", "Explosions", "Extras", "Trail" };
        private static readonly int[] TabOrder = { 0, 8, 1, 2, 5, 7 };      // the order on the tab bar
        private static string[] tabLabels;
        private static readonly string[] ModeNames = { "Simple", "Advanced" };
        // the window opens in the SIMPLE view (the switches a player wants); every slider is behind "Advanced"
        private static bool advanced;
        private static int tab;
        private static string search = "";
        private static Rect windowRectStatic = new Rect(120, 80, 600, 640);
        private static bool resizing;

        // section bookkeeping (rebuilt every repaint; the left column reads the previous one)
        private static int curTab;
        private static string curSec = "";
        private static bool secDrawn;
        private static List<string> shownSections = new List<string>();
        private static List<string> nextSections = new List<string>();
        private static readonly Dictionary<string, float> secY = new Dictionary<string, float>();
        private static bool anyVisible;

        private static void Sec(int tabIndex, string name)
        {
            curTab = tabIndex; curSec = name; secDrawn = false;
        }

        private static readonly string[] RemovedSections = { "Explosions", "Pad fluid (GPU)", "Pad cloud", "Pad flow rays (experimental)", "Deflector & water", "Steam" };

        private static bool Vis(string label)
        {
            if (curTab == 3 || curTab == 4 || curTab == 6 || System.Array.IndexOf(RemovedSections, curSec) >= 0) return false;      // legacy renderer tabs and the explosions are gone from the window
            bool searching = search.Length > 0;
            if (searching)
            {
                if (label.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0
                    && curSec.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0
                    && TabNames[curTab].IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            else if (curTab != tab) return false;

            anyVisible = true;
            if (!secDrawn)
            {
                secDrawn = true;
                GUILayout.Space(8);
                GUILayout.Label("<b>" + curSec + "</b>" + (searching ? "  (" + TabNames[curTab] + ")" : ""));
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    secY[curSec] = GUILayoutUtility.GetLastRect().y;
                    if (!nextSections.Contains(curSec)) nextSections.Add(curSec);
                }
            }
            return true;
        }

        private static float Slider(string label, float value, float min, float max)
        {
            if (!Vis(label.Trim())) return value;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(300));
            GUILayout.Label(value.ToString("F2"), GUILayout.Width(52));
            float result = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.EndHorizontal();
            return result;
        }

        private static void Note(string text)
        {
            if (!Vis(text)) return;
            GUILayout.Label("<color=#e0b050>" + text + "</color>");
        }

        private static bool Tog(bool value, string label)
        {
            if (!Vis(label.Trim())) return value;
            return GUILayout.Toggle(value, label);
        }

        private static bool Btn(string label)
        {
            if (!Vis(label.Trim())) return false;
            return GUILayout.Button(label);
        }

        private static void PrintValues()
        {
            Debug.Log(string.Format(
                    "[PlumeTrails] tuning: Detail={0:F2} Erosion={1:F2} Interior={2:F2} " +
                    "Warp={2:F2} NoiseScale={3:F3} Density={4:F2} Absorption={5:F2} " +
                    "Ambient={6:F2} SelfShadow={7:F2} ShadowSoft={8:F2} ShadowDark={9:F2} SpineBlend={10:F2} LightReach={11:F0} Macro={12:F2}/{13:F3}",
                    SmokeTuning.DetailStrength, SmokeTuning.EdgeErosionStrength,
                    SmokeTuning.SilhouetteWarpStrength,
                    SmokeTuning.SilhouetteNoiseScale, SmokeTuning.Density,
                    SmokeTuning.Absorption, SmokeTuning.AmbientFloor,
                    SmokeTuning.ShadowStrength, SmokeTuning.ShadowExtinction,
                    SmokeTuning.ShadowDarkness, SmokeTuning.SpineBlend,
                    SmokeTuning.LightReach,
                    SmokeTuning.MacroStrength, SmokeTuning.MacroNoiseScale));
        }

        private const float LeftW = 150f;
        private float scrollTo = -1f;          // a section button was clicked: scroll there on the next layout

        private void Update()
        {
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.B))
                AssetLoader.ReloadShaders();
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.N))
                HotReloadSupport.Request();
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.L))
                LightProbe.Request();
        }

        private void OnGUI()
        {
            if (!showWindow || EveCalibOverlay.DumpFrames > 0) return;
            GUISkin keepSkin = GUI.skin;
            GUI.skin = null;                       // Unity's default skin, not KSP's
            windowRectStatic = GUILayout.Window(834621, windowRectStatic, DrawWindow, ModSettings.DisplayName + " " + ModSettings.Version,
                GUILayout.Width(windowRectStatic.width), GUILayout.Height(windowRectStatic.height));
            GUI.skin = keepSkin;
        }

        private void SetTab(int i)
        {
            if (tab == i && search.Length == 0) return;
            tab = i; search = ""; scroll = Vector2.zero;
        }

        private void DrawWindow(int id)
        {
            Event ev = Event.current;
            bool repaint = ev.type == EventType.Repaint;
            if (tabLabels == null)
            {
                tabLabels = new string[TabOrder.Length];
                for (int i = 0; i < TabOrder.Length; i++) tabLabels[i] = TabNames[TabOrder[i]];
            }

            // ---- top row: the mode, the search (advanced), close
            GUILayout.BeginHorizontal();
            int mode = GUILayout.Toolbar(advanced ? 1 : 0, ModeNames, GUILayout.Width(180));
            if ((mode == 1) != advanced)
            {
                advanced = mode == 1; search = ""; scroll = Vector2.zero;
                windowRectStatic.width = advanced ? Mathf.Max(windowRectStatic.width, 860f) : 600f;
            }
            GUILayout.FlexibleSpace();
            if (advanced)
            {
                GUILayout.Label("Search", GUILayout.ExpandWidth(false));
                string ns = GUILayout.TextField(search, GUILayout.Width(170));
                if (ns != search) { search = ns; scroll = Vector2.zero; }
            }
            if (GUILayout.Button("Close", GUILayout.ExpandWidth(false)))
            {
                Close();
                if (button != null) button.SetFalse(false);
            }
            GUILayout.EndHorizontal();

            // ---- advanced: the tab bar
            if (advanced)
            {
                int cur = search.Length > 0 ? -1 : System.Array.IndexOf(TabOrder, tab);
                int sel = GUILayout.Toolbar(cur, tabLabels);
                if (sel != cur && sel >= 0) SetTab(TabOrder[sel]);
            }

            GUILayout.BeginHorizontal();
            // ---- advanced: the sections of this tab (or of the matches)
            if (advanced)
            {
                GUILayout.BeginVertical(GUILayout.Width(LeftW));
                for (int i = 0; i < shownSections.Count; i++)
                {
                    float y;
                    if (GUILayout.Button(shownSections[i]) && secY.TryGetValue(shownSections[i], out y)) scrollTo = Mathf.Max(0f, y - 6f);
                }
                GUILayout.EndVertical();
            }

            // ---- the controls
            if (scrollTo >= 0f && repaint) { scroll.y = scrollTo; scrollTo = -1f; }
            scroll = GUILayout.BeginScrollView(scroll);
            anyVisible = false;
            if (repaint) nextSections = new List<string>();
            if (advanced) DrawControls(); else { DrawSimple(); anyVisible = true; }
            if (!anyVisible) GUILayout.Label(search.Length > 0 ? "Nothing matches \"" + search + "\"." : "Nothing here.");
            GUILayout.Space(20);
            GUILayout.EndScrollView();
            GUILayout.EndHorizontal();
            if (!advanced) DrawHelpLine();
            if (repaint) { List<string> t = shownSections; shownSections = nextSections; nextSections = t; }

            // ---- resize: a plain box in the corner
            Rect grip = new Rect(windowRectStatic.width - 18, windowRectStatic.height - 18, 16, 16);
            GUI.Box(grip, "");
            if (ev.type == EventType.MouseDown && grip.Contains(ev.mousePosition)) { resizing = true; ev.Use(); }
            else if (resizing && ev.type == EventType.MouseDrag)
            {
                windowRectStatic.width = Mathf.Clamp(windowRectStatic.width + ev.delta.x, 480f, Screen.width - 20f);
                windowRectStatic.height = Mathf.Clamp(windowRectStatic.height + ev.delta.y, 360f, Screen.height - 20f);
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp) resizing = false;

            if (!resizing) GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }

        // ------------------------------------------------------------------------------------------------------------
        //  THE SIMPLE VIEW: what a player switches, in plain words; hovering a control explains it in the line at the
        //  bottom of the window. Everything here is also in the advanced view; nothing here is a different setting.
        // ------------------------------------------------------------------------------------------------------------
        private static GUIStyle helpStyle;
        private static int changedCache;
        private static float changedStamp;
        private static readonly string[] EngineChoices = { "Solid boosters", "All engines" };

        private static void Head(string text)
        {
            GUILayout.Space(12);
            GUILayout.Label("<b>" + text + "</b>");
        }

        private static bool STog(bool value, string label, string help)
        {
            return GUILayout.Toggle(value, new GUIContent(" " + label, help));
        }

        private static int SChoice(string label, int value, string[] choices, string help)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(label, help), GUILayout.Width(170));
            var items = new GUIContent[choices.Length];
            for (int i = 0; i < choices.Length; i++) items[i] = new GUIContent(choices[i], help);
            int r = GUILayout.SelectionGrid(value, items, items.Length);
            GUILayout.EndHorizontal();
            return r;
        }

        private static float SSlider(string label, float value, float min, float max, string shown, string help)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent(label, help), GUILayout.Width(170));
            float r = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Space(8);
            GUILayout.Label(shown, GUILayout.Width(70));
            GUILayout.EndHorizontal();
            return r;
        }

        private void DrawSimple()
        {
            GUILayout.Space(6);
            bool newState = STog(ModSettings.Enabled, "Mod enabled", "The master switch. Off: no smoke and no effects.");
            if (newState != ModSettings.Enabled)
            {
                ModSettings.Enabled = newState;
                if (newState) AssetLoader.EnsureLoaded();
                if (button != null) button.SetTexture(newState ? iconOn : iconOff);
            }
            GUI.enabled = ModSettings.Enabled;

            Head("Performance");
            SmokeTuning.QualityPreset = SChoice("Quality", SmokeTuning.QualityPreset, SmokeQuality.PresetNames, "Lower is faster, higher looks smoother.");
            SmokeTuning.AutoQuality = STog(SmokeTuning.AutoQuality, "Lower it automatically when the game slows down", "Steps the quality down while frames take too long, and back up when there is room.");

            Head("Smoke trail");
            SmokeTuning.NewTrail = STog(SmokeTuning.NewTrail, "Leave a smoke trail", "The smoke column behind the rocket, lit by the sun and the sky.");
            GUI.enabled = ModSettings.Enabled && SmokeTuning.NewTrail;
            SmokeTuning.TrailOnlySolid = SChoice("Which engines smoke", SmokeTuning.TrailOnlySolid ? 0 : 1, EngineChoices, "All engines: liquid engines get trails too, different for kerolox, hydrolox and methalox.") == 0;
            SmokeTuning.NewTrailDensityK = SSlider("Thickness", SmokeTuning.NewTrailDensityK, 1f, 30f, SmokeTuning.NewTrailDensityK.ToString("F1"), "How dense the smoke is.");
            SmokeTuning.NewTrailMaxRadius = SSlider("Width", SmokeTuning.NewTrailMaxRadius, 20f, 200f, SmokeTuning.NewTrailMaxRadius.ToString("F0") + " m", "How wide old smoke grows.");
            SmokeTuning.NewTrailLife = SSlider("Stays for", SmokeTuning.NewTrailLife, 30f, 900f, (SmokeTuning.NewTrailLife / 60f).ToString("F1") + " min", "How long the smoke stays in the sky.");
            float end = SmokeTuning.NewTrailEndAltitude;
            SmokeTuning.NewTrailEndAltitude = SSlider("Up to altitude", end, 0f, 100f, end < 0.5f ? "no limit" : end.ToString("F0") + " km", "No smoke above this height. All the way left: no limit.");
            SmokeTuning.NewTrailGlow = SSlider("Glow at the nozzle", SmokeTuning.NewTrailGlow, 0f, 4f, SmokeTuning.NewTrailGlow.ToString("F2"), "How brightly the flame lights the smoke next to the nozzle. Does not change the light on the ground.");
            SmokeTuning.NewTrailRoot = STog(SmokeTuning.NewTrailRoot, "Smoke grows out of the flame", "The exhaust leaves along the nozzle and curls into the path of a turning rocket.");
            SmokeTuning.NewTrailShadow = STog(SmokeTuning.NewTrailShadow, "Shadow on the ground", "The trail casts a shadow on the ground and the buildings.");
            SmokeTuning.HideStockSmoke = STog(SmokeTuning.HideStockSmoke, "Hide the engines' own particle smoke", "Many engines bring their own smoke, which would hang between the flame and the trail.");
            GUI.enabled = ModSettings.Enabled;

            Head("Engine effects");
            SmokeTuning.HeatHaze = STog(SmokeTuning.HeatHaze, "Heat haze", "The air behind the nozzle shimmers.");
            SmokeTuning.EngineLights = STog(SmokeTuning.EngineLights, "Flames light up the surroundings", "The pad, the ground and the rocket are lit in the colour of the flame. Follows \"Which engines smoke\".");
            SmokeTuning.PhysicalPlumes = STog(SmokeTuning.PhysicalPlumes, "Physical flames (experimental)", "Flames with shock diamonds computed from the engine; replaces the Waterfall flame while drawn.");
            GUI.enabled = true;

            GUILayout.Space(14);
            GUILayout.BeginHorizontal();
            if (Time.unscaledTime >= changedStamp) { changedCache = SmokeTuningConfig.ChangedCount(); changedStamp = Time.unscaledTime + 0.5f; }
            int changed = changedCache;
            GUILayout.Label(changed == 0 ? "All settings at their defaults." : changed + " setting(s) changed (saved when you close the window).");
            GUILayout.FlexibleSpace();
            if (changed > 0 && GUILayout.Button("Reset to defaults")) SmokeTuningConfig.ResetToDefaults();
            GUILayout.EndHorizontal();
        }

        // outside the scroll view, so the explanation of the hovered control is always on screen
        private static void DrawHelpLine()
        {
            if (helpStyle == null) helpStyle = new GUIStyle(GUI.skin.box) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            GUILayout.Box(string.IsNullOrEmpty(GUI.tooltip) ? "Hover over a setting to see what it does." : GUI.tooltip,
                helpStyle, GUILayout.Height(42), GUILayout.ExpandWidth(true));
            GUILayout.Space(14);      // clear of the resize corner
        }

        private void DrawControls()
        {
            // ======================================================================= General
            Sec(0, "Smoke");
            bool newState = Tog(ModSettings.Enabled, " Enable smoke");
            if (newState != ModSettings.Enabled)
            {
                ModSettings.Enabled = newState;
                if (newState) AssetLoader.EnsureLoaded();
                if (button != null) button.SetTexture(newState ? iconOn : iconOff);
            }
            SmokeTuning.AirlessBodyPlume = Tog(SmokeTuning.AirlessBodyPlume, " Emit on airless bodies");

            Sec(0, "Quality");
            if (Vis("Quality preset"))
                SmokeTuning.QualityPreset = GUILayout.SelectionGrid(SmokeTuning.QualityPreset, SmokeQuality.PresetNames, SmokeQuality.PresetNames.Length);
            SmokeTuning.AutoQuality = Tog(SmokeTuning.AutoQuality, " Auto (adapt to frame rate)");
            SmokeTuning.TemporalUpscale = Tog(SmokeTuning.TemporalUpscale, " Temporal upscaling (below full res)");
            if (SmokeTuning.AutoQuality && SmokeQuality.AutoStep > 0 && Vis("Auto quality status"))
                GUILayout.Label(string.Format("   lowered {0} step(s) at {1:F1} ms", SmokeQuality.AutoStep, SmokeQuality.FrameMs));
            SmokeTuning.TargetFrameMs = Slider("Target frame (ms)", SmokeTuning.TargetFrameMs, 10f, 50f);
            SmokeTuning.TemporalFeedback = Slider("Temporal feedback", SmokeTuning.TemporalFeedback, 0.5f, 0.97f);
            if (Btn("  Smoothest look (low grain: smooth density, little jitter, long temporal average)"))
            {
                SmokeTuning.GrainStrength = 0.15f; SmokeTuning.GrainScale = 0.35f; SmokeTuning.FineDetail = 0.2f;
                SmokeTuning.LightJitter = 0.15f; SmokeTuning.TemporalFeedback = 0.95f;
            }

            Sec(0, "Config & debug");
            SmokeTuning.DebugLogging = Tog(SmokeTuning.DebugLogging, " Verbose log");
            SmokeTuning.DebugBox = Tog(SmokeTuning.DebugBox, " Debug: show march box (purple) / ran-out rays (red)");
            SmokeTuning.TrailSpatialIndex = Tog(SmokeTuning.TrailSpatialIndex, " Trail spatial index");
            SmokeTuning.TrailLightRayCulling = Tog(SmokeTuning.TrailLightRayCulling, " Trail light-ray culling");
            SmokeTuning.TrailDepthSlices = Tog(SmokeTuning.TrailDepthSlices, " Trail depth slices (skip empty space)");
            SmokeTuning.TrailCostDebug = Tog(SmokeTuning.TrailCostDebug, " Trail cost view (R steps, G candidates, B noise evaluations)");
            SmokeTuning.ShadowCastDebug = Slider("Cast shadow debug", SmokeTuning.ShadowCastDebug, 0f, 5f);
            if (Btn("Print values to log")) PrintValues();
            if (Btn("Save settings now (they are also saved when the window closes)")) SmokeTuningConfig.Save();
            if (Btn("Reset ALL to defaults (deletes tuning.cfg)")) SmokeTuningConfig.ResetToDefaults();

            // ======================================================================= Trail
            Sec(8, "Trail");
            SmokeTuning.NewTrail = Tog(SmokeTuning.NewTrail, " Volumetric trail");
            SmokeTuning.HideStockSmoke = Tog(SmokeTuning.HideStockSmoke, " Hide the engines' own particle smoke while the trail is on");
            Sec(8, "Look of the trail");
            {
                SmokeTuning.NewTrailMaxRadius = Slider("  end radius (m)", SmokeTuning.NewTrailMaxRadius, 10f, 300f);
                SmokeTuning.NewTrailGrowTau = Slider("  growth time (s)", SmokeTuning.NewTrailGrowTau, 2f, 200f);
                SmokeTuning.NewTrailLife = Slider("  life (s)", SmokeTuning.NewTrailLife, 20f, 1200f);
                SmokeTuning.TrailOnlySolid = Tog(SmokeTuning.TrailOnlySolid, " Trail only from solid boosters (off: fuel-specific trails)");
                SmokeTuning.NewTrailEndAltitude = Slider("  trail ends at altitude (km, 0 = no limit)", SmokeTuning.NewTrailEndAltitude, 0f, 100f);
                SmokeTuning.NewTrailFadeLength = Slider("  thins out over (km below that)", SmokeTuning.NewTrailFadeLength, 1f, 50f);
                if (Vis("trail by engine type"))
                {
                    GUILayout.Label("  Trail by engine type (1 = like a solid motor, 0 = no trail at all)");
                    SmokeTuning.TrailDensSolid = Slider("    solid: smoke", SmokeTuning.TrailDensSolid, 0f, 1.5f);
                    SmokeTuning.TrailSizeSolid = Slider("    solid: width", SmokeTuning.TrailSizeSolid, 0.2f, 1.5f);
                    SmokeTuning.TrailDensKerolox = Slider("    kerosene / RP-1: smoke", SmokeTuning.TrailDensKerolox, 0f, 1.5f);
                    SmokeTuning.TrailSizeKerolox = Slider("    kerosene / RP-1: width", SmokeTuning.TrailSizeKerolox, 0.2f, 1.5f);
                    SmokeTuning.TrailDensHydrolox = Slider("    hydrogen: smoke (steam only)", SmokeTuning.TrailDensHydrolox, 0f, 1.5f);
                    SmokeTuning.TrailSizeHydrolox = Slider("    hydrogen: width", SmokeTuning.TrailSizeHydrolox, 0.2f, 1.5f);
                    SmokeTuning.TrailDensMethalox = Slider("    methane: smoke", SmokeTuning.TrailDensMethalox, 0f, 1.5f);
                    SmokeTuning.TrailSizeMethalox = Slider("    methane: width", SmokeTuning.TrailSizeMethalox, 0.2f, 1.5f);
                    SmokeTuning.TrailDensHypergolic = Slider("    hypergolic / monopropellant: smoke", SmokeTuning.TrailDensHypergolic, 0f, 1.5f);
                    SmokeTuning.TrailSizeHypergolic = Slider("    hypergolic / monopropellant: width", SmokeTuning.TrailSizeHypergolic, 0.2f, 1.5f);
                    SmokeTuning.TrailDensNuclear = Slider("    nuclear: smoke", SmokeTuning.TrailDensNuclear, 0f, 1.5f);
                    SmokeTuning.TrailSizeNuclear = Slider("    nuclear: width", SmokeTuning.TrailSizeNuclear, 0.2f, 1.5f);
                }
                SmokeTuning.NewTrailSoftDensity = Tog(SmokeTuning.NewTrailSoftDensity, "  soft density law (off = classic: the column of smoke is the extinction, firm edge)");
                SmokeTuning.NewTrailDensityK = Slider("  column of smoke (density x radius)", SmokeTuning.NewTrailDensityK, 1f, 30f);
                SmokeTuning.NewTrailErosion = Slider("  erosion depth", SmokeTuning.NewTrailErosion, 0.2f, 1f);
                SmokeTuning.NewTrailSharpness = Slider("  edge sharpness", SmokeTuning.NewTrailSharpness, 0f, 0.98f);
                SmokeTuning.NewTrailLightSoft = Slider("  soft shadows inside (edge sharpness of the light; 0 = same as the edge)", SmokeTuning.NewTrailLightSoft, 0f, 0.9f);
                SmokeTuning.NewTrailFill = Slider("  solid core (the noise only shapes the surface; 0 = off)", SmokeTuning.NewTrailFill, 0f, 0.9f);
                SmokeTuning.NewTrailNoiseFreq = Slider("  lobe frequency (1/m at 80 m)", SmokeTuning.NewTrailNoiseFreq, 0.002f, 0.05f);
                SmokeTuning.NewTrailShadowExt = Slider("  self-shadow depth", SmokeTuning.NewTrailShadowExt, 0.05f, 2f);
                SmokeTuning.NewTrailLightReach = Slider("  light march length (radii)", SmokeTuning.NewTrailLightReach, 0.3f, 3f);
                SmokeTuning.NewTrailSkyOcc = Slider("  dark undersides (sky light blocked above)", SmokeTuning.NewTrailSkyOcc, 0f, 1f);
                SmokeTuning.NewTrailEngineLight = Slider("  light of the engine flame", SmokeTuning.NewTrailEngineLight, 0f, 5f);
                SmokeTuning.NewTrailLod = Slider("  level of detail of the rendering far away (0 = off, 1 = default, more = coarser)", SmokeTuning.NewTrailLod, 0f, 4f);
                SmokeTuning.NewTrailNoiseMip = Slider("  noise filtered to the step of the ray (0 = off, 0.25 = default; more = softer)", SmokeTuning.NewTrailNoiseMip, 0f, 2f);
                SmokeTuning.NewTrailMergeNozzles = Tog(SmokeTuning.NewTrailMergeNozzles, "  merge close nozzles into one column (off = every nozzle its own trail)");
                if (Vis("trail geometry dump") && GUILayout.Button("    Dump the trail geometry + screenshot to PluginData (Ctrl+Shift+T; press while the bug is visible)")) TrailDump.Request();
                if (Vis("reload shaders bundle") && GUILayout.Button("    Reload the shaders from the bundle file (Ctrl+Shift+B; for development)")) AssetLoader.ReloadShaders();
                if (Vis("reload dll plugin") && GUILayout.Button("    Reload the DLL from PluginData/HotReload (Ctrl+Shift+N; needs HotReloadKSP; for development)")) HotReloadSupport.Request();
                SmokeTuning.NewTrailJetPush = Slider("  push of the jet on the fresh smoke (1 = jet law, 0 = off)", SmokeTuning.NewTrailJetPush, 0f, 2f);
                SmokeTuning.NewTrailRise = Slider("  heat lifts the smoke (m/s)", SmokeTuning.NewTrailRise, 0f, 3f);
                SmokeTuning.NewTrailLively = Slider("  liveliness (swirl of the column)", SmokeTuning.NewTrailLively, 0f, 3f);
                SmokeTuning.NewTrailWobble = Slider("  wobble of the width and meander (0 = straight cone)", SmokeTuning.NewTrailWobble, 0f, 2f);
                SmokeTuning.NewTrailGlow = Slider("  glow of the hot exhaust", SmokeTuning.NewTrailGlow, 0f, 6f);
                SmokeTuning.NewTrailPowder = Tog(SmokeTuning.NewTrailPowder, "  powdery fringe at the edge (off by default)");
                if (SmokeTuning.NewTrailPowder) SmokeTuning.NewTrailDust = Slider("    powdery fringe amount", SmokeTuning.NewTrailDust, 0f, 1.5f);
                SmokeTuning.NewTrailRoot = Tog(SmokeTuning.NewTrailRoot, "  grows out of the flame (root)");
                SmokeTuning.NewTrailTailSeconds = Slider("  faint smoke after SRB burnout: how long (s, 0 = off)", SmokeTuning.NewTrailTailSeconds, 0f, 90f);
                SmokeTuning.NewTrailTailDensity = Slider("  faint smoke after SRB burnout: density (share of the burning trail)", SmokeTuning.NewTrailTailDensity, 0.02f, 0.5f);
                SmokeTuning.NewTrailRootWidth = Slider("  root width at the nozzle (1 = old; lower = does not swell over the bell)", SmokeTuning.NewTrailRootWidth, 0.2f, 1.2f);
                SmokeTuning.NewTrailShadow = Tog(SmokeTuning.NewTrailShadow, "  casts a shadow on the ground (strength: Cast shadow settings)");
                SmokeTuning.NewTrailLightEverySample = Tog(SmokeTuning.NewTrailLightEverySample, "  own light for each sample of see-through smoke (off = reuse: faster, flat plates)");
                SmokeTuning.NewTrailShadowMap = Tog(SmokeTuning.NewTrailShadowMap, "  shadow maps (cascades from the sun; off = a ray to the sun for every pixel)");
                SmokeTuning.NewTrailFarShadow = Slider("  smoke far toward the sun shades the trail (0 = off)", SmokeTuning.NewTrailFarShadow, 0f, 2f);
                SmokeTuning.NewTrailAerial = Tog(SmokeTuning.NewTrailAerial, "  Atmospheric haze on the trail");
                if (Vis("light measurement eve") && GUILayout.Button("    Measure the light (EVE clouds + scene) to PluginData/light_probe (Ctrl+Shift+L; look down at the ground)")) LightProbe.Request();
                SmokeTuning.NewTrailCloudShadow = Tog(SmokeTuning.NewTrailCloudShadow, "  Shadows of EVE's volumetric clouds on the trail");
                if (SmokeTuning.NewTrailCloudShadow) SmokeTuning.NewTrailCloudShadowStrength = Slider("    cloud shadow strength", SmokeTuning.NewTrailCloudShadowStrength, 0f, 2f);
                SmokeTuning.EveCalibOverlay = Tog(SmokeTuning.EveCalibOverlay, "    EVE cloud shadow calibration: red where the trail sees cloud shadow on the ground (camera under the clouds, look down)");
                if (SmokeTuning.EveCalibOverlay || SmokeTuning.NewTrailCloudShadow)
                {
                    int mvo = SmokeTuning.NewTrailEveMapVariant;
                    SmokeTuning.NewTrailEveMapVariant = Mathf.RoundToInt(Slider("    mapping variant (" + mvo + ": swap " + (mvo & 1) + " flip x " + ((mvo >> 1) & 1) + " flip y " + ((mvo >> 2) & 1) + " flip z " + ((mvo >> 3) & 1) + ")", mvo, 0f, 15f));
                    if (Vis("eve light volume dump") && GUILayout.Button("    Dump EVE light volume + screenshot (for the developer; look at the ground under clouds)")) EveCalibOverlay.DumpFrames = 5;
                    if (EveCalibOverlay.DumpStatus.Length > 0) GUILayout.Label("    " + EveCalibOverlay.DumpStatus);
                    if (Vis("eve light volume status")) GUILayout.Label("    EVE light volume: " + (Shader.GetGlobalTexture("directLightVolume") != null ? "found, cloud base " + (Shader.GetGlobalFloat("innerLightVolumeRadius") - (FlightGlobals.currentMainBody != null ? (float)FlightGlobals.currentMainBody.Radius : 0f)).ToString("F0") + " m, top " + (Shader.GetGlobalFloat("outerLightVolumeRadius") - (FlightGlobals.currentMainBody != null ? (float)FlightGlobals.currentMainBody.Radius : 0f)).ToString("F0") + " m" : "NOT found (no volumetric clouds here?)"));
                }
                SmokeTuning.NewTrailPhysicalLight = Tog(SmokeTuning.NewTrailPhysicalLight, "  Physical light (sun scattering + sky light; off = the old palette)");
                if (SmokeTuning.NewTrailPhysicalLight)
                {
                    SmokeTuning.NewTrailSunBright = Slider("    sun brightness", SmokeTuning.NewTrailSunBright, 0.5f, 12f);
                    SmokeTuning.NewTrailSkyBright = Slider("    sky light", SmokeTuning.NewTrailSkyBright, 0f, 3f);
                    SmokeTuning.NewTrailExposure = Slider("    exposure by day (0 = no film curve)", SmokeTuning.NewTrailExposure, 0f, 2f);
                    SmokeTuning.NewTrailGamma = Slider("    shadow lift (gamma)", SmokeTuning.NewTrailGamma, 1f, 2.4f);
                }
                SmokeTuning.NewTrailRoundLobes = Slider("  Round lobes (0 = stringy noise, 1+ = round billows)", SmokeTuning.NewTrailRoundLobes, 0f, 1.5f);
                SmokeTuning.NewTrailDetail = Slider("  small lobes on the big ones (cauliflower)", SmokeTuning.NewTrailDetail, 0f, 0.8f);
                SmokeTuning.NewTrailSilver = Slider("  sun shining through (silver lining)", SmokeTuning.NewTrailSilver, 0f, 12f);
                SmokeTuning.NewTrailTint = Slider("  colour of the light kept (0 = neutral)", SmokeTuning.NewTrailTint, 0f, 1f);
                SmokeTuning.NewTrailBillow = Slider("  big lobes (0..1)", SmokeTuning.NewTrailBillow, 0f, 1.2f);
                SmokeTuning.NewTrailBillowFreq = Slider("  big lobes frequency", SmokeTuning.NewTrailBillowFreq, 0.1f, 1f);
                SmokeTuning.NewTrailLightGain = Slider("  light gain (low = more contrast)", SmokeTuning.NewTrailLightGain, 0.03f, 0.5f);
                SmokeTuning.NewTrailSun = Slider("  sun brightness", SmokeTuning.NewTrailSun, 0.5f, 12f);
                SmokeTuning.NewTrailAmbient = Slider("  sky light", SmokeTuning.NewTrailAmbient, 0f, 2f);
                SmokeTuning.NewTrailDarkEdge = Slider("  dark edge (1 = none)", SmokeTuning.NewTrailDarkEdge, 0.02f, 1f);
            }
            Sec(8, "Shadow on the ground");
            SmokeTuning.ShadowCastStrength = Slider("Cast shadow", SmokeTuning.ShadowCastStrength, 0f, 1f);
            SmokeTuning.ShadowIntoSunMask = Tog(SmokeTuning.ShadowIntoSunMask, "  experimental, deferred rendering: put the shadow in the sun's shadow mask instead (did not show in tests - leave off)");
            if (SmokeTuning.ShadowIntoSunMask) SmokeTuning.ShadowMaskFlip = Tog(SmokeTuning.ShadowMaskFlip, "    flip it upside down (only if the shadow lands mirrored)");
            SmokeTuning.ShadowCastDensity = Slider("Cast shadow density", SmokeTuning.ShadowCastDensity, 0.05f, 2f);
            SmokeTuning.ShadowCastFloor = Slider("Cast shadow floor (sky light)", SmokeTuning.ShadowCastFloor, 0f, 0.9f);
            SmokeTuning.ShadowCastDistance = Slider("Cast reach (m)", SmokeTuning.ShadowCastDistance, 200f, 6000f);
            SmokeTuning.ShadowCastSteps = Slider("Cast steps", SmokeTuning.ShadowCastSteps, 4f, 48f);

            // ======================================================================= Plumes
            Sec(1, "Engines");
            // Takes effect for engine groups formed after the change - existing groups are only rebuilt when the
            // vessel's part count changes, e.g. at staging.
            SmokeTuning.PhysicalJetBend = Tog(SmokeTuning.PhysicalJetBend, " Plume bends by the motion of the gas (curls into the track of a turning rocket)");
            SmokeTuning.LiquidPlumes = Tog(SmokeTuning.LiquidPlumes, " Plumes for liquid engines too");
            SmokeTuning.LiquidSizeScale = Slider("Liquid plume size", SmokeTuning.LiquidSizeScale, 0.05f, 1f);
            SmokeTuning.LiquidDensityScale = Slider("Liquid plume density", SmokeTuning.LiquidDensityScale, 0.02f, 1f);
            SmokeTuning.NozzleFromThrust = Tog(SmokeTuning.NozzleFromThrust, " Liquid nozzle size from thrust (not part width)");
            SmokeTuning.NozzleThrustScale = Slider("  Nozzle size scale", SmokeTuning.NozzleThrustScale, 0.3f, 2.5f);
            SmokeTuning.NozzleSolidScale = Slider("  SRB nozzle scale", SmokeTuning.NozzleSolidScale, 0.3f, 2f);
            SmokeTuning.HydrogenPlumeVisibility = Slider("  H2 visibility (x kerolox)", SmokeTuning.HydrogenPlumeVisibility, 0.02f, 1f);
            SmokeTuning.MethanePlumeVisibility = Slider("  CH4 visibility (x kerolox)", SmokeTuning.MethanePlumeVisibility, 0.02f, 1f);
            SmokeTuning.NozzleScaleEnabled = Tog(SmokeTuning.NozzleScaleEnabled, " Scale plume by engine size (nozzle diameter)");
            SmokeTuning.NozzleReferenceDiameter = Slider("Nozzle ref. diameter (m)", SmokeTuning.NozzleReferenceDiameter, 0.5f, 12f);
            SmokeTuning.NozzleScalePower = Slider("Nozzle scale power", SmokeTuning.NozzleScalePower, 0.3f, 2f);
            SmokeTuning.NozzleScaleMin = Slider("Nozzle scale floor", SmokeTuning.NozzleScaleMin, 0.02f, 0.5f);

            Sec(1, "Waterfall");
            SmokeTuning.WaterfallIntegration = Tog(SmokeTuning.WaterfallIntegration, " Waterfall: smoke starts where the flame ends");
            SmokeTuning.WaterfallHandoff = Slider("  Smoke start (x flame length)", SmokeTuning.WaterfallHandoff, 0f, 1.5f);
            SmokeTuning.WaterfallHazeLength = Slider("  Haze length (x flame length)", SmokeTuning.WaterfallHazeLength, 0.8f, 3f);

            Sec(1, "Solid motor plume");
            SmokeTuning.SrbTurnSmoothing = Slider("Turn smoothing (s)", SmokeTuning.SrbTurnSmoothing, 0.02f, 1.5f);
            SmokeTuning.SrbCrossflowBend = Slider("Crossflow bend", SmokeTuning.SrbCrossflowBend, 0f, 6f);
            SmokeTuning.SpawnInterval = Slider("Puff spawn interval (s)", SmokeTuning.SpawnInterval, 0.005f, 0.2f);
            SmokeTuning.NozzleFactorEase = Slider("Nozzle size easing (s)", SmokeTuning.NozzleFactorEase, 0.2f, 12f);
            SmokeTuning.StartSize = Slider("Start radius at nozzle (m)", SmokeTuning.StartSize, 0.2f, 12f);
            SmokeTuning.SrbJetPhaseTime = Slider("Jet phase (s) - slow start", SmokeTuning.SrbJetPhaseTime, 0.1f, 15f);
            SmokeTuning.SpeedBillowMin = Slider("Full size below speed (m/s)", SmokeTuning.SpeedBillowMin, 0f, 300f);
            SmokeTuning.SpeedThinTrailMax = Slider("Thinnest trail at speed (m/s)", SmokeTuning.SpeedThinTrailMax, 50f, 2500f);
            SmokeTuning.ThinTrailSizeMult = Slider("Size at that speed (x)", SmokeTuning.ThinTrailSizeMult, 0.1f, 2f);
            SmokeTuning.SrbPostLimitGrowth = Slider("Growth past limit", SmokeTuning.SrbPostLimitGrowth, 0f, 1f);

            Sec(1, "Landing cloud");
            SmokeTuning.LandingCloudAltitude = Slider("Trigger altitude (m)", SmokeTuning.LandingCloudAltitude, 20f, 1000f);
            SmokeTuning.LandingCloudSpreadSpeed = Slider("Splash outward speed (m/s)", SmokeTuning.LandingCloudSpreadSpeed, 10f, 250f);

            // ======================================================================= Physics
            Sec(2, "Real physics");
            SmokeTuning.PhysicsMode = Tog(SmokeTuning.PhysicsMode, " Real physics: entrainment, buoyancy, wind, wall jet");
            SmokeTuning.PhysExhaustTemp = Slider("Exhaust temperature (K)", SmokeTuning.PhysExhaustTemp, 800f, 3500f);
            SmokeTuning.PhysRadiusScale = Slider("Puff visual size (x)", SmokeTuning.PhysRadiusScale, 0.2f, 3f);
            SmokeTuning.PhysMaxDilution = Slider("Max jet dilution at release", SmokeTuning.PhysMaxDilution, 2f, 200f);

            Sec(2, "Ground & pad");

            Sec(3, "Puff shape");
            SmokeTuning.MaxPuffSize = Slider("Puff size (m)", SmokeTuning.MaxPuffSize, 4f, 200f);
            SmokeTuning.SpawnOffset = Slider("Spawn offset (m)", SmokeTuning.SpawnOffset, 2f, 150f);
            SmokeTuning.SilhouetteWarpStrength = Slider("Warp (m)", SmokeTuning.SilhouetteWarpStrength, 0f, 40f);
            SmokeTuning.SilhouetteWarpScale = Slider("Lobe size", SmokeTuning.SilhouetteWarpScale, 0.01f, 0.4f);
            SmokeTuning.VortexStrength = Slider("Swirl (m)", SmokeTuning.VortexStrength, 0f, 25f);
            SmokeTuning.VortexScale = Slider("Swirl scale", SmokeTuning.VortexScale, 0.01f, 0.6f);
            SmokeTuning.ColumnWander = Slider("Column wander", SmokeTuning.ColumnWander, 0f, 0.6f);
            SmokeTuning.NoiseAnimation = Slider("Surface churn", SmokeTuning.NoiseAnimation, 0f, 0.5f);
            SmokeTuning.SpineBlend = Slider("Spine blend", SmokeTuning.SpineBlend, 0f, 0.5f);

            Sec(3, "Noise & detail");
            SmokeTuning.GradientNoise = Tog(SmokeTuning.GradientNoise, " Gradient (simplex-like) noise - applies at next start");
            SmokeTuning.SilhouetteNoiseScale = Slider("Noise scale", SmokeTuning.SilhouetteNoiseScale, 0.02f, 0.5f);
            SmokeTuning.AntiTile = Slider("Noise anti-tiling (0 = off)", SmokeTuning.AntiTile, 0f, 1f);
            SmokeTuning.DetailStrength = Slider("Detail", SmokeTuning.DetailStrength, 0f, 1f);
            SmokeTuning.DetailBias = Slider("Detail add-only", SmokeTuning.DetailBias, 0f, 1f);
            SmokeTuning.SizeFreqTracking = Slider("Size-tracked freq", SmokeTuning.SizeFreqTracking, 0f, 1f);
            SmokeTuning.FineDetail = Slider("Fine detail octave", SmokeTuning.FineDetail, 0f, 1f);
            SmokeTuning.GrainStrength = Slider("Grain", SmokeTuning.GrainStrength, 0f, 1f);
            SmokeTuning.GrainScale = Slider("Grain scale", SmokeTuning.GrainScale, 0.3f, 4f);
            SmokeTuning.MacroStrength = Slider("Macro density", SmokeTuning.MacroStrength, 0f, 1f);
            SmokeTuning.MacroNoiseScale = Slider("Macro scale", SmokeTuning.MacroNoiseScale, 0.002f, 0.08f);
            SmokeTuning.LightJitter = Slider("Grain: light jitter", SmokeTuning.LightJitter, 0f, 1f);
            SmokeTuning.MarchJitter = Slider("Grain: march jitter", SmokeTuning.MarchJitter, 0f, 1f);

            Sec(3, "Edges & billows");
            SmokeTuning.EdgeErosionStrength = Slider("Edge erosion", SmokeTuning.EdgeErosionStrength, 0f, 1f);
            SmokeTuning.ErodeMix = Slider("Threshold erosion mix", SmokeTuning.ErodeMix, 0f, 1f);
            SmokeTuning.ErodeDepth = Slider("Erosion depth", SmokeTuning.ErodeDepth, 0.05f, 1f);
            SmokeTuning.ErodeSharp = Slider("Erosion edge sharpness", SmokeTuning.ErodeSharp, 0f, 0.95f);
            SmokeTuning.ErodeBoost = Slider("Erosion profile boost", SmokeTuning.ErodeBoost, 0.8f, 2.5f);
            SmokeTuning.EdgeProtrusion = Slider("Edge protrusion (lobes stand out)", SmokeTuning.EdgeProtrusion, 0f, 1f);
            SmokeTuning.EdgeRoundLobes = Tog(SmokeTuning.EdgeRoundLobes, " Protrusion: round lobes instead of wisps");
            SmokeTuning.EdgeWispStretch = Slider("  Wisp stretch (small = long streaks)", SmokeTuning.EdgeWispStretch, 0.05f, 1f);
            SmokeTuning.EdgeSwirl = Slider("  Wisp swirl (twist)", SmokeTuning.EdgeSwirl, 0f, 4f);
            SmokeTuning.LobeMix = Slider("Sphere lobes mix", SmokeTuning.LobeMix, 0f, 1f);
            SmokeTuning.LobeCell = Slider("Sphere lobe cell (x radius)", SmokeTuning.LobeCell, 0.2f, 2f);
            SmokeTuning.BillowMix = Slider("Billow mix (0 = old detail)", SmokeTuning.BillowMix, 0f, 1f);
            SmokeTuning.BillowCell = Slider("Billow cell (x radius)", SmokeTuning.BillowCell, 0.2f, 3f);
            SmokeTuning.BillowAmp = Slider("Billow amplitude (x radius)", SmokeTuning.BillowAmp, 0.02f, 0.6f);
            SmokeTuning.BillowErode = Slider("Billow erosion (detached clumps)", SmokeTuning.BillowErode, 0f, 1f);
            SmokeTuning.EdgeFeather = Slider("Edge feather", SmokeTuning.EdgeFeather, 1f, 3f);
            SmokeTuning.ThinEdgeSoftness = Slider("Thin edge softness", SmokeTuning.ThinEdgeSoftness, 0.15f, 1f);
            SmokeTuning.ThinDetailFade = Slider("Thin detail fade", SmokeTuning.ThinDetailFade, 0f, 1f);

            // ======================================================================= Lighting
            Sec(4, "Density");
            SmokeTuning.Opacity = Slider("Opacity (transparency)", SmokeTuning.Opacity, 0f, 1f);
            SmokeTuning.Density = Slider("Density", SmokeTuning.Density, 0.02f, 6f);
            SmokeTuning.Absorption = Slider("Absorption", SmokeTuning.Absorption, 0.2f, 4f);

            Sec(4, "Sun & self-shadow");
            SmokeTuning.AmbientFloor = Slider("Ambient floor", SmokeTuning.AmbientFloor, 0f, 1f);
            SmokeTuning.ShadowStrength = Slider("Self-shadow", SmokeTuning.ShadowStrength, 0f, 1f);
            SmokeTuning.ShadowExtinction = Slider("Shadow softness", SmokeTuning.ShadowExtinction, 0.002f, 0.15f);
            SmokeTuning.ShadowDarkness = Slider("Shadow darkness", SmokeTuning.ShadowDarkness, 0f, 1f);
            SmokeTuning.LightReach = Slider("Light reach (m)", SmokeTuning.LightReach, 20f, 400f);
            SmokeTuning.LightSizeScaling = Slider("Light reach grows w/ puff size", SmokeTuning.LightSizeScaling, 0f, 1f);
            SmokeTuning.DetailShadeStrength = Slider("Detail self-shade", SmokeTuning.DetailShadeStrength, 0f, 3f);
            SmokeTuning.NormalShade = Slider("Sun side / shade side (N.L)", SmokeTuning.NormalShade, 0f, 1.5f);
            SmokeTuning.FacingShade = Slider("Facing shade (normal diffuse)", SmokeTuning.FacingShade, 0f, 1f);
            SmokeTuning.SunlitBrightness = Slider("Lit brightness", SmokeTuning.SunlitBrightness, 0.5f, 1f);
            SmokeTuning.NightAmbient = Slider("Night ambient", SmokeTuning.NightAmbient, 0f, 1f);
            SmokeTuning.TerminatorSoftness = Slider("Terminator (m)", SmokeTuning.TerminatorSoftness, 100f, 20000f);

            Sec(4, "Scattering");
            SmokeTuning.UseMiePhase = Tog(SmokeTuning.UseMiePhase, " Mie phase (HG+Draine) - replaces the g sliders below");
            SmokeTuning.MieParticleDiameter = Slider("Mie particle size (um)", SmokeTuning.MieParticleDiameter, 3f, 50f);
            SmokeTuning.MieFloor = Slider("Mie multi-scatter floor", SmokeTuning.MieFloor, 0f, 1f);
            SmokeTuning.ForwardScatterG = Slider("Fwd scatter (g)", SmokeTuning.ForwardScatterG, 0f, 0.99f);
            SmokeTuning.ScatterIntensity = Slider("Scatter int.", SmokeTuning.ScatterIntensity, 0f, 5f);
            SmokeTuning.MultiScatterG = Slider("Multi-scat g", SmokeTuning.MultiScatterG, 0f, 0.6f);
            SmokeTuning.MultiScatterIntensity = Slider("Multi-scat int.", SmokeTuning.MultiScatterIntensity, 0f, 10f);
            SmokeTuning.MSMix = Slider("Multi-scatter mix", SmokeTuning.MSMix, 0f, 1f);
            SmokeTuning.PowderStrength = Slider("Powder", SmokeTuning.PowderStrength, 0f, 3f);
            SmokeTuning.DarkEdge = Slider("Dark edge minimum", SmokeTuning.DarkEdge, 0f, 1f);
            SmokeTuning.PhaseMax = Slider("Sun hotspot limit (0 = off)", SmokeTuning.PhaseMax, 0f, 3f);

            Sec(4, "Sky & ambient");
            SmokeTuning.ProfileAO = Tog(SmokeTuning.ProfileAO, " Profile ambient occlusion (cheaper)");
            SmokeTuning.SkyOcclusionStrength = Slider("Sky occlusion", SmokeTuning.SkyOcclusionStrength, 0f, 1f);
            SmokeTuning.SkyOcclusionDistance = Slider("Sky occl. dist (m)", SmokeTuning.SkyOcclusionDistance, 10f, 150f);
            SmokeTuning.SkyTintStrength = Slider("Sky tint str.", SmokeTuning.SkyTintStrength, 0f, 1f);
            SmokeTuning.SceneAmbientBlend = Slider("Scene ambient", SmokeTuning.SceneAmbientBlend, 0f, 1f);
            SmokeTuning.AnalyticAmbient = Slider("Analytic sky ambient", SmokeTuning.AnalyticAmbient, 0f, 1f);
            SmokeTuning.SkyTint = Slider("Sky tint", SmokeTuning.SkyTint, 0f, 1f);
            SmokeTuning.GroundTint = Slider("Ground tint", SmokeTuning.GroundTint, 0f, 1f);
            SmokeTuning.Washout = Slider("Washout", SmokeTuning.Washout, 0f, 1f);
            SmokeTuning.WashoutDesaturate = Slider("Washout desat", SmokeTuning.WashoutDesaturate, 0f, 1f);

            // ======================================================================= Effects
            Sec(5, "Physical plumes");
            SmokeTuning.PhysicalPlumes = Tog(SmokeTuning.PhysicalPlumes, " Physical plumes: shock diamonds, core and afterburning from the engine's own numbers");
            SmokeTuning.PlumeFromWaterfall = Tog(SmokeTuning.PlumeFromWaterfall, "  Take the size and the colours from the Waterfall flame of the engine (its config)");
            SmokeTuning.PlumeHideWaterfall = Tog(SmokeTuning.PlumeHideWaterfall, "  Switch off Waterfall's flame while the physical plume is drawn");
            SmokeTuning.PlumeExposure = Slider("  Brightness (exposure)", SmokeTuning.PlumeExposure, 0.2f, 5f);
            SmokeTuning.PlumeStreak = Slider("  Long streak at altitude (a long exposure: smooth, narrow, hundreds of metres; 0 = off)", SmokeTuning.PlumeStreak, 0f, 1f);
            SmokeTuning.PlumeScale = Slider("  Length (x)", SmokeTuning.PlumeScale, 0.3f, 3f);
            SmokeTuning.PlumeWidthScale = Slider("  Width (x)", SmokeTuning.PlumeWidthScale, 0.3f, 3f);
            SmokeTuning.PlumeSootScale = Slider("  Soot (x: darkness of the plume)", SmokeTuning.PlumeSootScale, 0f, 2f);
            SmokeTuning.PlumeSteps = Mathf.RoundToInt(Slider("  Quality (ray steps)", SmokeTuning.PlumeSteps, 32f, 192f));
            SmokeTuning.PlumeMaxEngines = Mathf.RoundToInt(Slider("  Nozzles drawn (nearest first)", SmokeTuning.PlumeMaxEngines, 1f, 40f));
            SmokeTuning.PlumeDeflect = Tog(SmokeTuning.PlumeDeflect, "  Flame turned by the pad: the plume is deflected by the surface it hits (needs the GPU pad cloud for the geometry)");
            SmokeTuning.PlumeDeflectSpread = Slider("  Turned flame thickening (x)", SmokeTuning.PlumeDeflectSpread, 0.3f, 3f);

            Sec(5, "Heat haze");
            SmokeTuning.HeatHaze = Tog(SmokeTuning.HeatHaze, " Heat haze over the nozzle (refraction)");
            SmokeTuning.HeatHazeStrength = Slider("  Haze strength", SmokeTuning.HeatHazeStrength, 0f, 1f);
            SmokeTuning.HeatHazeAmount = Slider("  Haze displacement", SmokeTuning.HeatHazeAmount, 0f, 1f);
            SmokeTuning.HeatHazeMaxShift = Slider("  Haze max shift (screen fraction)", SmokeTuning.HeatHazeMaxShift, 0.001f, 0.03f);
            SmokeTuning.HeatHazeLengthDiameters = Slider("  Haze length (nozzle diameters)", SmokeTuning.HeatHazeLengthDiameters, 3f, 40f);
            SmokeTuning.HeatHazeScale = Slider("  Haze noise size (m)", SmokeTuning.HeatHazeScale, 0.3f, 8f);
            SmokeTuning.HeatHazeSpeed = Slider("  Haze stream speed (m/s)", SmokeTuning.HeatHazeSpeed, 0f, 120f);

            Sec(5, "Over the clouds");
            SmokeTuning.SmokeLast = Tog(SmokeTuning.SmokeLast, " Draw the smoke last (after all clouds, before the image effects): EVE's volumetric clouds cover smoke that lies in front of them - try this if the trail has holes at some camera angles");
            SmokeTuning.SmokeBeforeClouds = Tog(SmokeTuning.SmokeBeforeClouds, " TEST: draw the smoke before the transparent queue, so cloud layers (EVE / Scatterer) are drawn OVER it instead of the smoke lying over them");

            Sec(5, "Aerial perspective");
            SmokeTuning.AerialStrength = Slider("Aerial perspective (distant haze)", SmokeTuning.AerialStrength, 0f, 1f);
            SmokeTuning.ScattererSunTint = Tog(SmokeTuning.ScattererSunTint, " Light the smoke with the colour of the sun from Scatterer (orange at sunset)");
            SmokeTuning.ScattererTintStrength = Slider("  Strength of that tint", SmokeTuning.ScattererTintStrength, 0f, 1f);
            SmokeTuning.AerialDistance = Slider("  Haze distance (m, sea level)", SmokeTuning.AerialDistance, 2000f, 60000f);

            Sec(5, "Engine flame light");
            SmokeTuning.EngineLights = Tog(SmokeTuning.EngineLights, " Real scene light from engine flames (pad, ground, rocket)");
            SmokeTuning.EngineLightIntensity = Slider("  Scene light intensity", SmokeTuning.EngineLightIntensity, 0f, 6f);
            SmokeTuning.EngineLightRange = Slider("  Scene light range (x)", SmokeTuning.EngineLightRange, 0.3f, 3f);

            Sec(5, "Rim & edge glow");
            SmokeTuning.RimLight = Slider("Rim light (bright edge)", SmokeTuning.RimLight, 0f, 3f);
            SmokeTuning.EdgeGlow = Slider("Edge glow (silver lining)", SmokeTuning.EdgeGlow, 0f, 1f);

            // ======================================================================= Extras
            Sec(7, "Altitude bloom (jellyfish)");

            Sec(7, "Retro umbrella");
        }
    }
}
