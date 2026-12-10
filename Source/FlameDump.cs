using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // A text dump of what Waterfall really draws for each engine of the active vessel, for working out where a flame ends and how wide it is there without the game:
    // every renderer of the flame effects (type, bounds, mesh bounds, a radius profile along the exhaust from the mesh vertices, the particle settings and every number of
    // its material) and, next to each other, what the methods of measuring give. The flame is described in the frame of the nozzle: s = along the exhaust, r = distance
    // from the axis. Written to PluginData/flame_dump_<time>.txt.
    internal static class FlameDump
    {
        public static string Status = "";
        private const int Bins = 16, MaxVertices = 60000;

        public static void Run()
        {
            try
            {
                Vessel vessel = FlightGlobals.ActiveVessel;
                if (vessel == null) { Status = "no active vessel"; return; }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("flame dump, " + DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + ", vessel " + vessel.vesselName + ", speed " + vessel.srf_velocity.magnitude.ToString("F1", CultureInfo.InvariantCulture) + " m/s, atm " + vessel.atmDensity.ToString("F3", CultureInfo.InvariantCulture));
                int engines = 0;
                for (int i = 0; i < vessel.parts.Count; i++)
                {
                    Part part = vessel.parts[i];
                    foreach (ModuleEngines e in part.FindModulesImplementing<ModuleEngines>())
                    {
                        PartModule fx = WaterfallBridge.FindModule(part, e);
                        if (fx == null || e.thrustTransforms == null || e.thrustTransforms.Count == 0 || e.thrustTransforms[0] == null) continue;
                        Transform t = e.thrustTransforms[0];
                        engines++;
                        sb.AppendLine();
                        sb.AppendLine("ENGINE " + part.partInfo.name + " id=" + e.engineID + " thrust=" + e.finalThrust.ToString("F1", CultureInfo.InvariantCulture) + " kN throttle=" + e.currentThrottle.ToString("F2", CultureInfo.InvariantCulture)
                            + " nozzle=" + V(t.position) + " axis=" + V(t.forward));
                        WaterfallBridge.Describe(fx, t.position, t.forward, sb);
                    }
                }
                if (engines == 0) { Status = "no engine with a Waterfall flame on this vessel"; return; }
                string dir = Path.GetDirectoryName(SmokeTuningConfig.FilePath);
                string path = Path.Combine(dir, "flame_dump_" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture) + ".txt");
                File.WriteAllText(path, sb.ToString());
                Status = "saved " + engines + " engine(s): " + path;
                Debug.Log("[PlumeTrails] " + Status);
            }
            catch (Exception ex)
            {
                Status = "failed: " + ex.Message;
                Debug.LogWarning("[PlumeTrails] flame dump failed: " + ex);
            }
        }

        public static string V(Vector3 v) { return "(" + v.x.ToString("F2", CultureInfo.InvariantCulture) + "," + v.y.ToString("F2", CultureInfo.InvariantCulture) + "," + v.z.ToString("F2", CultureInfo.InvariantCulture) + ")"; }
        public static string F(float f) { return f.ToString("F3", CultureInfo.InvariantCulture); }

        // everything a material says, so that what makes the visible flame shorter than its mesh (fades, falloffs) can be read off
        public static void Material(StringBuilder sb, Material m)
        {
            if (m == null) { sb.AppendLine("    material: none"); return; }
            Shader s = m.shader;
            sb.AppendLine("    material " + m.name + " shader " + (s != null ? s.name : "?") + " queue " + m.renderQueue);
            if (s == null) return;
            for (int p = 0; p < s.GetPropertyCount(); p++)
            {
                string n = s.GetPropertyName(p);
                switch (s.GetPropertyType(p))
                {
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range: sb.AppendLine("      " + n + " = " + F(m.GetFloat(n))); break;
                    case ShaderPropertyType.Color: sb.AppendLine("      " + n + " = " + m.GetColor(n)); break;
                    case ShaderPropertyType.Vector: sb.AppendLine("      " + n + " = " + m.GetVector(n)); break;
                }
            }
        }

        public static string NodePath(Transform t, Transform stop)
        {
            string s = t.name;
            for (Transform p = t.parent; p != null && p != stop && s.Length < 160; p = p.parent) s = p.name + "/" + s;
            return s;
        }
    }
}
