using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Persists the public static float / int / bool values of SmokeTuning that the player CHANGED to PluginData/tuning.cfg.
    //
    // Only the differences from the compiled-in defaults are written. A value the player never touched is not in the file, so a
    // new default in a later version reaches everyone; a value they did change keeps their choice. (Before 1.0 the file held
    // every value, which froze the defaults of the day it was written - every retune then needed a list of values to ignore
    // in old files. Those pre-1.0 files are set aside as tuning-pre1.cfg and not read.)
    //
    // WHERE A SETTING'S VALUE COMES FROM, last one wins:
    //   1. the value compiled into SmokeTuning,
    //   2. RPT_SETTINGS nodes in any .cfg (a modpack, a mod, a ModuleManager patch): they become the DEFAULTS ("Reset to defaults" returns to them),
    //   3. the player's PluginData/tuning.cfg (only what they changed in the window),
    // except that a pack can LOCK a setting (`lock = Wind` in its RPT_SETTINGS node): it keeps the pack's value, whatever the player's file or the window says.
    //
    //   RPT_SETTINGS
    //   {
    //       Wind = 0                    // any public float / int / bool of SmokeTuning, by its name (see Docs/modding.md)
    //       TrailOnlySolid = False
    //       lock = Wind                 // optional, may be repeated
    //   }
    public static class SmokeTuningConfig
    {
        // 18 = 1.0: the file holds only the changed values
        public const int Layout = 18;

        private static readonly Dictionary<string, object> Defaults = new Dictionary<string, object>();
        private static readonly Dictionary<string, FieldInfo> ByName = new Dictionary<string, FieldInfo>();
        private static readonly Dictionary<string, object> Locked = new Dictionary<string, object>();       // locked setting -> the value the pack gave it
        private static bool captured;

        public static string FilePath
        {
            get
            {
                string plugin = AssetLoader.AssemblyDirectory();
                string modDir = Path.GetDirectoryName(plugin);
                return Path.Combine(Path.Combine(modDir, "PluginData"), "tuning.cfg");
            }
        }

        private static IEnumerable<FieldInfo> Fields()
        {
            foreach (FieldInfo f in typeof(SmokeTuning).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.IsLiteral || f.IsInitOnly) continue;
                if (f.Name == "ConfigVersion") continue;
                if (f.FieldType == typeof(float) || f.FieldType == typeof(int) || f.FieldType == typeof(bool))
                    yield return f;
            }
        }

        private static void Capture()
        {
            if (captured) return;
            captured = true;
            foreach (FieldInfo f in Fields()) { Defaults[f.Name] = f.GetValue(null); ByName[f.Name] = f; }
        }

        // sets one setting from its text; false = the text is not a value of that type
        private static bool TrySet(FieldInfo f, string s)
        {
            try
            {
                if (f.FieldType == typeof(float)) f.SetValue(null, float.Parse(s, CultureInfo.InvariantCulture));
                else if (f.FieldType == typeof(int)) f.SetValue(null, int.Parse(s, CultureInfo.InvariantCulture));
                else f.SetValue(null, bool.Parse(s));
                return true;
            }
            catch (Exception) { return false; }
        }

        // RPT_SETTINGS nodes: their values are set and become the defaults; `lock` keys are remembered. Returns how many values were set.
        private static int ApplyPack()
        {
            int applied = 0;
            if (GameDatabase.Instance == null) return 0;
            foreach (UrlDir.UrlConfig url in GameDatabase.Instance.GetConfigs("RPT_SETTINGS"))
            {
                ConfigNode n = url.config;
                foreach (ConfigNode.Value v in n.values)
                {
                    if (v.name == "name" || v.name == "lock") continue;
                    FieldInfo f;
                    if (!ByName.TryGetValue(v.name, out f)) { Debug.LogWarning("[PlumeTrails] RPT_SETTINGS (" + url.url + "): unknown setting '" + v.name + "' (ignored)"); continue; }
                    if (!TrySet(f, v.value)) { Debug.LogWarning("[PlumeTrails] RPT_SETTINGS (" + url.url + "): '" + v.name + " = " + v.value + "' is not a valid " + f.FieldType.Name + " (ignored)"); continue; }
                    Defaults[f.Name] = f.GetValue(null);
                    applied++;
                }
                foreach (string name in n.GetValues("lock"))
                {
                    FieldInfo f;
                    if (ByName.TryGetValue(name.Trim(), out f)) Locked[f.Name] = null;      // the value is taken once every node has been read (a later node may change it)
                    else Debug.LogWarning("[PlumeTrails] RPT_SETTINGS (" + url.url + "): cannot lock unknown setting '" + name + "'");
                }
            }
            foreach (string name in new List<string>(Locked.Keys)) Locked[name] = ByName[name].GetValue(null);
            return applied;
        }

        // Puts every locked setting back to the pack's value; called every frame while the settings window can change them.
        public static void EnforceLocks()
        {
            if (Locked.Count == 0) return;
            foreach (KeyValuePair<string, object> pair in Locked) ByName[pair.Key].SetValue(null, pair.Value);
        }

        private static string Format(object v)
        {
            if (v is float) return ((float)v).ToString("R", CultureInfo.InvariantCulture);
            if (v is bool) return ((bool)v) ? "True" : "False";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static bool IsDefault(FieldInfo f)
        {
            object d;
            if (!Defaults.TryGetValue(f.Name, out d)) return false;
            object v = f.GetValue(null);
            if (v is float) return Mathf.Abs((float)v - (float)d) <= 1e-6f * Mathf.Max(1f, Mathf.Abs((float)d));
            return v.Equals(d);
        }

        // how many values differ from the defaults (shown in the window)
        public static int ChangedCount()
        {
            Capture();
            int n = 0;
            foreach (FieldInfo f in Fields()) if (!IsDefault(f)) n++;
            return n;
        }

        // ---- one setting at a time, for the settings window
        public static FieldInfo Field(string name)
        {
            Capture();
            FieldInfo f;
            return ByName.TryGetValue(name, out f) ? f : null;
        }

        public static bool IsLocked(string name) { return Locked.ContainsKey(name); }

        public static bool IsChanged(string name)
        {
            FieldInfo f = Field(name);
            return f != null && !IsDefault(f);
        }

        // the default as text (what "reset" returns to: the compiled value, or the one a pack gave)
        public static string DefaultText(string name)
        {
            Capture();
            object d;
            return Defaults.TryGetValue(name, out d) ? Format(d) : "";
        }

        public static void ResetOne(string name)
        {
            Capture();
            object d;
            if (!Locked.ContainsKey(name) && Defaults.TryGetValue(name, out d)) ByName[name].SetValue(null, d);
        }

        public static void Load()
        {
            Capture();
            try
            {
                int fromPack = ApplyPack();
                if (fromPack > 0 || Locked.Count > 0) Debug.Log("[PlumeTrails] RPT_SETTINGS: " + fromPack + " value(s) set by configs, " + Locked.Count + " locked");
            }
            catch (Exception e) { Debug.LogWarning("[PlumeTrails] the settings from RPT_SETTINGS configs were not applied: " + e.Message); }
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return;
                ConfigNode root = ConfigNode.Load(path);
                ConfigNode n = root != null ? root.GetNode("PLUME_TUNING") : null;
                if (n == null) return;
                int fileLayout = 1;
                if (n.HasValue("ConfigVersion")) int.TryParse(n.GetValue("ConfigVersion"), out fileLayout);
                if (fileLayout < Layout)
                {
                    // a pre-1.0 file holds every value of its day, not the player's choices: set it aside, start from the 1.0 defaults
                    string backup = Path.Combine(Path.GetDirectoryName(path), "tuning-pre1.cfg");
                    try { if (File.Exists(backup)) File.Delete(backup); File.Move(path, backup); } catch (Exception) { }
                    Debug.Log("[PlumeTrails] tuning.cfg from before 1.0 (layout " + fileLayout + ") set aside as " + backup + "; the 1.0 defaults are used");
                    return;
                }
                int applied = 0;
                foreach (FieldInfo f in Fields())
                {
                    if (!n.HasValue(f.Name) || Locked.ContainsKey(f.Name)) continue;
                    string s = n.GetValue(f.Name);
                    if (TrySet(f, s)) applied++;
                    else Debug.LogWarning("[PlumeTrails] tuning.cfg: bad value '" + s + "' for " + f.Name);
                }
                Debug.Log("[PlumeTrails] tuning.cfg loaded: " + applied + " changed values from " + path);
            }
            catch (Exception e) { Debug.LogWarning("[PlumeTrails] tuning.cfg could not be read, the default settings are used: " + e.Message); }
        }

        public static void Save()
        {
            Capture();
            try
            {
                ConfigNode root = new ConfigNode();
                ConfigNode n = root.AddNode("PLUME_TUNING");
                n.AddValue("ConfigVersion", Layout);
                int written = 0;
                foreach (FieldInfo f in Fields())
                {
                    if (IsDefault(f) || Locked.ContainsKey(f.Name)) continue;
                    n.AddValue(f.Name, Format(f.GetValue(null)));
                    written++;
                }
                string path = FilePath;
                if (written == 0) { if (File.Exists(path)) File.Delete(path); return; }      // nothing changed: no file at all
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                root.Save(path, "Raymarched Plume Trails - only the values you changed in the settings window (delete the file to go back to the defaults)");
                Debug.Log("[PlumeTrails] tuning saved: " + written + " changed values to " + path);
            }
            catch (Exception e) { Debug.LogWarning("[PlumeTrails] the settings could NOT be saved, the changes are lost when the game closes: " + e.Message); }
        }

        // Back to the compiled-in defaults, and removes the file so the next start is clean too.
        public static void ResetToDefaults()
        {
            Capture();
            foreach (FieldInfo f in Fields())
            {
                object d;
                if (Defaults.TryGetValue(f.Name, out d)) f.SetValue(null, d);
            }
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception) { }
            Debug.Log("[PlumeTrails] tuning reset to defaults");
        }
    }
}
