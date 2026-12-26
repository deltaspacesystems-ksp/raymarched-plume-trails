using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Runs the flow of the hot air behind a reentering vessel on the graphics card (WakeFlow.shader): some 12 small passes a step, 40 steps a second.
    internal sealed class WakeFlow
    {
        private const int Wide = 1024, High = 512, PressureSteps = 9;      // 8 x 8 slices of 128 x 64 points: CELLS, TILES in both shaders
        private const float Rate = 40f;                                    // slices born a second

        private readonly Material mat;
        private RenderTexture before, now, spare;
        private float age, waited;

        public WakeFlow(Shader shader) { mat = new Material(shader); }

        // the state a step ago and now: the same gas lies one slice further back in Now
        public Texture Before { get { return before; } }
        public Texture Now { get { return now; } }
        public float Phase { get { return waited * Rate; } }               // how much of the step is over, 0..1

        public void Advance(float seconds, HullShape hull, float radius)
        {
            RenderTexture active = RenderTexture.active;
            if (now == null || !now.IsCreated()) { Release(); before = Make(RenderTextureFormat.ARGBHalf); now = Make(RenderTextureFormat.ARGBHalf); spare = Make(RenderTextureFormat.ARGBHalf); waited = 1.01f / Rate; }      // also after a lost device
            waited = Mathf.Min(waited + seconds, 3f / Rate);               // a slow picture: the wake lags, it does not pile up work
            while (waited >= 1f / Rate) { waited -= 1f / Rate; Step(hull, radius); }
            RenderTexture.active = active;
        }

        private void Step(HullShape hull, float radius)
        {
            age += 1f / Rate;
            mat.SetVector("_FlowStep", new Vector4(hull.Half.x / radius, hull.Half.y / radius, age % 3600f, radius)); mat.SetTexture("_FlowShape", hull.Shape);
            mat.SetTexture("_FlowState", now); Graphics.Blit(null, spare, mat, 0);
            mat.SetTexture("_FlowState", spare);
            RenderTexture p = Temporary(), q = Temporary();
            Graphics.Blit(null, p, mat, 1);
            for (int i = 0; i < PressureSteps; i++) { mat.SetTexture("_FlowPressure", p); Graphics.Blit(null, q, mat, 2); RenderTexture r = p; p = q; q = r; }
            mat.SetTexture("_FlowPressure", p); Graphics.Blit(null, before, mat, 3);
            RenderTexture.ReleaseTemporary(p); RenderTexture.ReleaseTemporary(q);
            RenderTexture old = now; now = before; before = old;
        }

        private static RenderTexture Temporary()
        {
            RenderTexture t = RenderTexture.GetTemporary(Wide, High, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear);
            t.filterMode = FilterMode.Point; return t;
        }

        private static RenderTexture Make(RenderTextureFormat format)
        {
            RenderTexture t = new RenderTexture(Wide, High, 0, format, RenderTextureReadWrite.Linear) { name = "PlumeTrails.Wake", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.Create(); RenderTexture.active = t; GL.Clear(false, true, Color.clear); return t;
        }

        public void Release()
        {
            foreach (RenderTexture t in new[] { before, now, spare }) if (t != null) { t.Release(); Object.Destroy(t); }
            before = now = spare = null;
        }
        public void Destroy() { Release(); Object.Destroy(mat); }
    }
}
