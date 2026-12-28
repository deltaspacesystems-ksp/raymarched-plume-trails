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
            SettingsView.EnabledChanged = OnEnabledChanged;
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            if (ApplicationLauncher.Ready) AddButton();      // started later than the toolbar (a reloaded DLL): the event will not come again
        }

        // "Enable smoke" was flipped (here or in the advanced view): load the assets if they were not, and the launcher icon follows
        private void OnEnabledChanged(bool on)
        {
            if (on) AssetLoader.EnsureLoaded();
            if (button != null) button.SetTexture(on ? iconOn : iconOff);
        }

        private void OnDestroy()
        {
            Close();      // leaving the flight with the window open keeps the changes
            if (SettingsView.EnabledChanged == (System.Action<bool>)OnEnabledChanged) SettingsView.EnabledChanged = null;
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
                Debug.LogWarning("[PlumeTrails] Icons/logo.png not found, the toolbar button has a plain icon. Reinstall the mod to get it back.");
                return null;
            }

            Texture2D full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!full.LoadImage(File.ReadAllBytes(path)))
            {
                Debug.LogWarning("[PlumeTrails] Icons/logo.png could not be read, the toolbar button has a plain icon.");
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
        //  Window: Unity's default IMGUI skin (not KSP's). Three icons in the title bar (minimise to the bar, maximise / restore, close). Under it the Simple /
        //  Advanced switch (in Advanced also the search box and the tab bar); in Advanced the sections of the tab on the left as buttons that scroll to them
        //  (the controls themselves: SettingsView); the controls in a scroll view; the explanation of the control under the pointer in a line at the bottom;
        //  a corner box to resize.
        // ------------------------------------------------------------------------------------------------------------
        private static readonly string[] ModeNames = { "Simple", "Advanced" };
        // the window opens in the SIMPLE view (the switches a player wants); every slider is behind "Advanced"
        private static bool advanced;
        private static Rect windowRectStatic = new Rect(120, 80, 600, 640);
        private static bool resizing;
        private static bool minimized, maximized;
        private static Rect restoreRect;          // size and place from before the window was maximised
        private const float TitleBar = 22f, MinimizedWidth = 300f, IconButton = 18f;
        private static string WindowTitle { get { return ModSettings.DisplayName + " " + ModSettings.Version; } }
        private const float LeftW = 150f;
        private float scrollTo = -1f;             // a section button was clicked: scroll there on the next layout

        // the main values, to the log (the developer tab)
        internal static void PrintValues()
        {
            Debug.Log(string.Format(
                    "[PlumeTrails] tuning: Detail={0:F2} Erosion={1:F2} " +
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

        private void Update()
        {
            SmokeTuningConfig.EnforceLocks();      // a setting a config pack locked snaps back whatever the window just did to it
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
            if (minimized)
            {
                // only a title bar: a window of its own with a fixed rect (the layout cannot hold a window without content to its size); the big one keeps its size
                Rect bar = GUI.Window(834622, new Rect(windowRectStatic.x, windowRectStatic.y, MinimizedWidth, TitleBar + 4f), DrawMinimized, WindowTitle);
                windowRectStatic.x = bar.x; windowRectStatic.y = bar.y;
            }
            else
            {
                windowRectStatic = GUILayout.Window(834621, windowRectStatic, DrawWindow, WindowTitle,
                    GUILayout.Width(windowRectStatic.width), GUILayout.Height(windowRectStatic.height));
            }
            GUI.skin = keepSkin;
        }

        private static void SetTab(int i)
        {
            if (SettingsView.Tab == i && SettingsView.Search.Length == 0) return;
            SettingsView.Tab = i; SettingsView.Search = ""; scrollStatic = Vector2.zero;
        }
        private static Vector2 scrollStatic;

        private void ToggleMaximize()
        {
            minimized = false;
            if (maximized) { windowRectStatic = restoreRect; maximized = false; return; }
            restoreRect = windowRectStatic;
            windowRectStatic = new Rect(10f, 10f, Screen.width - 20f, Screen.height - 20f);
            maximized = true;
        }

        // the three icons at the right end of the title bar: drawn at fixed places over it (they come before DragWindow, so a click on them is theirs)
        private static bool IconButtonAt(Rect r, Texture2D icon, string tip)
        {
            bool clicked = GUI.Button(r, new GUIContent("", tip));
            GUI.DrawTexture(new Rect(Mathf.Round(r.center.x - icon.width * 0.5f), Mathf.Round(r.center.y - icon.height * 0.5f), icon.width, icon.height), icon);      // at its own size: no scaling
            return clicked;
        }

        private void DrawTitleButtons(float width)
        {
            WindowIcons.Ensure();
            float x = width - 3f * (IconButton + 3f) - 3f;
            if (IconButtonAt(new Rect(x, 2f, IconButton, IconButton), minimized ? WindowIcons.Restore : WindowIcons.Minimize, minimized ? "Show the window again" : "Minimise to the title bar")) minimized = !minimized;
            x += IconButton + 3f;
            if (IconButtonAt(new Rect(x, 2f, IconButton, IconButton), maximized ? WindowIcons.Restore : WindowIcons.Maximize, maximized ? "Back to the normal size" : "Fill the screen")) ToggleMaximize();
            x += IconButton + 3f;
            if (IconButtonAt(new Rect(x, 2f, IconButton, IconButton), WindowIcons.Close, "Close (the changed settings are saved)"))
            {
                Close();
                if (button != null) button.SetFalse(false);
            }
        }

        private void DrawMinimized(int id)
        {
            DrawTitleButtons(MinimizedWidth);
            GUI.DragWindow(new Rect(0, 0, 10000, TitleBar));
        }

        private void DrawWindow(int id)
        {
            Event ev = Event.current;
            DrawTitleButtons(windowRectStatic.width);
            DrawBody(ev);
            if (!resizing) GUI.DragWindow(new Rect(0, 0, 10000, TitleBar));
        }

        private void DrawBody(Event ev)
        {
            bool repaint = ev.type == EventType.Repaint;
            // ---- top row: the mode, the search (advanced)
            GUILayout.BeginHorizontal();
            int mode = GUILayout.Toolbar(advanced ? 1 : 0, ModeNames, GUILayout.Width(180));
            if ((mode == 1) != advanced)
            {
                advanced = mode == 1; SettingsView.Search = ""; scrollStatic = Vector2.zero;
                if (!maximized) windowRectStatic.width = advanced ? Mathf.Max(windowRectStatic.width, 860f) : 600f;
            }
            GUILayout.FlexibleSpace();
            if (advanced)
            {
                GUILayout.Label("Search", GUILayout.ExpandWidth(false));
                string ns = GUILayout.TextField(SettingsView.Search, GUILayout.Width(170));
                if (ns != SettingsView.Search) { SettingsView.Search = ns; scrollStatic = Vector2.zero; }
            }
            GUILayout.EndHorizontal();

            // ---- advanced: the tab bar
            if (advanced)
            {
                int cur = SettingsView.Search.Length > 0 ? -1 : SettingsView.Tab;
                int sel = GUILayout.Toolbar(cur, SettingsView.TabNames);
                if (sel != cur && sel >= 0) SetTab(sel);
            }

            GUILayout.BeginHorizontal();
            // ---- advanced: the sections of this tab (or of the matches)
            if (advanced)
            {
                GUILayout.BeginVertical(GUILayout.Width(LeftW));
                for (int i = 0; i < SettingsView.ShownSections.Count; i++)
                {
                    float y;
                    if (GUILayout.Button(SettingsView.ShownSections[i]) && SettingsView.SectionY(SettingsView.ShownSections[i], out y)) scrollTo = Mathf.Max(0f, y - 6f);
                }
                GUILayout.EndVertical();
            }

            // ---- the controls
            if (scrollTo >= 0f && repaint) { scrollStatic.y = scrollTo; scrollTo = -1f; }
            scrollStatic = GUILayout.BeginScrollView(scrollStatic);
            SettingsView.BeginFrame(repaint);
            if (advanced) SettingsView.Draw(); else { DrawSimple(); SettingsView.AnyVisible = true; }
            if (!SettingsView.AnyVisible) GUILayout.Label(SettingsView.Search.Length > 0 ? "Nothing matches \"" + SettingsView.Search + "\"." : "Nothing here.");
            GUILayout.Space(20);
            GUILayout.EndScrollView();
            GUILayout.EndHorizontal();
            if (advanced) DrawAdvancedFooter();
            DrawHelpLine();
            SettingsView.EndFrame(repaint);

            // ---- resize: a plain box in the corner
            Rect grip = new Rect(windowRectStatic.width - 18, windowRectStatic.height - 18, 16, 16);
            GUI.Box(grip, "");
            if (ev.type == EventType.MouseDown && grip.Contains(ev.mousePosition)) { resizing = true; ev.Use(); }
            else if (resizing && ev.type == EventType.MouseDrag)
            {
                windowRectStatic.width = Mathf.Clamp(windowRectStatic.width + ev.delta.x, 480f, Screen.width - 20f);
                windowRectStatic.height = Mathf.Clamp(windowRectStatic.height + ev.delta.y, 360f, Screen.height - 20f);
                maximized = false;
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp) resizing = false;
        }

        // how many values are not at their defaults (the ones the player changed are in yellow), and the way back
        private static void DrawAdvancedFooter()
        {
            if (Time.unscaledTime >= changedStamp) { changedCache = SmokeTuningConfig.ChangedCount(); changedStamp = Time.unscaledTime + 0.5f; }
            GUILayout.BeginHorizontal();
            GUILayout.Label(changedCache == 0 ? "All settings at their defaults." : changedCache + " setting(s) changed (in yellow; saved when you close the window).");
            GUILayout.FlexibleSpace();
            if (changedCache > 0 && GUILayout.Button("Reset all to defaults", GUILayout.ExpandWidth(false))) SmokeTuningConfig.ResetToDefaults();
            GUILayout.EndHorizontal();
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
                OnEnabledChanged(newState);
            }
            GUI.enabled = ModSettings.Enabled;

            Head("Performance");
            SmokeTuning.QualityPreset = SChoice("Quality", SmokeTuning.QualityPreset, SmokeQuality.PresetNames, "Lower is faster, higher looks smoother.");
            SmokeTuning.AutoQuality = STog(SmokeTuning.AutoQuality, "Lower it automatically when the game slows down", "Steps the quality down while frames take too long, and back up when there is room.");

            Head("Smoke trail");
            SmokeTuning.NewTrail = STog(SmokeTuning.NewTrail, "Leave a smoke trail", "The smoke column behind the rocket, lit by the sun and the sky.");
            GUI.enabled = ModSettings.Enabled && SmokeTuning.NewTrail;
            SmokeTuning.TrailOnlySolid = SChoice("Which engines smoke", SmokeTuning.TrailOnlySolid ? 0 : 1, EngineChoices, "All engines: liquid engines get trails too, different for kerolox, hydrolox and methalox.") == 0;
            SmokeTuning.NewTrailDensityK = SSlider("Thickness", SmokeTuning.NewTrailDensityK, 1f, 100f, SmokeTuning.NewTrailDensityK.ToString("F1"), "How dense the smoke is.");
            SmokeTuning.NewTrailMaxRadius = SSlider("Width", SmokeTuning.NewTrailMaxRadius, 10f, 600f, SmokeTuning.NewTrailMaxRadius.ToString("F0") + " m", "How wide old smoke grows.");
            SmokeTuning.NewTrailLife = SSlider("Stays for", SmokeTuning.NewTrailLife, 30f, 900f, (SmokeTuning.NewTrailLife / 60f).ToString("F1") + " min", "How long the smoke stays in the sky.");
            SmokeTuning.NewTrailWind = SSlider("Wind", SmokeTuning.NewTrailWind, 0f, 8f, SmokeTuning.NewTrailWind < 0.05f ? "off" : SmokeTuning.NewTrailWind.ToString("F1") + " m/s", "Winds at different heights bend old smoke into zig-zags.");
            float end = SmokeTuning.NewTrailEndAltitude;
            SmokeTuning.NewTrailEndAltitude = SSlider("Up to altitude", end, 0f, 100f, end < 0.5f ? "no limit" : end.ToString("F0") + " km", "No smoke above this height. All the way left: no limit.");
            SmokeTuning.NewTrailGlow = SSlider("Glow at the nozzle", SmokeTuning.NewTrailGlow, 0f, 4f, SmokeTuning.NewTrailGlow.ToString("F2"), "How brightly the flame lights the smoke next to the nozzle.");
            SmokeTuning.NewTrailRoot = STog(SmokeTuning.NewTrailRoot, "Smoke grows out of the flame", "The exhaust leaves along the nozzle and curls into the path of a turning rocket.");
            SmokeTuning.NewTrailShadow = STog(SmokeTuning.NewTrailShadow, "Shadow on the ground", "The trail casts a shadow on the ground and the buildings.");
            SmokeTuning.HideStockSmoke = STog(SmokeTuning.HideStockSmoke, "Hide the engines' own smoke", "Stock, SmokeScreen and Waterfall smoke is not drawn, on any engine.");
            bool cloudsHide = SmokeTuning.EveCloudOcclusion > 0.5f;
            if (STog(cloudsHide, "Clouds hide smoke behind them", "With EVE's raymarched clouds: smoke that is behind a cloud is covered by it, instead of lying over the cloud.") != cloudsHide)
                SmokeTuning.EveCloudOcclusion = cloudsHide ? 0f : 1f;      // only when clicked: the advanced view has the values in between
            GUI.enabled = ModSettings.Enabled;

            Head("Engine effects");
            SmokeTuning.HeatHaze = STog(SmokeTuning.HeatHaze, "Heat haze", "The air behind the nozzle shimmers.");
            SmokeTuning.RealFlame = SChoice("Real flames", SmokeTuning.RealFlame, SettingsView.RealFlameNames, "A raymarched flame for the whole engine cluster in place of the Waterfall flame. Each engine also has a switch in its right-click menu.");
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
    }
}
