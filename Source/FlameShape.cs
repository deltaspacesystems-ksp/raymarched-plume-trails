using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // The numbers of a real flame (EngineFlame), worked out from the engines and the air. No KSP types here, so it also runs outside the game.
    public sealed class FlameShape
    {
        public const int MaxNozzles = 9;

        public readonly Vector4[] nozzles = new Vector4[MaxNozzles];   // place across the axis (x, y), exit radius, throttle
        public int count;
        public float thrust;                                           // of all of them at full power (kN); 0 = not known
        public float brightness = 1f, lengthScale = 1f;
        public float length, radius;                                   // of the box that is drawn (m), set by Fill
        public float hot, wide;                                        // length of the glowing part and its width at the bells (m), set by Fill

        private float phaseBig, phaseLobe, phaseFine, phaseThread;                  // how far the noise has been carried, in its own cells

        // pressure in atmospheres, ground = distance to what the flame hits along the axis (0 = nothing),
        // moved = seconds since the last call, day = 0..1
        public void Fill(MaterialPropertyBlock mb, Vector3 centre, Vector3 axis, Vector3 right, float pressure, float ground,
                         float moved, float seed, int steps, float day)
        {
            float bell = 0f, rc = 0f, thr = 0f;
            for (int i = 0; i < count; i++)
            {
                bell += nozzles[i].z / count; thr += nozzles[i].w / count;
                rc = Mathf.Max(rc, new Vector2(nozzles[i].x, nozzles[i].y).magnitude + nozzles[i].z);
            }
            bell = Mathf.Max(bell, 0.05f); rc = Mathf.Max(rc, bell); thr = Mathf.Clamp01(thr);

            float p = Mathf.Clamp(pressure, 0.0006f, 1.5f);
            float air = Mathf.Clamp01(p);
            // THE WIDTH: the exhaust pushes the air aside until its own pressure has fallen to that of the air: r ~ 1 / sqrt(p)
            // PUSH: thrust for the area of the bells, 1 = a booster (600 kN per m2). An upper stage has wide bells and little thrust: its exhaust leaves them thin already
            // and swells far less
            float push = thrust > 0f ? Mathf.Clamp(Mathf.Sqrt(thrust / (600f * Mathf.PI * rc * rc)), 0.2f, 1.25f) : 1f;
            float swell = Mathf.Max(1.06f, 1.22f * push / Mathf.Sqrt(p) * Mathf.Lerp(0.75f, 1f, thr));
            float rInf = rc * Mathf.Min(swell, 40f);
            // how steeply it leaves the nozzles: straight down in thick air, up to some 40 degrees in space
            float lip = Mathf.Lerp(0.02f, 0.85f, Mathf.Clamp01(Mathf.Log10(1f / p) / 2.6f)) * Mathf.Lerp(0.55f, 1f, push);
            float spread = 0.016f * Mathf.Sqrt(air);                   // what the jet widens by mixing with air

            // THE LIGHT: 14 widths of the cluster at the ground. Little throttle or few engines: shorter
            hot = rc * 28f * Mathf.Lerp(0.42f, 1f, thr) * Mathf.Lerp(1.15f, 1f, air) * lengthScale;
            // a single engine is long for its width
            hot *= Mathf.Lerp(1.25f, 1f, Mathf.InverseLerp(bell, 3f * bell, rc));
            float thin = Mathf.Clamp01((rInf / rc - 1.5f) / 7f);       // 0 = a flame in thick air, 1 = the wide veil of thin air
            hot *= Mathf.Lerp(1f, 0.5f * push, thin);                         // it goes out sooner where there is no oxygen to burn with
            length = Mathf.Max(hot * 1.3f, thin * Mathf.Min(18f * rInf, 340f));
            if (ground > 0f) length = Mathf.Min(length, ground + 0.5f);
            wide = 2f * rc;
            float end = Mathf.Lerp(rc, rInf, 1f - Mathf.Exp(-length * lip / Mathf.Max(rInf - rc, 0.01f))) + spread * length;
            radius = Mathf.Max(end * 1.45f, rc * 5f);                // room for the lobes and for the glow round it
            if (ground > 0f) radius = Mathf.Max(radius, rc * 5.5f);

            // THE FLOW: eddies are as large as the flame is wide. Shown slower than the real 2 km/s, which would only flicker
            float speed = rc * Mathf.Lerp(20f, 28f, thr);
            float big = 1.5f * rc * Mathf.Lerp(1f, 3.5f, thin), lobe = 1.15f * rc * Mathf.Lerp(1f, 3f, thin), fine = 0.42f * rc * Mathf.Lerp(1f, 3f, thin);
            phaseBig = Mathf.Repeat(phaseBig + moved * speed * 0.45f / big, 8f);
            phaseLobe = Mathf.Repeat(phaseLobe + moved * speed * 0.62f / lobe, 3f);
            phaseFine = Mathf.Repeat(phaseFine + moved * speed * 0.62f / fine, 3f);

            phaseThread = Mathf.Repeat(phaseThread + moved * speed * 0.16f / fine, 8f);

            mb.SetVector("_TfMisc2", new Vector4(phaseThread, push, 0f, 0f));
            mb.SetVector("_TfFrame", new Vector4(centre.x, centre.y, centre.z, length));
            mb.SetVector("_TfAxis", new Vector4(axis.x, axis.y, axis.z, radius));
            mb.SetVector("_TfRight", right);
            mb.SetVectorArray("_TfNoz", nozzles);
            mb.SetInt("_TfCount", count);
            mb.SetVector("_TfWidth", new Vector4(rc, rInf, lip, spread));
            mb.SetVector("_TfHeat", new Vector4(hot, thin, Mathf.Sqrt(air), brightness * Mathf.Lerp(0.55f, 1f, thr) * Mathf.Lerp(1f, 1.45f, day * air)));
            mb.SetVector("_TfNoise", new Vector4(big, lobe, fine, seed));
            mb.SetVector("_TfPhase", new Vector4(phaseBig, phaseLobe, phaseFine, bell));
            mb.SetVector("_TfMisc", new Vector4(steps, ground, thr, day));
        }
    }
}
