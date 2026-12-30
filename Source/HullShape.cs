using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RaymarchedPlumeTrails
{
    // The shape of one vessel as the air meets it, drawn from its real meshes (HullShape.shader). Made anew only when the vessel has turned in the flow or changed.
    internal sealed class HullShape
    {
        private const int Wide = 192, High = 128;
        public const float Margin = 4f;              // free room round the hull, in radii
        private readonly Material mat;
        private readonly CommandBuffer cmd = new CommandBuffer { name = "PlumeTrails.HullShape" };
        private RenderTexture shape; private float madeAt = -99f;
        // the frame of the picture, in that of the vessel
        private Vector3 air, across, up;
        public Vector2 Half { get; private set; }    // half of its size (m)
        public float Deep { get; private set; }      // half of the vessel along the flow (m)
        public Texture Shape { get { return shape; } }

        // the bounds of a mesh in the frame of 'root'
        internal static Bounds InFrame(Transform root, Renderer r, Bounds mesh)
        {
            Matrix4x4 m = root.worldToLocalMatrix * r.transform.localToWorldMatrix; Bounds b = new Bounds(m.MultiplyPoint3x4(mesh.center), Vector3.zero);
            for (int i = 0; i < 8; i++) b.Encapsulate(m.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents, new Vector3(i % 2 * 2 - 1, i / 2 % 2 * 2 - 1, i / 4 * 2 - 1))));
            return b;
        }

        public HullShape(Shader shader) { mat = new Material(shader); }

        public void Frame(Transform t, out Vector3 along, out Vector3 side, out Vector3 over) { along = t.TransformDirection(air); side = t.TransformDirection(across); over = t.TransformDirection(up); }

        public void Update(Transform t, Vector3 flow, Bounds box, float radius, List<Renderer> hull, bool changed)
        {
            Vector3 now = t.InverseTransformDirection(flow);
            bool lost = shape == null || !shape.IsCreated();
            if (!lost && !changed && (Vector3.Angle(now, air) < 0.7f || Time.time - madeAt < 0.1f)) return;
            madeAt = Time.time; air = now;
            // x of the picture along the longest side of the vessel that the air sees
            Vector3 e = box.extents, longest = Vector3.zero; float most = -1f;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = Vector3.zero; a[i] = 1f; a -= air * Vector3.Dot(a, air);
                if (a.magnitude * e[i] > most) { most = a.magnitude * e[i]; longest = a; }
            }
            across = longest.normalized; up = Vector3.Cross(air, across);
            Half = new Vector2(Reach(e, across), Reach(e, up)) + Margin * radius * Vector2.one; Deep = Reach(e, air);

            Vector3 along, side, over; Frame(t, out along, out side, out over); Vector3 middle = t.TransformPoint(box.center);
            Matrix4x4 frame = Matrix4x4.identity;
            frame.SetRow(0, Row(side / Half.x, middle)); frame.SetRow(1, Row(over / Half.y, middle)); frame.SetRow(2, Row(along, middle));
            mat.SetMatrix("_ShapeFrame", frame); mat.SetVector("_ShapeSize", new Vector4(Wide, High, 2f * Half.x / Wide, 2f * Half.y / High)); mat.SetFloat("_ShapeBend", radius);
            RenderTexture active = RenderTexture.active;
            if (lost) { Release(); shape = new RenderTexture(Wide, High, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "PlumeTrails.HullShape", wrapMode = TextureWrapMode.Clamp }; shape.Create(); }
            RenderTexture p = Temporary(1), q = Temporary(1), fine = Temporary(4);
            cmd.Clear(); cmd.SetRenderTarget(fine); cmd.ClearRenderTarget(false, true, new Color(-9999f, -9999f, 0f, 0f));
            foreach (Renderer r in hull)
                if (r != null) for (int i = 0; i < r.sharedMaterials.Length; i++) cmd.DrawRenderer(r, mat, i, 0);
            Graphics.ExecuteCommandBuffer(cmd);
            mat.SetTexture("_ShapeFrom", fine); Graphics.Blit(null, p, mat, 1);
            mat.SetTexture("_ShapeFrom", p); Graphics.Blit(null, q, mat, 2);
            mat.SetTexture("_ShapeFrom", q); Graphics.Blit(null, p, mat, 3);
            mat.SetTexture("_ShapeFrom", p); Graphics.Blit(null, shape, mat, 4);
            RenderTexture.ReleaseTemporary(fine); RenderTexture.ReleaseTemporary(p); RenderTexture.ReleaseTemporary(q); RenderTexture.active = active;
        }

        private static float Reach(Vector3 e, Vector3 way) { return Mathf.Abs(e.x * way.x) + Mathf.Abs(e.y * way.y) + Mathf.Abs(e.z * way.z); }
        private static Vector4 Row(Vector3 way, Vector3 from) { return new Vector4(way.x, way.y, way.z, -Vector3.Dot(way, from)); }

        private static RenderTexture Temporary(int finer)
        {
            RenderTexture t = RenderTexture.GetTemporary(finer * Wide, finer * High, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            t.filterMode = FilterMode.Point; return t;
        }

        private void Release() { if (shape != null) { shape.Release(); Object.Destroy(shape); shape = null; } }
        public void Destroy() { Release(); cmd.Release(); Object.Destroy(mat); }
    }
}
