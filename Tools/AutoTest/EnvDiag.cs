using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

// RESEARCH DUMP (developer tool): what EVE and Scatterer expose at runtime that the smoke could use for shadows - the global shader textures,
// matrices and values they set, the fields of EVE's cloud objects (reflection), and every EVE material with its textures. Written to envdiag.txt.
namespace PlumeAutoTest
{
    public static class EnvDiag
    {
        private const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
        private static StringBuilder sb;
        private static HashSet<object> seen;

        private static readonly string[] GlobalTextures = {
            "directLightVolume", "ambientLightVolume", "lightVolume", "PreviousLightVolume", "_ShadowMapTextureScatterer", "_ShadowMapTextureCopyScatterer",
            "EVEScreenSpaceShadows", "ShadowCasterCloudCoverage", "_ShadowMapTexture", "ScattererOceanShadowsTexture", "AccumulatedVerticalCoverageTexture",
            "_CameraDepthTexture", "ScattererDownscaledOceanDepthTexture", "EVEShadowsDownscaledDepth" };
        private static readonly string[] GlobalMatrices = { "worldToLightVolume", "lightVolumeToWorld", "shadowCasterCloudRotation", "cloudRotationMatrix", "invCloudRotationMatrix" };
        private static readonly string[] GlobalVectors = { "lightVolumeDimensions", "combinedLightVolumeDimensions", "invCombinedLightVolumeDimensions", "planetLightVolumePosition",
            "worldLightVolumePosition", "_PlanetOrigin", "_planetPos", "_godrayCloudThreshold", "unity_ShadowFadeCenterAndType", "_LightSplitsNear", "_LightSplitsFar", "_LightShadowData" };
        private static readonly string[] GlobalFloats = { "innerLightVolumeRadius", "outerLightVolumeRadius", "lightVolumeZClamp", "lightVolumeLightMarchSteps",
            "scattererCloudLightVolumeEnabled", "shadowCasterSphereRadius", "shadowCasterDensity", "shadowCasterTimeFadeCoverage", "shadowCasterTimeFadeDensity", "_PlanetRadius" };

        private static string Tex(Texture t)
        {
            if (t == null) return "null";
            string d = t.dimension.ToString();
            string extra = "";
            RenderTexture rt = t as RenderTexture;
            if (rt != null) extra = " RT " + rt.format + " depth " + rt.volumeDepth;
            Texture3D t3 = t as Texture3D;
            if (t3 != null) extra = " 3D depth " + t3.depth + " " + t3.format;
            Texture2D t2 = t as Texture2D;
            if (t2 != null) extra = " " + t2.format;
            return "'" + t.name + "' " + t.GetType().Name + " " + d + " " + t.width + "x" + t.height + extra;
        }

        private static void L(string s) { sb.AppendLine(s); }

        public static void Dump(string path)
        {
            sb = new StringBuilder();
            seen = new HashSet<object>();
            L("=== GLOBALS (Shader.GetGlobal*) ===");
            foreach (string n in GlobalTextures) L("tex  " + n + " = " + Tex(Shader.GetGlobalTexture(n)));
            foreach (string n in GlobalMatrices) L("mat  " + n + " = " + Shader.GetGlobalMatrix(n).ToString().Replace("\n", " | "));
            foreach (string n in GlobalVectors) L("vec  " + n + " = " + Shader.GetGlobalVector(n));
            foreach (string n in GlobalFloats) L("flt  " + n + " = " + Shader.GetGlobalFloat(n));
            Vessel v = FlightGlobals.ActiveVessel;
            if (v != null) L("vessel alt " + v.altitude.ToString("F0") + " body " + v.mainBody.name + " radius " + v.mainBody.Radius + " bodyPos(world) " + v.mainBody.position);
            Camera cam = Camera.main;
            if (cam != null) L("camera " + cam.name + " pos " + cam.transform.position);

            L("");
            L("=== EVE CloudsManager (reflection) ===");
            Type cm = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { cm = a.GetType("Atmosphere.CloudsManager"); if (cm != null) break; }
            if (cm == null) L("no Atmosphere.CloudsManager");
            else
            {
                L("assembly " + cm.Assembly.GetName());
                object inst = null;
                foreach (FieldInfo f in cm.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)) L("static field " + f.FieldType.Name + " " + f.Name);
                FieldInfo fi = cm.GetField("instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? cm.GetField("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (fi != null) inst = fi.GetValue(null);
                if (inst == null) { PropertyInfo pi = cm.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); if (pi != null) inst = pi.GetValue(null, null); }
                L("instance " + (inst != null));
                if (inst != null)
                {
                    IList list = null;
                    foreach (string nm in new[] { "ObjectList", "objectList" }) { FieldInfo lf = cm.GetField(nm, F); if (lf != null) { list = lf.GetValue(inst) as IList; if (list != null) break; } }
                    if (list == null) { MethodInfo gm = cm.GetMethod("GetObjectList", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance); if (gm != null) list = gm.Invoke(gm.IsStatic ? null : inst, null) as IList; }
                    L("objects " + (list != null ? list.Count : -1));
                    if (list != null)
                        for (int i = 0; i < list.Count; i++)
                        {
                            object o = list[i];
                            string body = Get(o, "body") as string;
                            string name = Get(o, "name") as string;
                            if (v != null && body != v.mainBody.name) { L("  [" + i + "] " + name + " body " + body + " (other body, skipped)"); continue; }
                            L("  [" + i + "] " + name + " body " + body);
                            DumpObject(o, "    ", 0);
                        }
                }
            }

            L("");
            L("=== MATERIALS with EVE / cloud / scatterer shaders ===");
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null) continue;
                string sn = m.shader.name;
                if (sn.IndexOf("EVE", StringComparison.OrdinalIgnoreCase) < 0 && sn.IndexOf("cloud", StringComparison.OrdinalIgnoreCase) < 0 && sn.IndexOf("Scatterer", StringComparison.OrdinalIgnoreCase) < 0) continue;
                DumpMaterial(m, "  ");
            }
            File.WriteAllText(path, sb.ToString());
        }

        private static object Get(object o, string field)
        {
            if (o == null) return null;
            FieldInfo f = o.GetType().GetField(field, F);
            if (f != null) return f.GetValue(o);
            PropertyInfo p = o.GetType().GetProperty(field, F);
            if (p != null && p.GetIndexParameters().Length == 0) { try { return p.GetValue(o, null); } catch (Exception) { } }
            return null;
        }

        private static void DumpMaterial(Material m, string ind)
        {
            L(ind + "MATERIAL '" + m.name + "' shader '" + m.shader.name + "' queue " + m.renderQueue + " keywords [" + string.Join(" ", m.shaderKeywords) + "]");
            foreach (string tn in m.GetTexturePropertyNames())
            {
                Texture t = m.GetTexture(tn);
                if (t != null) L(ind + "  tex " + tn + " = " + Tex(t));
            }
            foreach (string nm in new[] { "innerLightVolumeRadius", "outerLightVolumeRadius", "shadowCasterSphereRadius", "shadowCasterDensity", "innerSphereRadius", "outerSphereRadius", "planetRadius", "_PlanetRadius", "scattererCloudLightVolumeEnabled", "lightVolumeZClamp" })
                if (m.HasProperty(nm)) L(ind + "  flt " + nm + " = " + m.GetFloat(nm));
            foreach (string nm in new[] { "worldToLightVolume", "lightVolumeToWorld", "shadowCasterCloudRotation", "cloudRotationMatrix", "invCloudRotationMatrix" })
                if (m.HasProperty(nm)) L(ind + "  mat " + nm + " = " + m.GetMatrix(nm).ToString().Replace("\n", " | "));
            foreach (string nm in new[] { "lightVolumeDimensions", "planetLightVolumePosition", "_PlanetOrigin", "sphereCenter", "_planetPos" })
                if (m.HasProperty(nm)) L(ind + "  vec " + nm + " = " + m.GetVector(nm));
        }

        private static void DumpObject(object o, string ind, int depth)
        {
            if (o == null || depth > 3 || seen.Contains(o)) return;
            seen.Add(o);
            foreach (FieldInfo f in o.GetType().GetFields(F))
            {
                object val;
                try { val = f.GetValue(o); } catch (Exception) { continue; }
                string tn = f.FieldType.Name;
                if (val == null) { L(ind + tn + " " + f.Name + " = null"); continue; }
                if (val is Material) { L(ind + tn + " " + f.Name + ":"); DumpMaterial((Material)val, ind + "  "); continue; }
                if (val is Texture) { L(ind + tn + " " + f.Name + " = " + Tex((Texture)val)); continue; }
                if (val is Matrix4x4) { L(ind + tn + " " + f.Name + " = " + val.ToString().Replace("\n", " | ")); continue; }
                if (val is string || val.GetType().IsPrimitive || val is Vector2 || val is Vector3 || val is Vector4 || val is Vector3d || val is Color || val.GetType().IsEnum)
                { L(ind + tn + " " + f.Name + " = " + val); continue; }
                if (val is UnityEngine.Object && !(val is ScriptableObject)) { L(ind + tn + " " + f.Name + " = (" + ((UnityEngine.Object)val).name + ")"); continue; }
                if (val is IList) { L(ind + tn + " " + f.Name + " count " + ((IList)val).Count); continue; }
                string ns = val.GetType().Namespace ?? "";
                if (ns.StartsWith("Atmosphere") || ns.StartsWith("Utils") || ns.StartsWith("ShaderLoader") || ns.Length == 0 || val.GetType().Assembly == o.GetType().Assembly)
                {
                    L(ind + tn + " " + f.Name + " {");
                    DumpObject(val, ind + "  ", depth + 1);
                    L(ind + "}");
                }
                else L(ind + tn + " " + f.Name + " = " + val);
            }
        }
    }
}
