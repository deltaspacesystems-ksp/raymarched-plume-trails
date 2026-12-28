using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // What kind of exhaust an engine makes. Decides whether it smokes at all, how much water vapour it carries
    // (condensation, see PuffPhysics.CondensedFraction) and how visible / how big its plume is drawn.
    public enum PlumeKind { Solid, Kerolox, Hydrolox, Methalox, Hypergolic, Nuclear, None }

    public class EnginePlumeProfile
    {
        public PlumeKind kind = PlumeKind.Kerolox;
        public bool enabled = true;
        public float sizeScale = 1f;      // x the liquid plume size
        public float densityScale = 1f;   // x the liquid plume density
        public float trailScale = 1f;     // x the density of the trail this engine leaves (0 = none)
        public float visibilityMul = 1f;  // extra x on top of the kind's visibility
        public float waterFrac = -1f;     // mass fraction of H2O in the exhaust; < 0 = kind default
        public float dilution = -1f;
        // physical plume inputs (0 = the propellant's typical value): chamber pressure (Pa), nozzle area ratio, exit diameter (m)
        public float chamberPressure, expansionRatio, exitDiameter;
        public float bellRadius = -1f;    // of the real flame (EngineFlame): the exit of the bell in the model (m); 0 = never a real flame, < 0 = not listed
        public NozzleType nozzle = NozzleType.Bell;   // bell | conical | aerospike
        public float exitHalfAngle;                    // degrees, 0 = the nozzle type's typical value      // dilution (parcel mass / exhaust mass) out to which the plume stays visible; < 0 = kind default

        // Colour of the flame as it lights the surroundings, and how strongly (hydrogen burns almost invisibly).
        public Color FlameColor
        {
            get
            {
                switch (kind)
                {
                    case PlumeKind.Solid: return new Color(1.00f, 0.70f, 0.34f);
                    case PlumeKind.Kerolox: return new Color(1.00f, 0.66f, 0.30f);
                    case PlumeKind.Hydrolox: return new Color(0.62f, 0.72f, 1.00f);
                    case PlumeKind.Methalox: return new Color(1.00f, 0.70f, 0.48f);
                    case PlumeKind.Hypergolic: return new Color(1.00f, 0.72f, 0.52f);
                    case PlumeKind.Nuclear: return new Color(0.70f, 0.80f, 1.00f);
                    default: return new Color(1f, 0.68f, 0.34f);
                }
            }
        }
        public float LightMul
        {
            get
            {
                switch (kind)
                {
                    case PlumeKind.Hydrolox: return 0.45f;
                    case PlumeKind.Methalox: return 0.8f;
                    case PlumeKind.Nuclear: return 0.5f;
                    default: return 1f;
                }
            }
        }

        public bool IsSolid { get { return kind == PlumeKind.Solid; } }
        // water-vapour (liquid-engine) look; solid motors keep the sooty SRB look
        public bool Steam { get { return kind != PlumeKind.Solid; } }

        public float Water
        {
            get
            {
                if (waterFrac >= 0f) return waterFrac;
                switch (kind)
                {
                    case PlumeKind.Solid: return 0.12f;
                    case PlumeKind.Kerolox: return 0.28f;
                    case PlumeKind.Hydrolox: return 0.9f;
                    case PlumeKind.Methalox: return 0.45f;
                    case PlumeKind.Hypergolic: return 0.3f;
                    default: return 0f;
                }
            }
        }

        // How far the plume can be diluted by entrained air and still be seen. Soot and alumina (SRB) stay visible for
        // long; the water vapour of hydrolox disappears quickly into the air.
        public float Dilution
        {
            get
            {
                if (dilution >= 0f) return dilution;
                switch (kind)
                {
                    case PlumeKind.Solid: return 55f;
                    case PlumeKind.Kerolox: return 45f;
                    case PlumeKind.Hydrolox: return 22f;
                    case PlumeKind.Methalox: return 30f;
                    case PlumeKind.Hypergolic: return 35f;
                    default: return 10f;
                }
            }
        }

        public float Visibility
        {
            get
            {
                float v;
                switch (kind)
                {
                    case PlumeKind.Hydrolox: v = SmokeTuning.HydrogenPlumeVisibility; break;
                    case PlumeKind.Methalox: v = SmokeTuning.MethanePlumeVisibility; break;
                    case PlumeKind.Hypergolic: v = 0.6f; break;
                    case PlumeKind.Nuclear: v = 0.15f; break;
                    default: v = 1f; break;
                }
                return v * visibilityMul;
            }
        }
    }

    // Per-engine plume configuration. Every engine is classified automatically from its propellants; any .cfg can then adjust it with
    // RPT_ENGINE nodes (see GameData/RaymarchedPlumeTrails/Engines/engines.cfg and Docs/modding.md). They are ordinary config nodes: ModuleManager
    // patches them like any other, and nothing here needs ModuleManager.
    //
    //   RPT_ENGINE
    //   {
    //       // WHICH ENGINES (one of the first two)
    //       part = restock-engine-torch      // a part name; may be repeated
    //       engineID = Default               //   optional: only this ModuleEngines of the part (multi-mode engines)
    //       forKind = hydrolox               // or EVERY engine the automatic classification calls this: solid | kerolox | hydrolox | methalox | hypergolic | nuclear
    //
    //       // WHAT TO CHANGE (only the keys that are present)
    //       plume = kerolox                  // what it burns, solid | kerolox | hydrolox | methalox | hypergolic | nuclear | none  (not with forKind)
    //       sizeScale = 1.2                  // x plume size (liquid engines)
    //       densityScale = 1.3               // x plume density
    //       trailScale = 0                   // x the density of its trail; 0 = no trail at all (the plume and the flame light stay)
    //       visibility = 1                   // extra x on the kind's visibility
    //       waterFrac = 0.28                 // H2O mass fraction of the exhaust
    //       dilution = 45                    // how far the plume is diluted by air and still seen
    //       chamberPressure = 20             // MPa (physical plume)
    //       expansionRatio = 69              // nozzle exit / throat area
    //       exitDiameter = 2.4               // m
    //       nozzle = bell                    // bell | conical | aerospike (decides the angle at the nozzle lip and altitude compensation)
    //       exitAngle = 12                   // nozzle exit half-angle, degrees (default: bell 10, conical 15, aerospike 0)
    //       bellRadius = 0.6                 // m, of the bell in the model before scaling: the engine burns with a real flame (EngineFlame); 0 = never
    //   }
    //
    // Nodes that select the same engine are MERGED, not replaced. A key set in several of them takes the value of the most specific one
    // (forKind, then part, then part + engineID); between nodes of the same specificity the one loaded last wins.
    public static class EnginePlumeProfiles
    {
        private static readonly string[] SelectorKeys = { "part", "engineID", "forKind" };
        private static readonly string[] ValueKeys =
        {
            "plume", "sizeScale", "densityScale", "trailScale", "visibility", "waterFrac", "dilution",
            "chamberPressure", "expansionRatio", "exitDiameter", "exitAngle", "nozzle", "bellRadius"
        };

        // What one RPT_ENGINE node says; a field is set only when the node holds that key.
        private class Override
        {
            public PlumeKind? kind;
            public float? sizeScale, densityScale, trailScale, visibility, waterFrac, dilution, chamberPressureMPa, expansionRatio, exitDiameter, exitAngle, bellRadius;
            public NozzleType? nozzle;

            public void ApplyTo(EnginePlumeProfile p)
            {
                if (kind.HasValue) p.kind = kind.Value;
                if (sizeScale.HasValue) p.sizeScale = sizeScale.Value;
                if (densityScale.HasValue) p.densityScale = densityScale.Value;
                if (trailScale.HasValue) p.trailScale = trailScale.Value;
                if (visibility.HasValue) p.visibilityMul = visibility.Value;
                if (waterFrac.HasValue) p.waterFrac = waterFrac.Value;
                if (dilution.HasValue) p.dilution = dilution.Value;
                if (chamberPressureMPa.HasValue) p.chamberPressure = chamberPressureMPa.Value * 1e6f;
                if (expansionRatio.HasValue) p.expansionRatio = expansionRatio.Value;
                if (exitDiameter.HasValue) p.exitDiameter = exitDiameter.Value;
                if (exitAngle.HasValue) p.exitHalfAngle = exitAngle.Value;
                if (nozzle.HasValue) p.nozzle = nozzle.Value;
                if (bellRadius.HasValue) p.bellRadius = Mathf.Max(bellRadius.Value, 0f);
            }
        }

        // the nodes in the order they were loaded, by what they select
        private static readonly List<Override>[] byKind = NewKindLists();
        private static readonly Dictionary<string, List<Override>> byPart = new Dictionary<string, List<Override>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<Override>> byPartEngine = new Dictionary<string, List<Override>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, EnginePlumeProfile> cache = new Dictionary<string, EnginePlumeProfile>(StringComparer.OrdinalIgnoreCase);
        private static bool loaded;

        private static List<Override>[] NewKindLists()
        {
            var lists = new List<Override>[Enum.GetValues(typeof(PlumeKind)).Length];
            for (int i = 0; i < lists.Length; i++) lists[i] = new List<Override>();
            return lists;
        }

        // part names are written with '.' or '_' (config names use '_', the game's part names '.')
        private static string PartKey(string name) { return name.Trim().Replace('_', '.'); }

        public static void Load()
        {
            for (int i = 0; i < byKind.Length; i++) byKind[i].Clear();
            byPart.Clear();
            byPartEngine.Clear();
            cache.Clear();
            loaded = true;
            int nodes = 0;
            try
            {
                foreach (UrlDir.UrlConfig url in GameDatabase.Instance.GetConfigs("RPT_ENGINE"))
                    if (Register(url.config, url.url)) nodes++;
                Debug.Log("[PlumeTrails] engine plume configs: " + nodes + " RPT_ENGINE node(s)");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PlumeTrails] the engine configs (RPT_ENGINE) were not read, the built-in engine types are used: " + e.Message);
            }
        }

        private static void Warn(string origin, string what)
        {
            Debug.LogWarning("[PlumeTrails] RPT_ENGINE (" + origin + "): " + what);
        }

        // reads one node and files it under what it selects; false = the node selects nothing and is ignored
        private static bool Register(ConfigNode n, string origin)
        {
            foreach (ConfigNode.Value v in n.values)
                if (v.name != "name" && Array.IndexOf(SelectorKeys, v.name) < 0 && Array.IndexOf(ValueKeys, v.name) < 0)
                    Warn(origin, "unknown key '" + v.name + "' (ignored)");

            Override o = new Override();
            string plume = n.GetValue("plume");
            if (!string.IsNullOrEmpty(plume))
            {
                PlumeKind k;
                if (TryParseKind(plume, out k)) o.kind = k;
                else Warn(origin, "unknown plume '" + plume + "' (solid | kerolox | hydrolox | methalox | hypergolic | nuclear | none)");
            }
            o.sizeScale = Parse(n, "sizeScale");
            o.densityScale = Parse(n, "densityScale");
            o.trailScale = Parse(n, "trailScale");
            o.visibility = Parse(n, "visibility");
            o.waterFrac = Parse(n, "waterFrac");
            o.dilution = Parse(n, "dilution");
            o.chamberPressureMPa = Parse(n, "chamberPressure");
            o.expansionRatio = Parse(n, "expansionRatio");
            o.exitDiameter = Parse(n, "exitDiameter");
            o.exitAngle = Parse(n, "exitAngle");
            o.bellRadius = Parse(n, "bellRadius");
            string nz = n.GetValue("nozzle");
            if (!string.IsNullOrEmpty(nz))
            {
                try { o.nozzle = (NozzleType)Enum.Parse(typeof(NozzleType), nz.Trim(), true); }
                catch { Warn(origin, "unknown nozzle '" + nz + "' (bell | conical | aerospike)"); }
            }

            string[] parts = n.GetValues("part");
            string forKind = n.GetValue("forKind");
            if (parts.Length > 0)
            {
                if (!string.IsNullOrEmpty(forKind)) Warn(origin, "'forKind' is ignored: the node has parts");
                string engineId = n.GetValue("engineID");
                foreach (string part in parts)
                    Add(string.IsNullOrEmpty(engineId) ? byPart : byPartEngine, string.IsNullOrEmpty(engineId) ? PartKey(part) : PartKey(part) + "|" + engineId.Trim(), o);
                return true;
            }
            if (string.IsNullOrEmpty(forKind)) { Warn(origin, "selects nothing: it needs a 'part' or a 'forKind'"); return false; }
            PlumeKind kind;
            if (!TryParseKind(forKind, out kind)) { Warn(origin, "unknown forKind '" + forKind + "'"); return false; }
            if (o.kind.HasValue) { Warn(origin, "'plume' is ignored with forKind (it would turn every engine of the kind into another kind)"); o.kind = null; }
            byKind[(int)kind].Add(o);
            return true;
        }

        private static void Add(Dictionary<string, List<Override>> map, string key, Override o)
        {
            List<Override> list;
            if (!map.TryGetValue(key, out list)) map[key] = list = new List<Override>();
            list.Add(o);
        }

        private static float? Parse(ConfigNode n, string key)
        {
            string v = n.GetValue(key);
            float f;
            if (!string.IsNullOrEmpty(v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f))
                return f;
            if (!string.IsNullOrEmpty(v)) Debug.LogWarning("[PlumeTrails] RPT_ENGINE: '" + key + " = " + v + "' is not a number (ignored)");
            return null;
        }

        private static bool TryParseKind(string s, out PlumeKind k)
        {
            try { k = (PlumeKind)Enum.Parse(typeof(PlumeKind), s.Trim(), true); return true; }
            catch { k = PlumeKind.Kerolox; return false; }
        }

        private static bool ApplyAll(Dictionary<string, List<Override>> map, string key, EnginePlumeProfile p)
        {
            List<Override> list;
            if (!map.TryGetValue(key, out list)) return false;
            foreach (Override o in list) o.ApplyTo(p);
            return true;
        }

        public static EnginePlumeProfile For(Part part, ModuleEngines engine)
        {
            if (!loaded) Load();
            string key = part != null && part.partInfo != null ? part.partInfo.name : (part != null ? part.name : "?");
            // with its propellants: a fuel switch (B9, RealFuels) gives two copies of one part different exhausts
            var fuels = new List<string>();
            if (engine != null && engine.propellants != null)
                foreach (Propellant fuel in engine.propellants) if (fuel != null && !string.IsNullOrEmpty(fuel.name)) fuels.Add(fuel.name);
            string cacheKey = key + "|" + (engine != null ? engine.engineID : "") + "|" + string.Join(",", fuels.ToArray());
            EnginePlumeProfile p;
            if (cache.TryGetValue(cacheKey, out p)) return p;

            p = Classify(engine, fuels);
            string lk = key.ToLowerInvariant();
            if (lk.Contains("aerospike") || lk.Contains("linearspike") || lk.Contains("plug")) p.nozzle = NozzleType.Aerospike;

            // from the general to the specific: everything of the automatic kind, the part, that engine of the part
            bool overridden = false;
            foreach (Override o in byKind[(int)p.kind]) { o.ApplyTo(p); overridden = true; }
            string partKey = PartKey(key);
            overridden |= ApplyAll(byPart, partKey, p);
            overridden |= ApplyAll(byPartEngine, partKey + "|" + (engine != null ? engine.engineID : ""), p);
            if (overridden) p.enabled = p.kind != PlumeKind.None;
            cache[cacheKey] = p;
            return p;
        }

        // Automatic classification from the propellants.
        private static EnginePlumeProfile Classify(ModuleEngines engine, List<string> fuels)
        {
            EnginePlumeProfile p = new EnginePlumeProfile();
            if (EngineClusterUtils.IsSolidRocket(engine)) { p.kind = PlumeKind.Solid; return p; }
            // Avalanche Plumes (and RealPlume-style packs) name the smoke effect of a motor they consider a solid one: believe them, whatever the propellants say
            ModuleEnginesFX fxEngine = engine as ModuleEnginesFX;
            if (fxEngine != null && !string.IsNullOrEmpty(fxEngine.powerEffectName) && fxEngine.powerEffectName.IndexOf("SolidSmoke", StringComparison.OrdinalIgnoreCase) >= 0)
            { ModCompat.NoteAvalanche(); p.kind = PlumeKind.Solid; return p; }

            p.kind = KindOf(fuels);
            p.enabled = p.kind != PlumeKind.None && p.kind != PlumeKind.Nuclear;
            return p;
        }

        // the storable propellants of RealFuels, by how their names start
        private static readonly string[] Storable = { "MonoPropellant", "MMH", "UDMH", "UH25", "Aerozine", "Hydrazine", "Tonka", "NTO", "MON", "IRFNA", "NitricAcid" };

        internal static PlumeKind KindOf(List<string> fuels)
        {
            bool hydrogen = false, methane = false, lf = false, ox = false, air = false, storable = false;
            foreach (string n in fuels)
            {
                if (n.IndexOf("Hydrogen", StringComparison.OrdinalIgnoreCase) >= 0) hydrogen = true;
                else if (n.IndexOf("Methane", StringComparison.OrdinalIgnoreCase) >= 0) methane = true;
                else if (n == "LiquidFuel") lf = true;
                else if (n == "Oxidizer" || n.IndexOf("LqdOxygen", StringComparison.OrdinalIgnoreCase) >= 0) ox = true;
                else if (n == "IntakeAir" || n == "IntakeAtm") air = true;
                else if (Array.Exists(Storable, s => n.StartsWith(s, StringComparison.Ordinal))) storable = true;
            }

            // Jets (air-breathing), ion/xenon and similar make no rocket plume.
            if (air) return PlumeKind.None;
            if (hydrogen) return ox ? PlumeKind.Hydrolox : PlumeKind.Nuclear;      // hydrogen alone: a nuclear thermal rocket, pure H2 exhaust
            if (methane) return PlumeKind.Methalox;
            if (lf) return ox ? PlumeKind.Kerolox : PlumeKind.Nuclear;             // LiquidFuel with no oxidizer (NERV)
            if (storable) return PlumeKind.Hypergolic;
            // anything else burnt with liquid oxygen is a carbon fuel (Kerosene, RP-1, ethanol); without oxygen it is xenon, an electric propeller and the like
            return ox || fuels.Count == 0 ? PlumeKind.Kerolox : PlumeKind.None;
        }
    }
}
