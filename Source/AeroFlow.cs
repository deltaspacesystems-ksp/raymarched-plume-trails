using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // THE AIR ROUND ONE VESSEL AT A REENTRY, worked out on the graphics card (AeroFlow.compute) over its real surface (AeroHull.shader) and drawn by AeroGas.shader.
    // The grid lies along the flow; its cells are cubes round the hull and grow behind it.
    internal sealed class AeroFlow
    {
        private const float Grow = 1.05f, Mach = 7f, Step = 0.26f;      // Step: of the time the air takes through a cell
        private const int Behind = 84;                                   // cells behind the even part
        private static readonly string[] Flood = { "FloodX", "FloodY", "FloodZ" };

        private readonly ComputeShader cs; private readonly Material surface; private readonly CommandBuffer cmd = new CommandBuffer { name = "PlumeTrails.AeroHull" };
        private ComputeBuffer near;
        private RenderTexture air, hullA, hullB, flowA, flowB, pressA, pressB, dyeA, dyeB, show, swirlA, swirlB, evenA, evenB;
        private Vector3Int n; private int even, meshes, sizedFor; private bool misfit; private float h, rear, time, madeAt = -99f, sizedAt = -99f;
        private Vector3 along, side, over, corner, middle; private Quaternion turn;
        public float Radius { get; private set; }

        // needs pixel shaders that write into a buffer; elsewhere the older picture (WakeFlow, HullShape) stays
        public static bool Works { get { return SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 && SystemInfo.supportsComputeShaders && ShaderCache.AeroFlowCompute != null && ShaderCache.AeroHullShader != null && ShaderCache.AeroGasShader != null; } }

        public AeroFlow() { cs = ShaderCache.AeroFlowCompute; surface = new Material(ShaderCache.AeroHullShader); }

        public void Destroy() { Release(); cmd.Release(); Object.Destroy(surface); }

        private void Release()
        {
            if (near != null) { near.Release(); near = null; }
            foreach (RenderTexture t in new[] { air, hullA, hullB, flowA, flowB, pressA, pressB, dyeA, dyeB, show, swirlA, swirlB, evenA, evenB }) Free(t);
        }
        private static void Free(RenderTexture t) { if (t != null) { t.Release(); Object.Destroy(t); } }

        private RenderTexture Make(RenderTextureFormat f, int part = 1)
        {
            RenderTexture t = new RenderTexture(n.x / part, n.y / part, 0, f, RenderTextureReadWrite.Linear)
                { name = "PlumeTrails.Aero", dimension = TextureDimension.Tex3D, volumeDepth = n.z / part, enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.Create(); return t;
        }
        private static void Swap(ref RenderTexture a, ref RenderTexture b) { RenderTexture x = a; a = b; b = x; }
        private void Go(string kernel, params object[] textures)
        {
            int k = cs.FindKernel(kernel);
            for (int i = 0; i < textures.Length; i += 2) cs.SetTexture(k, (string)textures[i], (Texture)textures[i + 1]);
            cs.Dispatch(k, (n.x + 3) / 4, (n.y + 3) / 4, (n.z + 3) / 4);
        }
        private static int Four(float x) { return 4 * Mathf.CeilToInt(x / 4f); }
        private void Sizes()
        {
            cs.SetInts("_N", n.x, n.y, n.z); cs.SetInts("_M", n.x / 2, n.y / 2, n.z / 2); cs.SetInt("_Even", even); cs.SetFloat("_H", h);
            cs.SetFloat("_Grow", Grow); cs.SetFloat("_Dt", Step * h); cs.SetFloat("_Mach", Mach); cs.SetFloat("_Rear", rear); cs.SetFloat("_Rough", 0.6f);
        }

        private static Mesh MeshOf(Renderer r)
        {
            SkinnedMeshRenderer skin = r as SkinnedMeshRenderer; if (skin != null) return skin.sharedMesh;
            MeshFilter f = r.GetComponent<MeshFilter>(); return f != null ? f.sharedMesh : null;
        }

        // steps of the flow in this frame, cells = how many even ones (a million costs about as much as 0.25 ms a step on an RTX 3070)
        public void Advance(Transform vessel, Vector3 flow, List<Renderer> hull, bool changed, int steps, int cells, float seconds)
        {
            along = flow.normalized;
            Vector3 aside = Vector3.ProjectOnPlane(side, along);
            if (near == null || aside.sqrMagnitude < 0.01f) { aside = Vector3.ProjectOnPlane(vessel.up, along); if (aside.magnitude < 0.2f) aside = Vector3.ProjectOnPlane(vessel.right, along); }
            side = aside.normalized; over = Vector3.Cross(along, side);
            Quaternion now = Quaternion.Inverse(Quaternion.LookRotation(along, over)) * vessel.rotation;
            bool lost = near == null || !flowA.IsCreated(), other = lost || changed || hull.Count != meshes || cells != sizedFor, look = other || misfit && Time.time - sizedAt > 0.2f || Quaternion.Angle(turn, now) > 0.7f && Time.time - madeAt > 0.03f;     // the vessel must not run ahead of its own shock
            if (look) { turn = now; meshes = hull.Count; madeAt = Time.time; Place(vessel, hull, lost, other, cells); }
            corner = vessel.position + side * (middle.x - 0.5f * n.x * h) + over * (middle.y - 0.5f * n.y * h) + along * middle.z;
            Sizes();
            if (look) Collider(hull);
            if (seconds <= 0f) return;                       // the game is paused
            if (Time.time - madeAt < 0.3f) steps *= 4;       // a turning vessel: the flow has to follow it

            for (int i = 0; i < steps; i++) { Go("Step", "_Hull", hullA, "_Flow", flowA, "_Press", pressA, "_FlowOut", flowB, "_PressOut", pressB); Swap(ref flowA, ref flowB); Swap(ref pressA, ref pressB); }
            // the swirls take one big step, the streaks three
            float carry = 7.5f * h * 60f * Mathf.Min(seconds, 0.05f);
            cs.SetFloat("_Carry", carry); cs.SetFloat("_Time", time);
            Go("Swirl", "_Hull", hullA, "_Flow", flowA, "_Press", pressA, "_Swirl", swirlA, "_SwirlOut", swirlB);
            Go("Loss", "_Swirl", swirlB, "_SwirlOut", swirlA, "_EvenOut", evenA);
            for (int i = 0; i < 12; i++) { Go("Even", "_Hull", hullA, "_Swirl", swirlA, "_EvenIn", evenA, "_EvenOut", evenB); Swap(ref evenA, ref evenB); }
            Go("Free", "_Hull", hullA, "_Swirl", swirlA, "_EvenIn", evenA, "_SwirlOut", swirlB); Swap(ref swirlA, ref swirlB);
            cs.SetFloat("_Carry", carry / 3f);
            for (int i = 0; i < 3; i++)
            {
                time = Mathf.Repeat(time + seconds / 3f, 600f); cs.SetFloat("_Time", time);
                Go("Dye", "_Hull", hullA, "_Flow", flowA, "_Press", pressA, "_Swirl", swirlA, "_DyeIn", dyeA, "_DyeOut", dyeB); Swap(ref dyeA, ref dyeB);
            }
            Go("Show", "_Hull", hullA, "_Flow", flowA, "_Press", pressA, "_DyeIn", dyeA, "_ShowOut", show);
        }

        // where the grid lies round the hull; when it no longer fits, a new one takes over the flow of the old
        private void Place(Transform vessel, List<Renderer> hull, bool lost, bool other, int cells)
        {
            Vector3 lo = Vector3.one * 1e9f, hi = -lo; float thick = 0.3f;
            foreach (Renderer r in hull)
            {
                Mesh mesh = r != null ? MeshOf(r) : null; if (mesh == null) continue;
                Bounds b = mesh.bounds; Vector3 e = Vector3.Scale(b.extents, r.transform.lossyScale); thick = Mathf.Max(thick, Mathf.Min(Mathf.Abs(e.x), Mathf.Min(Mathf.Abs(e.y), Mathf.Abs(e.z))));
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = r.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1))) - vessel.position;
                    Vector3 q = new Vector3(Vector3.Dot(p, side), Vector3.Dot(p, over), Vector3.Dot(p, along)); lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q);
                }
            }
            if (lo.x > hi.x) { lo = -Vector3.one; hi = Vector3.one; }
            Radius = thick;
            float ahead = 1.5f * thick, deep = hi.z - lo.z + ahead + 1.2f * thick; Vector2 half = new Vector2(0.5f * (hi.x - lo.x) + 2.4f * thick, 0.5f * (hi.y - lo.y) + 2.4f * thick);
            bool tight = n.x * h < 1.96f * half.x || n.y * h < 1.96f * half.y || even * h < 0.98f * deep, loose = cells != sizedFor || n.x * n.y * even * h * h * h > 2.2f * 4f * half.x * half.y * deep;
            // a tumbling vessel would ask for a new one all the time
            misfit = (tight || loose) && !lost && !other && Time.time - sizedAt <= 0.2f;
            if (lost || (tight || loose) && !misfit)
            {
                sizedAt = Time.time; sizedFor = cells; if (!lost) { half *= 1.08f; deep *= 1.05f; }
                RenderTexture oldFlow = flowA, oldPress = pressA, oldDye = dyeA, oldSwirl = swirlA; Vector3Int oldN = n; int oldEven = even; float oldH = h; Vector3 oldMiddle = middle;
                if (!lost) flowA = pressA = dyeA = swirlA = null;
                Release();
                h = Mathf.Pow(4f * half.x * half.y * deep / cells, 1f / 3f); n = new Vector3Int(Four(2f * half.x / h), Four(2f * half.y / h), 0); even = Four(deep / h); n.z = even + Behind;
                near = new ComputeBuffer((n.x * n.y * n.z + 255) / 256 * 256, 4); air = Make(RenderTextureFormat.RInt); hullA = Make(RenderTextureFormat.ARGBHalf); hullB = Make(RenderTextureFormat.ARGBHalf);
                flowA = Make(RenderTextureFormat.ARGBFloat); flowB = Make(RenderTextureFormat.ARGBFloat); pressA = Make(RenderTextureFormat.RFloat); pressB = Make(RenderTextureFormat.RFloat);
                dyeA = Make(RenderTextureFormat.RGHalf); dyeB = Make(RenderTextureFormat.RGHalf); show = Make(RenderTextureFormat.ARGBHalf);
                swirlA = Make(RenderTextureFormat.ARGBHalf, 2); swirlB = Make(RenderTextureFormat.ARGBHalf, 2); evenA = Make(RenderTextureFormat.RHalf, 2); evenB = Make(RenderTextureFormat.RHalf, 2);
                middle = 0.5f * (lo + hi); middle.z = lo.z - ahead; Sizes();
                if (lost) { Go("Begin", "_FlowOut", flowA, "_PressOut", pressA, "_DyeOut", dyeA); Go("Rest", "_SwirlOut", swirlA); }
                else
                {
                    // both grids lie in the same flow: they differ by a shift and by their cells
                    Vector3 shift = new Vector3(middle.x - 0.5f * n.x * h - oldMiddle.x + 0.5f * oldN.x * oldH, middle.y - 0.5f * n.y * h - oldMiddle.y + 0.5f * oldN.y * oldH, middle.z - oldMiddle.z);
                    cs.SetVector("_WasAt", new Vector4(shift.x, shift.y, shift.z, oldH)); cs.SetVector("_WasSize", new Vector4(oldN.x, oldN.y, oldN.z, oldEven));
                    Go("Move", "_Flow", oldFlow, "_Press", oldPress, "_DyeIn", oldDye, "_FlowOut", flowA, "_PressOut", pressA, "_DyeOut", dyeA); Go("MoveSwirl", "_Swirl", oldSwirl, "_SwirlOut", swirlA);
                    Free(oldFlow); Free(oldPress); Free(oldDye); Free(oldSwirl);
                }
                Debug.Log("[PlumeTrails] air round " + vessel.name + ": " + n.x + " x " + n.y + " x " + n.z + " cells of " + h.ToString("F2") + " m, " + hull.Count + " meshes");
            }
            middle = 0.5f * (lo + hi); middle.z = lo.z - ahead; rear = (hi.z - lo.z + ahead) / h;
        }

        // the surface of the vessel: every triangle leaves its nearest point in each cell it passes; what the outside air can not reach is solid
        private void Collider(List<Renderer> hull)
        {
            Matrix4x4 m = Matrix4x4.identity; Vector3[] a = { side, over, along };
            for (int i = 0; i < 3; i++) m.SetRow(i, new Vector4(a[i].x / h, a[i].y / h, a[i].z / h, -Vector3.Dot(a[i], corner) / h));
            int k = cs.FindKernel("Clear"); cs.SetBuffer(k, "_Near", near); cs.Dispatch(k, near.count / 256, 1, 1);
            int size = 4 * Mathf.Max(n.x, Mathf.Max(n.y, even)); RenderTexture active = RenderTexture.active, dummy = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.R8);
            cmd.Clear(); cmd.SetRenderTarget(dummy); cmd.SetRandomWriteTarget(1, near); cmd.SetGlobalMatrix("_AeroGrid", m); cmd.SetGlobalVector("_AeroCells", new Vector4(n.x, n.y, even, 0f));
            for (int axis = 0; axis < 3; axis++)
            {
                cmd.SetGlobalInt("_AeroAxis", axis); cmd.SetViewport(new Rect(0, 0, 4 * (axis == 0 ? n.y : n.x), 4 * (axis == 2 ? n.y : even)));
                foreach (Renderer r in hull) { Mesh mesh = r != null ? MeshOf(r) : null; if (mesh != null) for (int i = 0; i < mesh.subMeshCount; i++) cmd.DrawRenderer(r, surface, i, 0); }
            }
            cmd.ClearRandomWriteTargets(); Graphics.ExecuteCommandBuffer(cmd); RenderTexture.active = active; RenderTexture.ReleaseTemporary(dummy);
            cs.SetBuffer(cs.FindKernel("Surface"), "_Near", near); Go("Surface", "_HullOut", hullB, "_Air", air);
            for (int i = 0; i < 6; i++) foreach (string f in Flood)
            {
                k = cs.FindKernel(f); cs.SetTexture(k, "_Air", air); cs.Dispatch(k, ((f == "FloodX" ? n.y : n.x) + 7) / 8, ((f == "FloodZ" ? n.y : n.z) + 7) / 8, 1);
            }
            Go("Join", "_Hull", hullB, "_HullOut", hullA, "_Air", air);
        }

        // the box to draw, and what the shader needs
        public void Show(Transform box, MaterialPropertyBlock block, float brightness)
        {
            float length = h * (even + (Mathf.Pow(Grow, Behind) - 1f) / (Grow - 1f)); Vector3 size = new Vector3(n.x * h, n.y * h, length);
            box.SetPositionAndRotation(corner + 0.5f * (side * size.x + over * size.y + along * size.z), Quaternion.LookRotation(along, over)); box.localScale = size;
            block.SetTexture("_AeroShow", show);
            block.SetVector("_AeroAt", new Vector4(corner.x, corner.y, corner.z, h)); block.SetVector("_AeroSide", new Vector4(side.x, side.y, side.z, Radius));
            block.SetVector("_AeroOver", over); block.SetVector("_AeroAlong", along);
            block.SetVector("_AeroSize", new Vector4(n.x, n.y, n.z, even)); block.SetVector("_AeroMore", new Vector4(Grow, length, brightness, rear * h));
        }
        // the front of the vessel, for the light of the shock
        public Vector3 Front { get { return corner + side * (0.5f * n.x * h) + over * (0.5f * n.y * h) ; } }
    }
}
