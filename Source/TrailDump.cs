using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // THE TRAIL DUMP, for finding rendering bugs: on request ONE frame's trail geometry (every capsule that goes to the GPU), the nodes behind it, the history of the
    // chains (why each one ended) and a screenshot of the same moment are written to PluginData. Holes that are in the file are made by the CPU, holes that are not are
    // made by the shader. All positions are in the trail frame (body-fixed, relative to the anchor), like the buffers of the shader.
    internal static class TrailDump
    {
        private const int MaxEvents = 800;
        private static readonly Queue<string> events = new Queue<string>();
        private static StringBuilder frame;          // not null while the requested frame is being collected
        private static bool requested;

        public static void Request() { requested = true; }

        public static void Event(string text)
        {
            if (events.Count >= MaxEvents) events.Dequeue();
            events.Enqueue(F(Time.time) + "," + text);
        }

        public static bool Collecting { get { return frame != null; } }

        public static void BeginFrame()
        {
            frame = requested ? new StringBuilder(1 << 18) : null;
            requested = false;
        }

        private static string F(float v) { return v.ToString("F3", CultureInfo.InvariantCulture); }
        private static string F(Vector3 v) { return F(v.x) + "," + F(v.y) + "," + F(v.z); }

        // kind: body (between two nodes), link (newest node to the emission point), root (inside the flame)
        public static void Segment(string kind, int chain, string phase, float olderAge, float newerAge, Vector3 a, float ra, Vector3 b, float rb, float fadeA, float fadeB, float density)
        {
            if (frame == null) return;
            frame.Append("seg,").Append(kind).Append(',').Append(chain).Append(',').Append(phase).Append(',').Append(F(olderAge)).Append(',').Append(F(newerAge)).Append(',')
                 .Append(F(a)).Append(',').Append(F(ra)).Append(',').Append(F(b)).Append(',').Append(F(rb)).Append(',').Append(F(fadeA)).Append(',').Append(F(fadeB)).Append(',')
                 .Append(F(density)).Append('\n');
        }

        public static void Node(int chain, string phase, float age, float window, float startRadius, float push, Vector3 born)
        {
            if (frame == null) return;
            frame.Append("node,").Append(chain).Append(',').Append(phase).Append(',').Append(F(age)).Append(',').Append(F(window)).Append(',').Append(F(startRadius)).Append(',')
                 .Append(F(push)).Append(',').Append(F(born)).Append('\n');
        }

        public static void EndFrame(Vector3 cameraInTrail, Vector3 cameraForward, Vector3 cameraUp, float verticalFov, int segments, int nodes)
        {
            if (frame == null) return;
            try
            {
                string dir = Path.GetDirectoryName(SmokeTuningConfig.FilePath);
                Directory.CreateDirectory(dir);
                string stem = Path.Combine(dir, "trail_dump_" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture));
                StringBuilder file = new StringBuilder(frame.Length + (1 << 16));
                file.Append("header,time=").Append(F(Time.time)).Append(",segments=").Append(segments).Append(",nodes=").Append(nodes)
                    .Append(",push=").Append(F(SmokeTuning.NewTrailJetPush)).Append(",merge=").Append(SmokeTuning.NewTrailMergeNozzles)
                    .Append(",depthSlices=").Append(SmokeTuning.TrailDepthSlices).Append(",lightEverySample=").Append(SmokeTuning.NewTrailLightEverySample)
                    .Append(",temporal=").Append(SmokeTuning.TemporalUpscale).Append(",marchScale=").Append(F(SmokeQuality.Current.marchScale))
                    .Append(",lod=").Append(F(SmokeTuning.NewTrailLod)).Append('\n');
                file.Append("camera,").Append(F(cameraInTrail)).Append(',').Append(F(cameraForward)).Append(',').Append(F(cameraUp)).Append(',').Append(F(verticalFov)).Append('\n');
                file.Append(frame);
                foreach (string e in events) file.Append("event,").Append(e).Append('\n');
                File.WriteAllText(stem + ".csv", file.ToString());
                ScreenCapture.CaptureScreenshot(stem + ".png");
                Debug.Log("[PlumeTrails] trail dump written: " + stem + ".csv");
                ScreenMessages.PostScreenMessage("Plume Trails: trail dump written", 3f, ScreenMessageStyle.UPPER_CENTER);
            }
            catch (Exception ex) { Debug.LogWarning("[PlumeTrails] trail dump failed: " + ex.Message); }
            frame = null;
        }
    }
}
