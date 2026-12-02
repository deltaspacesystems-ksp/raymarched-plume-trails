using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

// AUTOMATED IN-GAME TEST (developer tool, never shipped with the mod).
// Active only when GameData/PlumeAutoTest/RUN exists; the file is deleted at once, so the next normal start of KSP is untouched.
// RUN holds key = value lines: save, craft, site, out (folder for the screenshots), script (the name of a scenario below).
// Main menu -> loads the save -> space centre -> launches the craft -> flies the scenario, taking screenshots -> quits KSP.
namespace PlumeAutoTest
{
    public static class AT
    {
        public static bool Active;
        public static bool Done;
        public static int Attempt;          // a launch that the physics blew up on the pad is reverted and flown again (3 tries)
        public static bool Retry;
        public static Dictionary<string, string> Cfg = new Dictionary<string, string>();
        public static string Out = "";
        private static StreamWriter log;

        public static string Get(string k, string d) { string v; return Cfg.TryGetValue(k, out v) ? v : d; }

        public static void Log(string s)
        {
            string line = string.Format("[{0:F1}] {1}", Time.realtimeSinceStartup, s);
            Debug.Log("[AutoTest] " + s);
            try { if (log == null && Out.Length > 0) log = new StreamWriter(Path.Combine(Out, "autotest.log"), true); if (log != null) { log.WriteLine(line); log.Flush(); } } catch (Exception) { }
        }

        public static void Shot(string name)
        {
            string p = Path.Combine(Out, name + ".png");
            ScreenCapture.CaptureScreenshot(p);
            Log("shot " + name);
        }

        public static void Init()
        {
            if (Active || Done) return;
            string dir = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/PlumeAutoTest");
            string run = Path.Combine(dir, "RUN");
            if (!File.Exists(run)) return;
            foreach (string l in File.ReadAllLines(run))
            {
                int i = l.IndexOf('=');
                if (i > 0) Cfg[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            File.Delete(run);
            Out = Get("out", Path.Combine(KSPUtil.ApplicationRootPath, "autotest"));
            Directory.CreateDirectory(Out);
            Active = true;
            Log("autotest armed: " + string.Join(", ", new List<string>(Cfg.Keys).ToArray()));
        }
    }

    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public class AutoTestMenu : MonoBehaviour
    {
        private IEnumerator Start()
        {
            AT.Init();
            if (!AT.Active || AT.Done) yield break;
            yield return new WaitForSeconds(5f);
            string save = AT.Get("save", "plumeautotest");
            Game game = GamePersistence.LoadGame("persistent", save, true, false);
            if (game == null) { AT.Log("cannot load save " + save); AT.Done = true; yield break; }
            HighLogic.SaveFolder = save;
            HighLogic.CurrentGame = game;
            AT.Log("save loaded, starting the game");
            game.Start();
        }
    }

    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class AutoTestKsc : MonoBehaviour
    {
        private static bool launched;
        private IEnumerator Start()
        {
            if (!AT.Active || launched) yield break;
            launched = true;
            yield return new WaitForSeconds(4f);
            string save = HighLogic.SaveFolder;
            string craft = Path.Combine(KSPUtil.ApplicationRootPath, "saves/" + save + "/Ships/VAB/" + AT.Get("craft", "SLS Block 1") + ".craft");
            if (!File.Exists(craft)) { AT.Log("no craft " + craft); yield break; }
            ConfigNode cn = ConfigNode.Load(craft);
            VesselCrewManifest crew = VesselCrewManifest.FromConfigNode(cn);
            AT.Log("launching " + craft + " from " + AT.Get("site", "LaunchPad"));
            FlightDriver.StartWithNewLaunch(craft, HighLogic.CurrentGame.flagURL, AT.Get("site", "LaunchPad"), crew);
        }
    }

    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class AutoTestFlight : MonoBehaviour
    {
        private float pitchInput, yawInput;
        private Vessel flyVessel;

        private IEnumerator Start()
        {
            if (!AT.Active || AT.Done) yield break;
            AT.Done = true;
            float t0 = Time.time;
            while ((FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel.packed || !FlightGlobals.ready) && Time.time - t0 < 120f) yield return null;
            Vessel v = FlightGlobals.ActiveVessel;
            if (v == null) { AT.Log("no vessel"); Quit(); yield break; }
            AT.Log("in flight: " + v.vesselName + " at " + v.mainBody.name + " lat " + v.latitude.ToString("F3") + " lon " + v.longitude.ToString("F3"));
            yield return new WaitForSeconds(8f);           // the statics, the terrain and the mods settle
            string script = AT.Get("script", "launch");
            flyVessel = v;
            if (script != "diag") v.OnFlyByWire += Fly;
            if (script == "evecal")
            {
                yield return new WaitForSeconds(float.Parse(AT.Get("diagWait", "20")));
                try { EnvDiag.Dump(Path.Combine(AT.Out, "envdiag_pad.txt")); } catch (Exception e) { AT.Log("diag failed: " + e); }
                yield return StartCoroutine(EveCal(v));
                Quit();
                yield break;
            }
            if (script == "diag")
            {
                // let the clouds, the light volume and the shadows settle, dump, then once more after the camera moved
                yield return new WaitForSeconds(float.Parse(AT.Get("diagWait", "20")));
                try { EnvDiag.Dump(Path.Combine(AT.Out, "envdiag_pad.txt")); AT.Log("diag written"); } catch (Exception e) { AT.Log("diag failed: " + e); }
                yield return new WaitForEndOfFrame();
                AT.Shot("diag_pad");
                Quit();
                yield break;
            }
            if (script == "launch") yield return StartCoroutine(Launch(v));
            if (AT.Retry)
            {
                AT.Retry = false;
                if (AT.Attempt < 3)
                {
                    AT.Log("the vessel broke up at liftoff (attempt " + AT.Attempt + "): revert to launch");
                    v.OnFlyByWire -= Fly;
                    AT.Done = false;
                    FlightDriver.RevertToLaunch();
                    yield break;
                }
                AT.Log("broke up 3 times: giving up");
            }
            else if (script == "ui") yield return StartCoroutine(UiOnly());
            Quit();
        }

        // CALIBRATION of the mapping of EVE's light volume: the camera high above the pad looking down (cloud shadows on the terrain), one picture as it is,
        // then one with the overlay of the cloud light our shader computes at the ground, for each variant of the axes
        private IEnumerator EveCal(Vessel v)
        {
            GameEvents.onHideUI.Fire();
            Type ct = null;
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { ct = a.GetType("RaymarchedPlumeTrails.CapsuleTrail"); if (ct != null) break; }
            Shader sh = ct != null ? ct.GetField("TrailShader").GetValue(null) as Shader : null;
            if (sh == null) { AT.Log("no trail shader"); yield break; }
            Material m = new Material(sh);
            Mesh quad = new Mesh();
            quad.vertices = new Vector3[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0) };
            quad.triangles = new int[] { 0, 2, 1, 2, 3, 1 };
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            float[] dists = { float.Parse(AT.Get("calDist", "9000")), float.Parse(AT.Get("calDist2", "25000")) };
            for (int di = 0; di < dists.Length; di++)
            {
                Cam(dists[di], 0f, 88f);
                yield return new WaitForSeconds(6f);         // the light volume follows the camera: let it settle
                AT.Log("light volume tex: " + (Shader.GetGlobalTexture("directLightVolume") != null) + ", inner " + Shader.GetGlobalFloat("innerLightVolumeRadius") + " outer " + Shader.GetGlobalFloat("outerLightVolumeRadius") + " zclamp " + Shader.GetGlobalVector("lightVolumeZClamp") + " planet radius " + v.mainBody.Radius);
                AT.Shot(string.Format("cal{0}_ref", di));
                yield return new WaitForSeconds(0.5f);
                Camera cam = Camera.main;
                UnityEngine.Rendering.CommandBuffer cb = new UnityEngine.Rendering.CommandBuffer { name = "eve calibration" };
                cam.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterEverything, cb);
                for (int mv = 0; mv < 16; mv++)
                {
                    Vector3 pc = v.mainBody.position;
                    m.SetVector("_TrEve", new Vector4(1f, pc.x, pc.y, pc.z));
                    m.SetVector("_TrEveMap", new Vector4(mv & 1, (mv >> 1) & 1, (mv >> 2) & 1, (mv >> 3) & 1));
                    m.SetVector("_TrEveCalib", new Vector4((float)(v.mainBody.Radius + Math.Max(0.0, v.terrainAltitude)), 0f, 0f, 0f));
                    cb.Clear();
                    cb.DrawMesh(quad, Matrix4x4.identity, m, 0, 2);
                    yield return new WaitForSeconds(0.3f);
                    AT.Shot(string.Format("cal{0}_v{1:00}", di, mv));
                    yield return new WaitForSeconds(0.2f);
                }
                cam.RemoveCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterEverything, cb);
            }
        }

        private void Fly(FlightCtrlState s)
        {
            s.mainThrottle = 1f;
            if (pitchInput != 0f) s.pitch = pitchInput;
            if (yawInput != 0f) s.yaw = yawInput;
        }

        private static void Cam(float dist, float hdgDeg, float pitchDeg)
        {
            FlightCamera fc = FlightCamera.fetch;
            if (fc == null) return;
            fc.SetDistance(dist);
            fc.camHdg = hdgDeg * Mathf.Deg2Rad;
            fc.camPitch = pitchDeg * Mathf.Deg2Rad;
        }

        private IEnumerator ShotAt(string name, float dist, float hdg, float pitch)
        {
            Cam(dist, hdg, pitch);
            yield return new WaitForSeconds(0.6f);
            AT.Shot(name);
            yield return new WaitForEndOfFrame();
        }

        private IEnumerator Launch(Vessel v)
        {
            GameEvents.onHideUI.Fire();
            v.ActionGroups.SetGroup(KSPActionGroup.SAS, true);
            yield return ShotAt("00_pad", 220f, 30f, 8f);
            AT.Log("stage 1");
            StageManager.ActivateNextStage();
            yield return new WaitForSeconds(5f);
            yield return ShotAt("01_ignition", 220f, 30f, 8f);
            AT.Log("stage 2 (liftoff)");
            StageManager.ActivateNextStage();
            float tl = Time.time;
            int parts0 = v.parts.Count;
            string[] plan = AT.Get("plan", "3:pad_close:160:30:5,7:climb:260:60:-5,12:climb_far:600:120:10,20:side:900:200:0,28:below:700:20:-40,40:turn_start:500:90:5,52:turn:600:120:0,62:turn_far:1500:150:10,75:trail_long:3000:200:15,90:trail_up:2500:300:-30").Split(',');
            float turnAt = float.Parse(AT.Get("turnAt", "36")), turnFor = float.Parse(AT.Get("turnFor", "14"));
            int pi = 0;
            bool uiDone = false;
            while (pi < plan.Length)
            {
                float t = Time.time - tl;
                if (t < 15f && (FlightGlobals.ActiveVessel != v || v.parts.Count < parts0 * 0.7f))
                {
                    AT.Attempt++; AT.Retry = true;
                    AT.Shot(string.Format("broke_up_{0}", AT.Attempt));
                    yield break;
                }
                // the pitch-over (a hard one: to see the plume curl)
                if (t >= turnAt && t < turnAt + turnFor) { if (pitchInput == 0f) { v.ActionGroups.SetGroup(KSPActionGroup.SAS, false); AT.Log("pitch over"); } pitchInput = float.Parse(AT.Get("turnPitch", "0.6")); }
                else if (t >= turnAt + turnFor && pitchInput != 0f) { pitchInput = 0f; v.ActionGroups.SetGroup(KSPActionGroup.SAS, true); AT.Log("pitch over done"); }
                string[] p = plan[pi].Split(':');
                if (t >= float.Parse(p[0]))
                {
                    yield return ShotAt(string.Format("{0:00}_{1}_t{2:F0}", pi + 2, p[1], t), float.Parse(p[2]), float.Parse(p[3]), float.Parse(p[4]));
                    AT.Log(string.Format("  alt {0:F0} m, speed {1:F0} m/s", v.altitude, v.srfSpeed));
                    pi++;
                }
                if (!uiDone && AT.Get("ui", "1") == "1" && t > 45f) { uiDone = true; yield return StartCoroutine(UiShots()); GameEvents.onHideUI.Fire(); }
                yield return null;
            }
        }

        private IEnumerator UiOnly()
        {
            yield return StartCoroutine(UiShots());
        }

        // the settings window: simple, advanced (two tabs), through reflection (no reference to the mod)
        private IEnumerator UiShots()
        {
            GameEvents.onShowUI.Fire();
            Type ui = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) { ui = a.GetType("RaymarchedPlumeTrails.ModToggleUI"); if (ui != null) break; }
            if (ui == null) { AT.Log("no ModToggleUI"); yield break; }
            UnityEngine.Object inst = FindObjectOfType(ui);
            BindingFlags bf = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            FieldInfo show = ui.GetField("showWindow", bf), adv = ui.GetField("advanced", bf), tab = ui.GetField("tab", bf);
            if (inst == null || show == null) { AT.Log("ModToggleUI not found in the scene"); yield break; }
            show.SetValue(inst, true);
            if (adv != null) adv.SetValue(null, false);
            yield return new WaitForSeconds(0.8f);
            AT.Shot("ui_simple");
            if (adv != null) adv.SetValue(null, true);
            FieldInfo rect = ui.GetField("windowRectStatic", bf);
            if (rect != null) { Rect r = (Rect)rect.GetValue(null); r.width = 860f; rect.SetValue(null, r); }
            if (tab != null) tab.SetValue(null, 8);
            yield return new WaitForSeconds(0.8f);
            AT.Shot("ui_advanced_trail");
            if (tab != null) tab.SetValue(null, 0);
            yield return new WaitForSeconds(0.8f);
            AT.Shot("ui_advanced_general");
            if (adv != null) adv.SetValue(null, false);
            if (rect != null) { Rect r = (Rect)rect.GetValue(null); r.width = 600f; rect.SetValue(null, r); }
            show.SetValue(inst, false);
        }

        private void Quit()
        {
            AT.Log("done, quitting");
            if (flyVessel != null) flyVessel.OnFlyByWire -= Fly;
            if (AT.Get("quit", "1") == "1") Application.Quit();
        }
    }
}
