using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE ADVANCED SETTINGS: every setting a player can change, grouped by what it does, each with a plain-words explanation (shown in the help line at the bottom of
    // the window while the pointer is over it).
    //
    //   - a control is named by its SmokeTuning field; value, default, "changed" and "locked by a config pack" all come from there (SmokeTuningConfig),
    //   - a changed value is marked (yellow label) and has its own "reset", a locked one is greyed out,
    //   - the sections of the current tab are listed on the left of the window, the search looks through labels, explanations, sections and tabs,
    //   - what only a developer needs (debug views, dumps, reloading) is in the last tab.
    // Names in the Slider / Tog / Choice calls are checked against SmokeTuning by Tools/config_check.ps1 (and at run time: an unknown name is logged once and skipped).
    internal static class SettingsView
    {
        public static readonly string[] TabNames = { "Trail", "Engine types", "Engines", "Sky & light", "Effects", "Cool things", "Quality", "Developer" };
        private const int Trail = 0, Kinds = 1, Engines = 2, Sky = 3, Effects = 4, Cool = 5, Quality = 6, Developer = 7;

        public static int Tab;
        public static string Search = "";
        public static bool AnyVisible;
        // called when "Enable smoke" was flipped here (the launcher icon follows it)
        public static Action<bool> EnabledChanged;

        // ---- section bookkeeping: rebuilt every repaint, the left column of the window reads the previous one
        public static List<string> ShownSections = new List<string>();
        private static List<string> nextSections = new List<string>();
        private static readonly Dictionary<string, float> sectionY = new Dictionary<string, float>();
        private static int curTab;
        private static string curSec = "";
        private static bool secDrawn;
        private static int kind;                                  // the engine type shown on the "Engine types" tab
        private static readonly HashSet<string> unknown = new HashSet<string>();
        private static GUIStyle smallButton;

        public static bool SectionY(string name, out float y) { return sectionY.TryGetValue(name, out y); }

        public static void BeginFrame(bool repaint)
        {
            AnyVisible = false;
            if (repaint) nextSections = new List<string>();
        }

        public static void EndFrame(bool repaint)
        {
            if (!repaint) return;
            List<string> t = ShownSections; ShownSections = nextSections; nextSections = t;
        }

        private static void Sec(int tabIndex, string name) { curTab = tabIndex; curSec = name; secDrawn = false; }

        // does the control show now (its tab is open, or it matches the search)? The first one of a section draws the section's heading
        private static bool Vis(string text)
        {
            bool searching = Search.Length > 0;
            if (searching)
            {
                if (text.IndexOf(Search, StringComparison.OrdinalIgnoreCase) < 0
                    && curSec.IndexOf(Search, StringComparison.OrdinalIgnoreCase) < 0
                    && TabNames[curTab].IndexOf(Search, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            else if (curTab != Tab) return false;

            AnyVisible = true;
            if (!secDrawn)
            {
                secDrawn = true;
                GUILayout.Space(10);
                GUILayout.Label("<b>" + curSec + "</b>" + (searching ? "  (" + TabNames[curTab] + ")" : ""));
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    sectionY[curSec] = GUILayoutUtility.GetLastRect().y;
                    if (!nextSections.Contains(curSec)) nextSections.Add(curSec);
                }
            }
            return true;
        }

        // ------------------------------------------------------------------------------------------------------------
        //  Controls
        // ------------------------------------------------------------------------------------------------------------
        private static FieldInfo Field(string name)
        {
            FieldInfo f = SmokeTuningConfig.Field(name);
            if (f == null && unknown.Add(name)) Debug.LogWarning("[PlumeTrails] settings window: no setting named '" + name + "'");
            return f;
        }

        // the explanation, the default and (if so) why it cannot be changed: what the help line shows
        private static GUIContent Caption(string label, string help, string name, bool changed, bool locked)
        {
            string tip = help + "   (default: " + SmokeTuningConfig.DefaultText(name) + ")";
            if (locked) tip += "   Locked by a config pack: it cannot be changed here.";
            return new GUIContent(changed ? "<color=#ffd060>" + label + "</color>" : label, tip);
        }

        private static void ResetButton(string name, bool changed)
        {
            if (smallButton == null) smallButton = new GUIStyle(GUI.skin.button) { fontSize = 10, padding = new RectOffset(2, 2, 1, 1) };
            if (changed)
            {
                if (GUILayout.Button(new GUIContent("reset", "Back to the default (" + SmokeTuningConfig.DefaultText(name) + ")."), smallButton, GUILayout.Width(42))) SmokeTuningConfig.ResetOne(name);
            }
            else GUILayout.Space(46);
        }

        private static string Shown(float v, float min, float max, bool isInt, string unit)
        {
            float range = max - min;
            string f = isInt ? "F0" : range >= 50f ? "F0" : range >= 5f ? "F1" : range >= 0.5f ? "F2" : "F3";
            return v.ToString(f) + unit;
        }

        // a float or int setting as a slider; `sub` indents a control that only matters when the one above it is on
        private static void Slider(string name, string label, string help, float min, float max, string unit = "", bool sub = false)
        {
            if (!Vis(label + " " + help)) return;
            FieldInfo f = Field(name);
            if (f == null) return;
            bool isInt = f.FieldType == typeof(int);
            float value = isInt ? (int)f.GetValue(null) : (float)f.GetValue(null);
            bool locked = SmokeTuningConfig.IsLocked(name), changed = SmokeTuningConfig.IsChanged(name);
            bool was = GUI.enabled;
            if (locked) GUI.enabled = false;
            GUILayout.BeginHorizontal();
            if (sub) GUILayout.Space(18);
            GUILayout.Label(Caption(label, help, name, changed, locked), GUILayout.Width(sub ? 262 : 280));
            float r = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(Shown(value, min, max, isInt, unit), GUILayout.Width(72));
            ResetButton(name, changed);
            GUILayout.EndHorizontal();
            GUI.enabled = was;
            if (r != value) f.SetValue(null, isInt ? (object)Mathf.RoundToInt(r) : r);
        }

        private static bool Tog(string name, string label, string help, bool sub = false)
        {
            if (!Vis(label + " " + help)) return false;
            FieldInfo f = Field(name);
            if (f == null) return false;
            bool value = (bool)f.GetValue(null);
            bool locked = SmokeTuningConfig.IsLocked(name), changed = SmokeTuningConfig.IsChanged(name);
            bool was = GUI.enabled;
            if (locked) GUI.enabled = false;
            GUILayout.BeginHorizontal();
            if (sub) GUILayout.Space(18);
            bool r = GUILayout.Toggle(value, Caption(" " + label, help, name, changed, locked));
            GUILayout.FlexibleSpace();
            ResetButton(name, changed);
            GUILayout.EndHorizontal();
            GUI.enabled = was;
            if (r != value) f.SetValue(null, r);
            return r != value;
        }

        // an int setting that is one of a few named choices
        private static void Choice(string name, string label, string help, string[] choices)
        {
            if (!Vis(label + " " + help)) return;
            FieldInfo f = Field(name);
            if (f == null) return;
            int value = (int)f.GetValue(null);
            bool locked = SmokeTuningConfig.IsLocked(name), changed = SmokeTuningConfig.IsChanged(name);
            bool was = GUI.enabled;
            if (locked) GUI.enabled = false;
            GUILayout.BeginHorizontal();
            GUILayout.Label(Caption(label, help, name, changed, locked), GUILayout.Width(120));
            var items = new GUIContent[choices.Length];
            for (int i = 0; i < choices.Length; i++) items[i] = new GUIContent(choices[i], help);
            int r = GUILayout.SelectionGrid(value, items, items.Length);
            ResetButton(name, changed);
            GUILayout.EndHorizontal();
            GUI.enabled = was;
            if (r != value) f.SetValue(null, r);
        }

        private static bool Btn(string label, string help)
        {
            if (!Vis(label + " " + help)) return false;
            return GUILayout.Button(new GUIContent(label, help));
        }

        private static void Note(string text)
        {
            if (!Vis(text)) return;
            GUILayout.Label("<color=#e0b050>" + text + "</color>");
        }

        // ------------------------------------------------------------------------------------------------------------
        //  The tabs
        // ------------------------------------------------------------------------------------------------------------
        public static void Draw()
        {
            DrawTrail();
            DrawKinds();
            DrawEngines();
            DrawSky();
            DrawEffects();
            DrawQuality();
            DrawDeveloper();
        }

        private static void DrawTrail()
        {
            Sec(Trail, "Size & life");
            Slider("NewTrailMaxRadius", "Widest it gets", "How wide old smoke grows, over two minutes.", 10f, 600f, " m");
            Slider("NewTrailGrowTau", "Time to widen", "How fast the smoke widens: about the time it takes to grow most of the way to its full width.", 2f, 200f, " s");
            Slider("NewTrailLife", "Stays for", "How long the smoke hangs in the sky before it has gone. Each engine type can shorten or lengthen this (Engine types).", 20f, 1200f, " s");
            Slider("NewTrailEndAltitude", "No smoke above", "The trail stops at this altitude. 0 = no limit.", 0f, 100f, " km");
            Slider("NewTrailFadeLength", "Thins out over", "The smoke fades out gradually over this many km below that altitude.", 1f, 50f, " km");
            Slider("NewTrailDensityK", "Thickness", "How dense the smoke is (the density times the radius of the column).", 1f, 100f);
            Tog("NewTrailSoftDensity", "Soft, see-through edges", "On: the smoke thins out softly towards the edge. Off: the classic column with a firm edge.");
            Tog("NewTrailMergeNozzles", "Merge close nozzles into one column", "Off: every nozzle leaves a trail of its own.");

            Sec(Trail, "Shape");
            Slider("NewTrailErosion", "Erosion depth", "How deeply the noise eats into the edge: low = a smooth column, high = a ragged one.", 0.2f, 1f);
            Slider("NewTrailSharpness", "Edge sharpness", "How crisp the outline of the smoke is.", 0f, 0.98f);
            Slider("NewTrailFill", "Solid core", "How much of the inside is solid, so that the noise only shapes the surface. 0 = off.", 0f, 0.9f);
            Slider("NewTrailRoundLobes", "Round lobes", "0 = stringy wisps, 1 and more = round billows.", 0f, 1.5f);
            Slider("NewTrailBillow", "Big lobes", "How strongly the big billows stand out.", 0f, 3f);
            Slider("NewTrailBillowFreq", "Big lobes: how many", "How many big billows there are along the trail.", 0.1f, 1f);
            Slider("NewTrailDetail", "Small lobes on the big ones", "Cauliflower: small billows on the big ones.", 0f, 0.8f);
            Slider("NewTrailNoiseFreq", "Lobe size", "The frequency of the lobes (per metre at 80 m): lower = bigger lobes.", 0.002f, 0.05f);
            Slider("NewTrailWobble", "Wobble", "How much the width and the course of the column wander. 0 = a straight cone.", 0f, 2f);
            Slider("NewTrailLively", "Liveliness", "How much the column keeps swirling while it ages.", 0f, 3f);

            Sec(Trail, "Motion");
            Slider("NewTrailJetPush", "Throw of the jet", "How far the exhaust carries the fresh smoke before it slows down. 1 = as the physics says, 0 = off.", 0f, 2f);
            Slider("NewTrailWind", "Wind", "Winds at different heights bend old smoke into zig-zags. 0 = no wind.", 0f, 8f, " m/s");
            Slider("NewTrailWeather", "Weather layers", "From 1 km up to the tropopause, moist and cold layers make the trail thicker and long-lived, dry ones thin and short-lived. They change from day to day; only on worlds with oceans. 0 = off.", 0f, 1f);
            Slider("NewTrailRise", "Heat lift", "How fast the heat lifts the smoke.", 0f, 3f, " m/s");
            Slider("NewTrailTailSeconds", "After a booster burns out: for", "A faint trail of smoke after a solid booster burns out. 0 = none.", 0f, 90f, " s");
            Slider("NewTrailTailDensity", "After a booster burns out: how thick", "Its thickness, as a share of the burning trail.", 0.02f, 0.5f, "", true);

            Sec(Trail, "At the nozzle");
            Tog("NewTrailRoot", "Smoke grows out of the flame", "The exhaust leaves along the nozzle and curls into the path of a turning rocket.");
            Slider("NewTrailRootWidth", "Width at the nozzle", "1 = as before; lower = the smoke does not swell over the bell of the nozzle.", 0.2f, 1.2f);
            Slider("NewTrailGlow", "Glow of the hot exhaust", "How brightly the flame lights the smoke next to the nozzle.", 0f, 6f);
            Tog("PadSmoke", "Smoke from the launch pad", "All engines: smoke or steam comes out of the flame trench of the pad, or runs out over the ground where there is none.");
            Tog("GroundDust", "Dust and spray", "Engines close to the bare ground blow dust off it, in the colour of the ground, and wheels and touchdowns raise it; at sea it is white spray and a splash. The same dust of KerbalFX is not drawn meanwhile.");
            Tog("HideStockSmoke", "Hide the engines' own smoke", "Stock, SmokeScreen and Waterfall smoke is not drawn on any engine, also on those that leave no trail of ours.");
            Tog("WaterfallFireball", "Keep Waterfall's orange fireball", "The long orange cloud behind solid boosters, part of Waterfall's flame. Off: it is not drawn.", true);
            Slider("NewTrailEngineLight", "Light of the flame on the smoke", "How strongly the flame lights the smoke around it.", 0f, 5f);

            Sec(Trail, "Light inside the smoke");
            Tog("NewTrailPhysicalLight", "Physical light", "The smoke is lit by the scattered sun and the sky. Off: the old fixed palette.");
            if (SmokeTuning.NewTrailPhysicalLight)
            {
                Slider("NewTrailSunBright", "Sun brightness", "How bright the sunlit side is.", 0.5f, 12f, "", true);
                Slider("NewTrailSkyBright", "Sky light", "How much light the sky adds in the shade.", 0f, 6f, "", true);
                Slider("NewTrailExposure", "Exposure by day", "A film curve that keeps bright smoke from burning out. 0 = none.", 0f, 2f, "", true);
                Slider("NewTrailGamma", "Shadow lift", "Lifts the dark side of the smoke (gamma).", 1f, 2.4f, "", true);
            }
            else
            {
                Slider("NewTrailSun", "Sun brightness", "How bright the sunlit side is.", 0.5f, 12f);
                Slider("NewTrailAmbient", "Sky light", "How much light the sky adds in the shade.", 0f, 2f);
                Slider("NewTrailSkyOcc", "Dark undersides", "How dark the underside is where the smoke above blocks the sky.", 0f, 1f);
                Slider("NewTrailLightGain", "Contrast of the light", "Low = more contrast between light and shade.", 0.03f, 0.5f);
                Slider("NewTrailSilver", "Sun shining through", "A bright rim where the sun shines through thin smoke (silver lining).", 0f, 12f);
            }
            Slider("NewTrailShadowExt", "Self-shadow depth", "How deep into the smoke the shadow of its own thickness reaches.", 0.05f, 2f);
            Slider("NewTrailLightReach", "Light march length", "How far (in radii of the smoke) the light is followed through it. Longer = more accurate, slower.", 0.3f, 3f);
            Slider("NewTrailLightSoft", "Soft shadows inside", "Softness of the shadows inside the smoke. 0 = as crisp as the edge.", 0f, 0.9f);
            Slider("NewTrailTint", "Colour of the light kept", "How much of the colour of the light (sunset orange) the smoke keeps. 0 = neutral.", 0f, 1f);
            Slider("NewTrailDarkEdge", "Dark edge", "How dark the very edge of the smoke is. 1 = not at all.", 0.02f, 1f);
            Slider("NewTrailFarShadow", "Shade from far smoke", "Smoke far towards the sun shades the trail. 0 = off.", 0f, 2f);

            Sec(Trail, "Shadow on the ground");
            Tog("NewTrailShadow", "The trail casts a shadow", "A shadow on the ground and the buildings.");
            Slider("ShadowCastStrength", "Darkness", "How dark the shadow is.", 0f, 1f);
            Slider("ShadowCastDensity", "Density", "How strongly the thickness of the smoke darkens the shadow.", 0.05f, 2f);
            Slider("ShadowCastFloor", "Light left in the shadow", "How much sky light is left inside the shadow.", 0f, 0.9f);
            Slider("ShadowCastDistance", "Reach", "How far from the camera the shadow is drawn.", 200f, 6000f, " m");
            Slider("ShadowCastSteps", "Steps", "More steps = a smoother shadow, slower. Used only where there is no shadow map.", 4f, 48f);
        }

        // the engine types: one card for the engine type that is picked above it
        private static readonly string[] KindNames = { "Solid", "Kerolox", "Hydrolox", "Methalox", "Hypergolic", "Nuclear" };
        private static readonly string[] KindLong = { "solid boosters", "kerosene / RP-1", "hydrogen", "methane", "hypergolic / monopropellant", "nuclear" };

        private static void DrawKinds()
        {
            Sec(Kinds, "Which engines smoke");
            Tog("TrailOnlySolid", "Only solid boosters", "On: only solid boosters leave a trail. Off: every engine does, by its fuel (set below).");
            Sec(Kinds, "One engine type at a time");
            if (Vis("engine type fuel kerolox hydrolox methalox hypergolic nuclear solid"))
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Engine type", GUILayout.Width(120));
                kind = GUILayout.SelectionGrid(kind, KindNames, KindNames.Length);
                GUILayout.EndHorizontal();
            }
            string k = KindNames[kind], what = KindLong[kind];
            Slider("TrailDens" + k, "Smoke (" + what + ")", "How much smoke this kind leaves, relative to a solid motor. 0 = no trail at all.", 0f, 1.5f);
            Slider("TrailSize" + k, "Width at the nozzle (" + what + ")", "How wide the trail starts, relative to a solid motor.", 0.2f, 1.5f);
            Slider("TrailLife" + k, "Stays for (" + what + ")", "How long it stays, relative to a solid motor (hydrogen steam is gone quickly).", 0.05f, 2f);
            Slider("TrailSpread" + k, "Widens to (" + what + ")", "How wide it finally grows, relative to a solid motor.", 0.2f, 1.5f);
            Slider("TrailSoot" + k, "Soot (" + what + ")", "How dark the fresh smoke is (sooty exhaust); it clears with age. 0 = clean white.", 0f, 1f);

            Sec(Kinds, "Soot");
            Slider("TrailSootTime", "Soot clears after", "The time in which the soot falls to a third of its first value.", 2f, 120f, " s");
            Slider("TrailSootDarkness", "Darkness of full soot", "How dark the smoke gets where it is full of soot.", 0f, 1f);

            Sec(Kinds, "Waterfall");
            Tog("WaterfallIntegration", "Smoke continues from the Waterfall flame", "With the Waterfall mod: the flame's real length and width are read, and the smoke takes over where the flame ends.");
            Slider("WaterfallHandoff", "Smoke starts at (x flame length)", "How far along the flame the smoke starts.", 0f, 1.5f, "", true);
            Slider("WaterfallHandoffWidth", "Smoke starts as wide as (x flame)", "The smoke is released at least this share of the flame's width wide: high up the flame is a wide bell. 0 = the nozzle's size.", 0f, 1.2f, "", true);
            Slider("WaterfallHazeLength", "Heat haze length (x flame length)", "How far along the flame the heat haze reaches.", 0.8f, 3f, "", true);
        }

        private static void DrawEngines()
        {
            Sec(Engines, "Where it smokes");
            if (Tog("ModEnabled", "Enable smoke", "The master switch: off = no smoke and no effects.") && EnabledChanged != null) EnabledChanged(SmokeTuning.ModEnabled);
            Tog("AirlessBodyPlume", "Also on bodies without air", "Emit smoke on airless bodies too.");

            Sec(Engines, "Liquid engines");
            Tog("LiquidPlumes", "Plumes for liquid engines too", "Liquid engines get a plume as well as the solid boosters.");
            Slider("LiquidSizeScale", "Plume size", "The size of the plume of a liquid engine, relative to a solid motor.", 0.05f, 1f);
            Slider("LiquidDensityScale", "Plume density", "The density of that plume.", 0.02f, 1f);
            Tog("NozzleFromThrust", "Nozzle size from thrust", "The nozzle size comes from the thrust (fits real engines) instead of from the width of the part.");
            Slider("NozzleThrustScale", "Nozzle size scale", "Scales the nozzle size found from the thrust.", 0.3f, 2.5f, "", true);
            Slider("NozzleSolidScale", "Solid nozzle scale", "The same for solid motors, whose nozzles are a bit smaller.", 0.3f, 2f, "", true);
            Slider("HydrogenPlumeVisibility", "Hydrogen visibility", "How visible a hydrogen flame is, relative to kerosene.", 0.02f, 1f, "", true);
            Slider("MethanePlumeVisibility", "Methane visibility", "How visible a methane flame is, relative to kerosene.", 0.02f, 1f, "", true);
            Tog("NozzleScaleEnabled", "Scale the plume by the size of the engine", "A bigger nozzle gives a bigger plume.");
            Slider("NozzleReferenceDiameter", "Reference nozzle", "The nozzle diameter that gets a plume of normal size.", 0.5f, 12f, " m", true);
            Slider("NozzleScalePower", "How strongly size counts", "1 = in proportion to the nozzle, lower = flatter.", 0.3f, 2f, "", true);
            Slider("NozzleScaleMin", "Smallest plume", "The plume never gets smaller than this share of the normal one.", 0.02f, 0.5f, "", true);

            Sec(Engines, "Solid motors");
            Slider("SrbTurnSmoothing", "Turn smoothing", "How slowly the smoke follows when the rocket turns (longer = smoother).", 0.02f, 1.5f, " s");
            Slider("SrbCrossflowBend", "Bend in a crosswind", "How much the plume bends in the airflow across it.", 0f, 6f);
            Slider("StartSize", "Radius at the nozzle", "The size the smoke starts with.", 0.2f, 12f, " m");
            Slider("NozzleFactorEase", "Nozzle size easing", "How slowly the size follows when an engine starts or stops.", 0.2f, 12f, " s");
            Slider("SpawnInterval", "Puff spawn interval", "Time between the puffs of the old smoke.", 0.005f, 0.2f, " s");
            Slider("SpeedBillowMin", "Full size below speed", "Below this speed the smoke has its full size.", 0f, 300f, " m/s");
            Slider("SpeedThinTrailMax", "Thinnest at speed", "At this speed the trail is at its thinnest.", 50f, 2500f, " m/s");
            Slider("ThinTrailSizeMult", "Size at that speed", "The size of the trail at that speed, relative to normal.", 0.1f, 2f);


            Sec(Engines, "Physical jet");
            Tog("PhysicsMode", "Physical jet", "The jet is computed: entrainment of the air, buoyancy, wind and the wall jet on the ground.");
            Slider("PhysExhaustTemp", "Exhaust temperature", "The temperature of the exhaust, for the buoyancy.", 800f, 3500f, " K", true);
            Slider("PhysRadiusScale", "Size of the puffs", "Scales the size the physics gives the smoke.", 0.2f, 3f, "", true);
            Slider("PhysMaxDilution", "Largest dilution", "How much the exhaust may be diluted by air and still count as smoke.", 2f, 200f, "", true);
            Tog("PhysicalJetBend", "Plume bends with the motion of the gas", "The plume curls into the track of a turning rocket.");
        }

        private static void DrawSky()
        {
            Sec(Sky, "Clouds");
            Slider("EveCloudOcclusion", "Clouds hide smoke behind them", "With EVE's raymarched clouds: smoke that is behind a cloud is covered by it. 0 = the smoke is always drawn over the clouds.", 0f, 1f);
            Slider("EveCloudBase", "Bottom of those clouds", "Smoke below this is never covered by a cloud seen from the ground.", 0f, 15f, " km", true);
            Slider("EveCloudTop", "Top of those clouds", "Smoke above this is fully covered by the clouds between it and a camera below them.", 0.5f, 20f, " km", true);
            Tog("NewTrailCloudShadow", "Shadows of EVE's clouds on the smoke", "The smoke inside and under EVE's clouds is darkened by their shadow.");
            if (SmokeTuning.NewTrailCloudShadow) Slider("NewTrailCloudShadowStrength", "Cloud shadow strength", "How dark the shadow of the clouds is on the smoke.", 0f, 2f, "", true);
            Tog("SmokeLast", "Draw the smoke last", "On: the smoke is drawn after every cloud layer, so a cloud far behind it cannot cut holes in the trail.");
            Tog("SmokeBeforeClouds", "Test: draw the smoke before the cloud layers", "Cloud layers (EVE, Scatterer) are then drawn over the smoke instead of the smoke lying over them.");
            if (Vis("eve light volume status clouds found"))
            {
                float radius = FlightGlobals.currentMainBody != null ? (float)FlightGlobals.currentMainBody.Radius : 0f;
                bool found = Shader.GetGlobalTexture("directLightVolume") != null;
                GUILayout.Label(found
                    ? "EVE clouds found: base " + (Shader.GetGlobalFloat("innerLightVolumeRadius") - radius).ToString("F0") + " m, top " + (Shader.GetGlobalFloat("outerLightVolumeRadius") - radius).ToString("F0") + " m."
                    : "EVE clouds NOT found (no volumetric clouds here?).");
            }

            Sec(Sky, "Atmosphere");
            Tog("NewTrailAerial", "Atmospheric haze on the trail", "Distant smoke fades into the haze of the air.");
            Slider("AerialStrength", "Haze strength", "How strongly distant smoke is veiled.", 0f, 1f, "", true);
            Slider("AerialDistance", "Haze distance", "The distance over which the haze takes over at sea level.", 2000f, 60000f, " m", true);
            Tog("ScattererSunTint", "Colour of the sun from Scatterer", "The smoke is lit in the colour of the sun that Scatterer computes (orange at sunset).");
            Slider("ScattererTintStrength", "Strength of that tint", "How much of that colour the smoke takes.", 0f, 1f, "", true);
        }

        public static readonly string[] RealFlameNames = { "Off", "Listed engines", "All kerosene engines" };

        private static void DrawEffects()
        {
            Sec(Cool, "Real flames");
            Choice("RealFlame", "Real flames", "A flame of glowing soot for the whole engine cluster, that swells and fades as the air thins. Replaces the Waterfall flame. Listed = the engines set up for it in Engines/real_flames.cfg.", RealFlameNames);
            Slider("RealFlameBrightness", "Brightness", "How bright the flame is.", 0.2f, 3f, " x", true);
            Slider("RealFlameLength", "Length", "Scales the length of the flame.", 0.4f, 2.5f, " x", true);

            Sec(Cool, "Physical plumes");
            Tog("PhysicalPlumes", "Physical flames (experimental)", "Flames with shock diamonds, a core and afterburning, computed from the engine's own numbers. Replaces the Waterfall flame while drawn.");
            Tog("PlumeFromWaterfall", "Size and colours from Waterfall", "Takes the size and the colours from the Waterfall flame of the engine.", true);
            Tog("PlumeHideWaterfall", "Switch off Waterfall's flame", "While the physical flame is drawn, Waterfall's flame is hidden.", true);
            Slider("PlumeExposure", "Brightness", "How bright the flame is.", 0.2f, 5f, "", true);
            Slider("PlumeStreak", "Long streak at altitude", "A long exposure: smooth and narrow, hundreds of metres. 0 = off.", 0f, 1f, "", true);
            Slider("PlumeScale", "Length", "Scales the length of the flame.", 0.3f, 3f, " x", true);
            Slider("PlumeWidthScale", "Width", "Scales the width of the flame.", 0.3f, 3f, " x", true);
            Slider("PlumeSootScale", "Soot", "How dark the flame is.", 0f, 2f, " x", true);
            Slider("PlumeSteps", "Quality", "More ray steps = a smoother flame, slower.", 32f, 192f, "", true);
            Slider("PlumeMaxEngines", "Flames drawn", "At most this many nozzles get a flame (the nearest first).", 1f, 40f, "", true);
            Tog("PlumeDeflect", "Flame turned by the pad", "The flame is deflected by the surface it hits.", true);
            Slider("PlumeDeflectSpread", "Turned flame thickening", "How much the deflected flame thickens.", 0.3f, 3f, " x", true);

            Sec(Effects, "Cold propellant");
            Tog("CryoFrost", "Rime on cold tanks", "White rime on Starship's tanks, as high as the oxygen and the methane stand. It grows on the ground and falls off in flight.");
            Tog("CryoVapour", "Cold vapour", "White vapour out of the vents, down the tanks and under the engines while the fuelled rocket stands on the ground.");

            Sec(Cool, "Reentry");
            Tog("ReentryPlasma", "Glowing air at reentry", "A bow shock in front of the vessel and a long swirling wake behind it, from a small simulation of the flow. With Firefly installed only the wake is drawn.");
            Slider("ReentryBrightness", "Reentry brightness", "How bright the glowing air is.", 0.1f, 3f, " x", true);

            Sec(Cool, "Engine mist");
            Tog("AltitudeMist", "Mist of liquid engines at altitude", "In thin air and in vacuum a liquid engine blooms into a wide, thin mist behind its flame. Solid boosters have none.");
            Slider("AltitudeMistAmount", "Mist density", "How thick that mist is.", 0f, 3f, "", true);
            Slider("AltitudeMistBrightness", "Mist brightness", "How brightly the sun, the planet and the flame light it.", 0f, 3f, " x", true);
            Slider("AltitudeMistWidth", "Mist width", "How wide the mist opens.", 0.2f, 4f, " x", true);
            Slider("AltitudeMistVacuumWidth", "Mist width in vacuum", "How much wider or narrower it opens where there is next to no air.", 0.3f, 4f, " x", true);
            Slider("AltitudeMistLength", "Mist length", "How far behind the engine it is drawn.", 0.3f, 3f, " x", true);
            Slider("AltitudeMistFrom", "Mist from altitude", "No mist below this.", 0f, 60f, " km", true);
            Slider("AltitudeMistCeiling", "Mist up to altitude", "No mist above this. Above the atmosphere it is the bloom in vacuum.", 10f, 1000f, " km", true);
            Tog("AltitudeMistWallManual", "Set the mist wall by hand", "Off: how hollow the mist is follows the engine, its cluster, the pressure, the altitude and the air.");
            if (SmokeTuning.AltitudeMistWallManual)
                Slider("AltitudeMistWall", "Mist wall thickness", "1 = evenly filled. Lower: thinner inside, with a denser and thinner skin.", 0.08f, 1f, "", true);

            Sec(Effects, "Heat haze");
            Tog("HeatHaze", "Heat haze over the nozzle", "The air behind the nozzle shimmers (refraction).");
            Slider("HeatHazeStrength", "Strength", "How strong the shimmer is.", 0f, 1f, "", true);
            Slider("HeatHazeAmount", "Displacement", "How far the picture is shifted.", 0f, 1f, "", true);
            Slider("HeatHazeMaxShift", "Largest shift", "The largest shift, as a part of the screen.", 0.001f, 0.03f, "", true);
            Slider("HeatHazeLengthDiameters", "Length", "How far behind the nozzle it reaches, in nozzle diameters.", 3f, 40f, "", true);
            Slider("HeatHazeScale", "Size of the ripples", "The size of the shimmer.", 0.3f, 8f, " m", true);
            Slider("HeatHazeSpeed", "Speed of the stream", "How fast the ripples stream away.", 0f, 120f, " m/s", true);

        }

        private static void DrawQuality()
        {
            Sec(Quality, "Quality");
            Choice("QualityPreset", "Preset", "Lower is faster, higher looks smoother. It sets the resolution of the smoke, the number of steps and the size of the shadow maps.", SmokeQuality.PresetNames);
            Tog("AutoQuality", "Lower it automatically when the game slows down", "Steps the quality down while frames take too long, and back up when there is room.");
            if (SmokeTuning.AutoQuality && SmokeQuality.AutoStep > 0 && Vis("auto quality status lowered"))
                GUILayout.Label(string.Format("   lowered {0} step(s) at {1:F1} ms", SmokeQuality.AutoStep, SmokeQuality.FrameMs));
            Slider("TargetFrameMs", "Target frame", "The frame time the automatic quality aims for.", 10f, 50f, " ms", true);
            Tog("TemporalUpscale", "Temporal upscaling", "Below full resolution the smoke is accumulated over several frames, which brings the detail back.");
            Slider("TemporalFeedback", "Temporal feedback", "How much of the previous frames is kept: higher = smoother but slower to react.", 0.5f, 0.97f, "", true);

            Sec(Quality, "Cost of the picture");
            Slider("NewTrailLod", "Detail far away", "Level of detail far from the camera: 0 = off, 1 = default, more = coarser (faster).", 0f, 4f);
            Slider("NewTrailNoiseMip", "Noise filtering", "The noise is filtered to the step of the ray. 0 = off, 0.25 = default, more = softer.", 0f, 2f);
            Tog("NewTrailShadowMap", "Shadow maps", "The shadows of the trail come from maps rendered from the sun. Off: a ray to the sun for every pixel (slow).");
            Tog("NewTrailLightEverySample", "Own light for every sample", "Off: the light is reused between samples (faster, but see-through smoke looks flat).");
        }

        private static void DrawDeveloper()
        {
            Sec(Developer, "For bug reports and development");
            Note("Nothing here is needed to play. These switches show how the smoke is drawn, or save data for a bug report.");
            Tog("DebugLogging", "Verbose log", "More lines in KSP.log: what the emitters and the renderer do.");
            Tog("TrailCostDebug", "Show the cost per pixel", "Red = steps, green = candidates, blue = noise evaluations.");
            Slider("ShadowCastDebug", "Cast shadow view", "Shows how the ground shadow is built (0 = normal).", 0f, 5f);
            Tog("TrailSpatialIndex", "Trail spatial index", "Skips empty space in the trail. Switch off only to check a rendering bug.");
            Tog("TrailLightRayCulling", "Light-ray culling", "Skips parts of the trail that cannot shade a point. Switch off only to check a rendering bug.");

            Sec(Developer, "EVE clouds");
            Tog("EveCalibOverlay", "Cloud shadow calibration", "Red where the trail sees cloud shadow on the ground (camera under the clouds, look down).");
            if (SmokeTuning.EveCalibOverlay || SmokeTuning.NewTrailCloudShadow)
            {
                int v = SmokeTuning.NewTrailEveMapVariant;
                Slider("NewTrailEveMapVariant", "Mapping variant (" + v + ")", "How the axes of EVE's light volume map onto the world: swap " + (v & 1) + ", flip x " + ((v >> 1) & 1) + ", flip y " + ((v >> 2) & 1) + ", flip z " + ((v >> 3) & 1) + ".", 0f, 15f, "", true);
                if (Btn("Dump EVE's light volume + a screenshot", "For the developer: look at the ground under clouds first.")) EveCalibOverlay.DumpFrames = 5;
                if (EveCalibOverlay.DumpStatus.Length > 0) GUILayout.Label("    " + EveCalibOverlay.DumpStatus);
            }
            if (Btn("Measure the light (EVE clouds + scene)", "Saves to PluginData/light_probe (Ctrl+Shift+L). Look down at the ground first.")) LightProbe.Request();

            Sec(Developer, "Dumps and reloading");
            if (Btn("Dump the shape of the Waterfall flames", "Saves to PluginData (flame_dump_*.txt): every renderer, mesh and material of the flame of each engine, and what the ways of measuring give. Press it while the engines burn.")) FlameDump.Run();
            if (FlameDump.Status.Length > 0) GUILayout.Label("    " + FlameDump.Status);
            if (Btn("Dump the trail geometry + a screenshot", "Saves to PluginData (Ctrl+Shift+T). Press it while the bug is visible.")) TrailDump.Request();
            if (Btn("Reload the shaders from the bundle file", "Ctrl+Shift+B. For development.")) AssetLoader.ReloadShaders();
            if (Btn("Reload the DLL from PluginData/HotReload", "Ctrl+Shift+N. Needs HotReloadKSP. For development.")) HotReloadSupport.Request();
            if (Btn("Print the main values to the log", "A line in KSP.log with the main tuning values.")) ModToggleUI.PrintValues();
            if (Btn("Save the settings now", "They are also saved when the window closes.")) SmokeTuningConfig.Save();
            if (Btn("Reset EVERYTHING to the defaults", "Deletes tuning.cfg and returns every setting to its default (or to what a config pack set).")) SmokeTuningConfig.ResetToDefaults();
        }
    }
}
