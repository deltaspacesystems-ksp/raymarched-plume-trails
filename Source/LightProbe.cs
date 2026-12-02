using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // THE LIGHT MEASUREMENT (Ctrl+Shift+L, or the button in the trail settings). One request writes to PluginData/light_probe:
    //   - what EVE's light volume holds on a vertical line from the ground to 20 km, along the trail and at the camera,
    //   - a grid of places on the screen: the same values NEXT TO THE CLOUD SHADOW EVE ITSELF DRAWS THERE (EVE keeps it in "EVEScreenSpaceShadows",
    //     without the shadows of terrain and buildings), so that the unit of the values can be read from EVE instead of guessed,
    //   - the light of the scene (sun, ambient, Deferred's settings) and the colours the trail is lit with now,
    //   - a screenshot of the same moment.
    // It changes nothing in the picture. Pass "LightProbe" of TrailCapsules reads the volume with the same code the smoke uses.
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class LightProbe : MonoBehaviour
    {
        private const int Pass = 4, Modes = 4, MaxPoints = 64, GridW = 96, GridH = 54, TrailSamples = 40, WaitFrames = 30;
        private static readonly float[] ColumnAltitudes = { 100, 250, 500, 750, 1000, 1500, 2000, 2500, 3000, 4000, 5000, 6000, 8000, 10000, 12000, 15000, 20000 };
        private static bool requested;

        public static void Request() { requested = true; }

        private Material material;
        private Mesh quad;
        private CommandBuffer cb;
        private Camera probeCamera;
        private Light sun;
        private LightProbeHook hook;
        private RenderTexture eveAlone;
        private Material eveAloneMaterial;
        private readonly RenderTexture[] grid = new RenderTexture[Modes];
        private bool attached, rendered, running;
        private int startFrame;
        private string stem;
        private StringBuilder file;
        private readonly MaterialPropertyBlock[] blocks = new MaterialPropertyBlock[Modes];

        private static string F(double v) { return v.ToString("G7", CultureInfo.InvariantCulture); }
        private static string F(Color c) { return F(c.r) + "," + F(c.g) + "," + F(c.b); }

        private void Meta(string key, string value) { file.Append("meta,").Append(key).Append(',').Append(value).Append('\n'); }

        private static void Say(string text)
        {
            Debug.Log("[PlumeTrails] light probe: " + text);
            ScreenMessages.PostScreenMessage("Plume Trails: light measurement: " + text, 5f, ScreenMessageStyle.UPPER_CENTER);
        }

        private void LateUpdate()
        {
            try
            {
                if (running)
                {
                    if (rendered || Time.frameCount > startFrame + WaitFrames) Finish();
                }
                else if (requested)
                {
                    requested = false;
                    Begin();
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[PlumeTrails] light probe: " + e);
                Say("FAILED (see the log)");
                CleanUp();
            }
        }

        private void Begin()
        {
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (vessel == null || CapsuleTrail.TrailShader == null) { Say("not available (no vessel or the shaders are not loaded)"); return; }
            if (Shader.GetGlobalTexture("directLightVolume") == null) { Say("EVE's light volume is not there (no volumetric clouds here)"); return; }
            material = new Material(CapsuleTrail.TrailShader);
            if (material.passCount <= Pass) { Say("the bundle is older than the DLL: no measurement pass"); CleanUp(); return; }
            probeCamera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            sun = Sun.Instance != null ? Sun.Instance.GetComponent<Light>() : null;
            if (probeCamera == null || sun == null) { Say("no camera or no sun light"); CleanUp(); return; }

            CelestialBody body = vessel.mainBody;
            Vector3 centre = body.position;
            Vector3 toSun = -sun.transform.forward;
            Vector3 cameraPosition = probeCamera.transform.position;
            material.SetVector("_TrEve", new Vector4(1f, centre.x, centre.y, centre.z));        // strength 1: the raw mapping, whatever the slider says
            int variant = SmokeTuning.NewTrailEveMapVariant;
            material.SetVector("_TrEveMap", new Vector4(variant & 1, (variant >> 1) & 1, (variant >> 2) & 1, (variant >> 3) & 1));
            material.SetVector("_TrProbeSun", new Vector4(toSun.x, toSun.y, toSun.z, (float)body.Radius));
            material.SetVector("_TrProbeCam", cameraPosition);

            string dir = Path.Combine(Path.GetDirectoryName(SmokeTuningConfig.FilePath), "light_probe");
            Directory.CreateDirectory(dir);
            stem = Path.Combine(dir, "light_" + DateTime.Now.ToString("MMdd_HHmmss", CultureInfo.InvariantCulture));
            file = new StringBuilder(1 << 20);
            WriteScene(vessel, body, toSun, cameraPosition, variant);
            Meta("planetCentre", F(centre.x) + "," + F(centre.y) + "," + F(centre.z));
            Meta("toSun", F(toSun.x) + "," + F(toSun.y) + "," + F(toSun.z));
            Matrix4x4 toVolume = Shader.GetGlobalMatrix("worldToParaboloid");
            StringBuilder matrix = new StringBuilder();
            for (int i = 0; i < 16; i++) matrix.Append(i > 0 ? "," : "").Append(toVolume[i / 4, i % 4].ToString("R", CultureInfo.InvariantCulture));
            Meta("worldToParaboloidRows", matrix.ToString());
            SaveVolume();
            MeasurePoints(vessel, body, cameraPosition);
            eveAlone = NewTarget(GridW, GridH);

            // the grid: drawn on the sun light right after EVE's own shadow pass. EVE puts its buffers on the light before each camera culls (OnPreCull of its
            // component on the camera). Unity takes the light's buffers at culling (added at onPreRender ours never ran), so ours goes on in OnPreCull of a
            // component added to the camera now: after EVE's, so it runs after theirs. It is taken off again when the camera is done
            for (int m = 0; m < Modes; m++)
            {
                grid[m] = NewTarget(GridW, GridH);
                RenderTexture keep = RenderTexture.active;
                RenderTexture.active = grid[m];
                GL.Clear(false, true, new Color(-2f, -2f, -2f, -2f));           // -2 stays when the sun's shadow step never ran
                RenderTexture.active = keep;
            }
            quad = new Mesh();
            quad.vertices = new Vector3[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 1, 0) };
            quad.triangles = new int[] { 0, 2, 1, 2, 3, 1 };
            quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            cb = new CommandBuffer { name = "RaymarchedPlumeTrails light measurement" };
            rendered = false;
            running = true;
            startFrame = Time.frameCount;
            hook = probeCamera.gameObject.AddComponent<LightProbeHook>();
            hook.owner = this;
            ScreenCapture.CaptureScreenshot(stem + ".png");
        }

        private static RenderTexture NewTarget(int w, int h)
        {
            RenderTexture rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            rt.Create();
            return rt;
        }

        private static Color[] Read(RenderTexture rt)
        {
            RenderTexture keep = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D copy = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
            copy.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            copy.Apply(false);
            RenderTexture.active = keep;
            Color[] pixels = copy.GetPixels();
            Destroy(copy);
            return pixels;
        }

        private void WriteScene(Vessel vessel, CelestialBody body, Vector3 toSun, Vector3 cameraPosition, int variant)
        {
            Vector3 up = ((Vector3)vessel.GetWorldPos3D() - (Vector3)body.position).normalized;
            Meta("body", body.bodyName + ",radius," + F(body.Radius));
            Meta("vessel", "altitude," + F(vessel.altitude) + ",terrain," + F(vessel.terrainAltitude));
            Meta("camera", "altitude," + F(body.GetAltitude(cameraPosition)) + ",name," + probeCamera.name + ",path," + probeCamera.actualRenderingPath + ",hdr," + probeCamera.allowHDR);
            Meta("sunElevationDeg", F(Math.Asin(Mathf.Clamp(Vector3.Dot(up, toSun), -1f, 1f)) * 180.0 / Math.PI));
            Meta("colorSpace", QualitySettings.activeColorSpace.ToString());
            Meta("sunLight", sun.name + ",color," + F(sun.color) + ",intensity," + F(sun.intensity) + ",shadows," + sun.shadows);
            foreach (Light light in FindObjectsOfType<Light>())
                if (light.type == LightType.Directional && light.isActiveAndEnabled)
                    Meta("directional", light.name + ",color," + F(light.color) + ",intensity," + F(light.intensity) + ",mask," + light.cullingMask);

            Meta("ambientMode", RenderSettings.ambientMode + ",intensity," + F(RenderSettings.ambientIntensity));
            Meta("ambientLight", F(RenderSettings.ambientLight));
            Meta("ambientSkyEquatorGround", F(RenderSettings.ambientSkyColor) + "," + F(RenderSettings.ambientEquatorColor) + "," + F(RenderSettings.ambientGroundColor));
            Vector3 side = Vector3.ProjectOnPlane(toSun, up).normalized;
            Vector3[] directions = { up, -up, side, -side };
            Color[] probe = new Color[directions.Length];
            RenderSettings.ambientProbe.Evaluate(directions, probe);
            Meta("ambientProbeUpDownSunAway", F(probe[0]) + "," + F(probe[1]) + "," + F(probe[2]) + "," + F(probe[3]));
            Meta("deferredAmbient", "brightness," + F(Shader.GetGlobalFloat("deferredAmbientBrightness")) + ",tint," + F(Shader.GetGlobalFloat("deferredAmbientTint")));

            Color sunRaw, sky, ground;
            CapsuleTrail.Instance.LightColours(out sunRaw, out sky, out ground);
            Meta("trailColoursSunSkyGround", F(sunRaw) + "," + F(sky) + "," + F(ground));
            Meta("trailSettings", "physical," + SmokeTuning.NewTrailPhysicalLight + ",sunBright," + F(SmokeTuning.NewTrailSunBright) + ",skyBright," + F(SmokeTuning.NewTrailSkyBright)
                + ",cloudShadow," + SmokeTuning.NewTrailCloudShadow + ",cloudStrength," + F(SmokeTuning.NewTrailCloudShadowStrength) + ",variant," + variant);

            float radius = (float)body.Radius;
            Meta("eveShellAltitudes", "base," + F(Shader.GetGlobalFloat("innerLightVolumeRadius") - radius) + ",top," + F(Shader.GetGlobalFloat("outerLightVolumeRadius") - radius));
            Vector4 paraboloid = Shader.GetGlobalVector("paraboloidPosition");
            Meta("eveVolumeOriginAltitude", F(((Vector3)paraboloid - (Vector3)body.position).magnitude - radius));
            Vector4 size = Shader.GetGlobalVector("lightVolumeDimensions"), zd = Shader.GetGlobalVector("lightVolumeZClamp"), za = Shader.GetGlobalVector("ambientVolumeZClamp");
            Meta("eveVolume", "size," + F(size.x) + "," + F(size.y) + "," + F(size.z) + ",directZ," + F(zd.x) + "," + F(zd.y) + ",ambientZ," + F(za.x) + "," + F(za.y));
        }

        private void MeasurePoints(Vessel vessel, CelestialBody body, Vector3 cameraPosition)
        {
            List<Vector4> points = new List<Vector4>(MaxPoints);
            List<string> names = new List<string>(MaxPoints);
            Vector3 centre = body.position;
            Vector3 up = ((Vector3)vessel.GetWorldPos3D() - centre).normalized;
            points.Add(centre + up * (float)(body.Radius + Math.Max(vessel.terrainAltitude, 0.0) + 5.0));
            names.Add("column,ground");
            foreach (float altitude in ColumnAltitudes) { points.Add(centre + up * (float)(body.Radius + altitude)); names.Add("column," + F(altitude)); }
            points.Add(cameraPosition);
            names.Add("camera,0");
            Vector3[] trail = new Vector3[TrailSamples];
            float[] ages = new float[TrailSamples];
            int count = CapsuleTrail.Instance.SampleNodes(body, trail, ages);
            for (int i = 0; i < count && points.Count < MaxPoints; i++) { points.Add(trail[i]); names.Add("trail,age " + F(ages[i])); }

            Vector4[] array = new Vector4[MaxPoints];
            points.CopyTo(array);
            material.SetVectorArray("_TrProbePoints", array);
            material.SetVector("_TrProbeSize", new Vector4(MaxPoints, 1f, 0f, 0f));
            material.SetFloat("_TrProbeGrid", 0f);
            Color[][] result = new Color[Modes][];
            for (int m = 0; m < Modes; m++)
            {
                RenderTexture rt = NewTarget(MaxPoints, 1);
                material.SetFloat("_TrProbeMode", m);
                Graphics.Blit(null, rt, material, Pass);
                result[m] = Read(rt);
                rt.Release();
                Destroy(rt);
            }

            file.Append("columns,point,kind,label,altitude,distance,odDirect,odAmbientSame,odAmbientUp,cover,shellHeight,smokeCloudLight,x,y,z\n");
            StringBuilder log = new StringBuilder("column (altitude: direct / ambient above / light on the smoke):");
            for (int i = 0; i < points.Count; i++)
            {
                Color a = result[0][i], b = result[1][i], c = result[2][i];
                file.Append("point,").Append(names[i]).Append(',').Append(F(c.a)).Append(',').Append(F(c.b)).Append(',').Append(F(a.r)).Append(',').Append(F(a.g)).Append(',')
                    .Append(F(a.b)).Append(',').Append(F(a.a)).Append(',').Append(F(b.b)).Append(',').Append(F(b.a)).Append(',').Append(P(result[3][i])).Append('\n');
                if (names[i].StartsWith("column")) log.Append(" | ").Append(c.a.ToString("F0")).Append(" m: ").Append(a.r.ToString("F4")).Append(" / ").Append(a.b.ToString("F4")).Append(" / ").Append(b.a.ToString("F2"));
            }
            Debug.Log("[PlumeTrails] light probe: " + log);
        }

        private static string P(Color place) { return F(place.r) + "," + F(place.g) + "," + F(place.b); }

        // EVE'S OWN SHADOW FROM ITS LIGHT VOLUME ALONE: on the screen it is mixed with sharp shadows of the 2D cloud layers, which hides what a value of the
        // volume means. A COPY of the material EVE draws that part with (taken now, with this frame's values; EVE's own is left as it is), the mixing
        // switched off, is drawn into our own white picture. Read by reflection: without EVE, or with another version of it, the column stays 1.
        private void AddEveAlone()
        {
            cb.SetRenderTarget(eveAlone);
            cb.ClearRenderTarget(false, true, Color.white);
            string state = "not found";
            try
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                foreach (AssemblyLoader.LoadedAssembly a in AssemblyLoader.loadedAssemblies)
                {
                    Type type = a.assembly.GetType("Atmosphere.ScreenSpaceShadowsManager");
                    if (type == null) continue;
                    object manager = type.GetField("instance", any).GetValue(null);
                    Material theirs = manager == null ? null : type.GetField("lightVolumeShadowMaterial", any).GetValue(manager) as Material;
                    System.Collections.ICollection flat = manager == null ? null : type.GetField("cloud2DShadowMaterials", any).GetValue(manager) as System.Collections.ICollection;
                    if (theirs == null) break;
                    if (eveAloneMaterial != null) Destroy(eveAloneMaterial);
                    eveAloneMaterial = new Material(theirs);
                    eveAloneMaterial.SetInt("BlendBetween2DShadowsAndLightVolume", 0);
                    cb.Blit(null, eveAlone, eveAloneMaterial);
                    state = "drawn,2D cloud shadow layers," + (flat == null ? -1 : flat.Count);
                    break;
                }
            }
            catch (Exception e) { state = "failed: " + e.Message.Replace(',', ';'); }
            Meta("eveVolumeShadowAlone", state);
        }

        // the light volume itself (raw half floats, slice after slice), written next to the measurement when the GPU has handed it over
        private void SaveVolume()
        {
            RenderTexture volume = Shader.GetGlobalTexture("directLightVolume") as RenderTexture;
            if (volume == null) { Meta("volumeFile", "none"); return; }
            string path = stem + "_volume_" + volume.width + "x" + volume.height + "x" + volume.volumeDepth + "_" + volume.format + ".raw";
            Meta("volumeFile", Path.GetFileName(path));
            AsyncGPUReadback.Request(volume, 0, 0, volume.width, 0, volume.height, 0, volume.volumeDepth, request =>
            {
                try
                {
                    if (request.hasError) { Debug.LogWarning("[PlumeTrails] light probe: the volume could not be read back"); return; }
                    using (FileStream stream = new FileStream(path, FileMode.Create))
                        for (int layer = 0; layer < request.layerCount; layer++)
                        {
                            byte[] bytes = request.GetData<byte>(layer).ToArray();
                            stream.Write(bytes, 0, bytes.Length);
                        }
                }
                catch (Exception e) { Debug.LogWarning("[PlumeTrails] light probe: the volume was not written: " + e.Message); }
            });
        }

        internal void BeforeCamera(Camera camera)
        {
            if (!running || attached || rendered || camera != probeCamera) return;
            Matrix4x4 viewProjection = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix;
            cb.Clear();
            for (int m = 0; m < Modes; m++)
            {
                if (blocks[m] == null) blocks[m] = new MaterialPropertyBlock();
                blocks[m].SetFloat("_TrProbeMode", m);
                blocks[m].SetFloat("_TrProbeGrid", 1f);
                blocks[m].SetVector("_TrProbeSize", new Vector4(GridW, GridH, 0f, 0f));
                blocks[m].SetMatrix("_TrProbeInvVP", viewProjection.inverse);
                cb.SetRenderTarget(grid[m]);
                cb.DrawMesh(quad, Matrix4x4.identity, material, 0, Pass, blocks[m]);
            }
            AddEveAlone();
            sun.AddCommandBuffer(LightEvent.AfterScreenspaceMask, cb);
            attached = true;
            StringBuilder order = new StringBuilder();
            foreach (CommandBuffer on in sun.GetCommandBuffers(LightEvent.AfterScreenspaceMask)) order.Append('[').Append(on.name.Replace(',', ';')).Append(']');
            Meta("sunShadowMaskBuffers", order.ToString());
        }

        internal void AfterCamera(Camera camera)
        {
            if (!attached || camera != probeCamera) return;
            sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, cb);
            attached = false;
            rendered = true;
        }

        private void Finish()
        {
            Color[][] result = new Color[Modes][];
            for (int m = 0; m < Modes; m++) result[m] = Read(grid[m]);
            file.Append("columns,grid,index,u,v,altitude,distance,odDirect,odAmbientSame,odAmbientUp,cover,shellHeight,smokeCloudLight,eveShadow,eveShadowFlipped,x,y,z,eveVolumeAlone,eveVolumeAloneMirrored\n");
            Color[] alone = Read(eveAlone);
            int ground = 0, never = 0;
            double lowest = double.MaxValue, highest = double.MinValue, eveMin = 2.0, eveMax = -2.0;
            for (int i = 0; i < GridW * GridH; i++)
            {
                Color a = result[0][i], b = result[1][i], c = result[2][i];
                if (c.b == -2f) { never++; continue; }
                if (c.b < 0f) continue;                                          // the sky
                ground++;
                lowest = Math.Min(lowest, c.a); highest = Math.Max(highest, c.a);
                eveMin = Math.Min(eveMin, b.r); eveMax = Math.Max(eveMax, b.r);
                file.Append("grid,").Append(i).Append(',').Append(F(c.r)).Append(',').Append(F(c.g)).Append(',').Append(F(c.a)).Append(',').Append(F(c.b)).Append(',')
                    .Append(F(a.r)).Append(',').Append(F(a.g)).Append(',').Append(F(a.b)).Append(',').Append(F(a.a)).Append(',').Append(F(b.b)).Append(',').Append(F(b.a)).Append(',')
                    .Append(F(b.r)).Append(',').Append(F(b.g)).Append(',').Append(P(result[3][i])).Append(',')
                    .Append(F(alone[i].r)).Append(',').Append(F(alone[(GridH - 1 - i / GridW) * GridW + i % GridW].r)).Append('\n');
            }
            File.WriteAllText(stem + ".csv", file.ToString());
            string summary;
            if (never == GridW * GridH) summary = "saved, but WITHOUT the ground samples (the sun's shadow step did not run: are shadows on?)";
            else if (ground == 0) summary = "saved, but no ground on the screen: look down at the ground and measure again";
            else summary = string.Format(CultureInfo.InvariantCulture, "saved, {0} ground samples (altitude {1:F0}..{2:F0} m, EVE shadow {3:F2}..{4:F2})", ground, lowest, highest, eveMin, eveMax);
            Say(summary);
            Debug.Log("[PlumeTrails] light probe: file " + stem + ".csv");
            CleanUp();
        }

        private void CleanUp()
        {
            if (hook != null) { Destroy(hook); hook = null; }
            if (attached && sun != null && cb != null) sun.RemoveCommandBuffer(LightEvent.AfterScreenspaceMask, cb);
            attached = rendered = running = false;
            if (cb != null) { cb.Release(); cb = null; }
            for (int m = 0; m < Modes; m++)
                if (grid[m] != null) { grid[m].Release(); Destroy(grid[m]); grid[m] = null; }
            if (quad != null) { Destroy(quad); quad = null; }
            if (material != null) { Destroy(material); material = null; }
            if (eveAlone != null) { eveAlone.Release(); Destroy(eveAlone); eveAlone = null; }
            if (eveAloneMaterial != null) { Destroy(eveAloneMaterial); eveAloneMaterial = null; }
            file = null;
        }

        private void OnDestroy() { CleanUp(); }
    }

    // sits on the flight camera only while a light measurement runs
    internal class LightProbeHook : MonoBehaviour
    {
        internal LightProbe owner;
        private void OnPreCull() { if (owner != null) owner.BeforeCamera(GetComponent<Camera>()); }
        private void OnPostRender() { if (owner != null) owner.AfterCamera(GetComponent<Camera>()); }
    }
}
