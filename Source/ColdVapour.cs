using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Draws the puffs of cold vapour that tanks give off (ModuleRPTCryo, law in CryoLaw), of the dust under engines (GroundDust) and of what wheels and landings
    // stir up (ContactDust; both by DustLaw): all of them in one mesh of squares, into the mod's smoke buffer.
#if !EXPLOSIONS_ONLY
    [KSPAddon(KSPAddon.Startup.Flight, false)]
#endif
    public class ColdVapour : MonoBehaviour
    {
        private const int Most = 512;                // PUFFS in ColdVapour.shader

        private struct Puff { public CryoLaw.Vapour law; public CelestialBody body; public Vector3d at; public Vector3 jet, wind, path; public float born, dens, drop, seed, air; public Color tint; }      // at, jet, wind, path: in the frame of the body
        private static readonly List<Puff> puffs = new List<Puff>();

        private static Mesh squares;
        private readonly Vector4[] place = new Vector4[Most], along = new Vector4[Most], seeds = new Vector4[Most], tints = new Vector4[Most];
        private readonly Vector4[] lampAt = new Vector4[EngineLights.SmokeLamps], lampColour = new Vector4[EngineLights.SmokeLamps];
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private GameObject go; private MeshRenderer mr; private Material mat;

        internal static void Emit(CelestialBody body, Vector3 from, Vector3 direction, CryoLaw.Vapour law, float density, float drop) { Emit(body, from, direction, law, density, drop, new Color(0.93f, 0.96f, 1f), 1f); }

        // drop = how far below it the ground is (m), air = density of the air (0..1): without it there is no wind and no light of the sky
        // path = what it came out of moved this far meanwhile (a wheel), 'from' is the middle of it
        internal static void Emit(CelestialBody body, Vector3 from, Vector3 direction, CryoLaw.Vapour law, float density, float drop, Color tint, float air, Vector3 path = default(Vector3))
        {
            if (density < 0.02f || puffs.Count >= Most) return;
            Quaternion toBody = Quaternion.Inverse(body.bodyTransform.rotation);
            Vector3 up = (from - (Vector3)body.position).normalized;
            Vector3 wind = Quaternion.AngleAxis(35f, up) * East(body, up) * (CryoLaw.Wind * air);
            puffs.Add(new Puff
            {
                law = law, body = body, at = QuaternionD.Inverse(CapsuleTrail.Rot(body)) * ((Vector3d)from - body.position), jet = toBody * direction, wind = toBody * wind, path = toBody * path,
                born = Time.time, dens = density, drop = Mathf.Max(drop, 0f), seed = Random.value * 8f, air = air, tint = tint
            });
        }

        // along the ground; at a pole there is no east, any way will do
        internal static Vector3 East(CelestialBody body, Vector3 up) { return Vector3.Cross(up, Mathf.Abs(Vector3.Dot(up, body.bodyTransform.up)) < 0.999f ? body.bodyTransform.up : body.bodyTransform.right).normalized; }

        private void Start() { puffs.Clear(); }

        private void OnDestroy()
        {
            puffs.Clear();
            if (mr != null) SmokeRenderRegistry.Remove(mr);
            if (go != null) Destroy(go);
            if (mat != null) Destroy(mat);
        }

        private void LateUpdate()
        {
            float now = Time.time;
            for (int i = puffs.Count - 1; i >= 0; i--) if (puffs[i].body == null || now - puffs[i].born >= puffs[i].law.life) puffs.RemoveAt(i);
            bool on = puffs.Count > 0 && ModSettings.Enabled && ShaderCache.ColdVapourShader != null;
            if (on && go == null) Create();
            if (go == null) return;
            if (go.activeSelf != on) { go.SetActive(on); SmokeRenderRegistry.SetActive(mr, on); }
            if (!on) return;

            Vector3 middle = Vector3.zero;
            for (int i = 0; i < Most; i++)
            {
                if (i >= puffs.Count) { place[i] = along[i] = seeds[i] = Vector4.zero; continue; }
                Puff p = puffs[i];
                float age = now - p.born, radius = p.law.RadiusAt(age);
                Vector3 front = Drift(p, p.born, age, radius), end = Drift(p, p.born + 2f * p.law.every, p.law.Tail(age), radius), half = 0.5f * (front - end);
                Quaternion toWorld = p.body.bodyTransform.rotation;
                Vector3 at = (Vector3)(p.body.position + CapsuleTrail.Rot(p.body) * p.at) + toWorld * (0.5f * (front + end));      // doubles: a planet can be 6000 km wide
                half = toWorld * (half * p.law.Shorten(half.magnitude) + 0.5f * p.path);
                place[i] = new Vector4(at.x, at.y, at.z, radius);
                along[i] = new Vector4(half.x, half.y, half.z, p.dens * p.law.DepthAt(age));
                seeds[i] = new Vector4(p.seed, p.seed * 3.1f, 0.06f * age, age / p.law.life);
                tints[i] = p.tint;
                middle += at / puffs.Count;
            }
            go.transform.position = middle;      // the shader places the squares itself, this is for the order of drawing
            Vector3 toSun = Shader.GetGlobalVector("_SmokeSunDir"), sky = (middle - (Vector3)puffs[0].body.position).normalized;
            float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.1f, Vector3.Dot(sky, toSun)));
            block.SetVectorArray("_PuffAt", place); block.SetVectorArray("_PuffAlong", along); block.SetVectorArray("_PuffSeed", seeds); block.SetVectorArray("_PuffTint", tints);
            block.SetVector("_VapourSun", ScattererSun.TintAt(middle) * day);
            block.SetVector("_VapourSky", new Color(0.20f, 0.25f, 0.32f) * (day * Mathf.Lerp(0.15f, 1f, Mathf.Sqrt(puffs[0].air))) + new Color(0.012f, 0.014f, 0.02f));
            EngineLights.FillSmokeLamps(lampAt, lampColour, QuaternionD.identity, Vector3d.zero, Vector3d.zero, SmokeTuning.NewTrailEngineLight);
            for (int i = 0; i < lampColour.Length; i++) lampColour[i] *= Mathf.Lerp(1f, 0.2f, day);      // next to the sun a flame lights little, as in the trail
            block.SetVectorArray("_VapourLamp", lampAt); block.SetVectorArray("_VapourLampCol", lampColour);
            mr.SetPropertyBlock(block);
        }

        // how far from its place (m, in the frame of the body) the vapour is that came out at 'born', 'age' seconds later
        private static Vector3 Drift(Puff p, float born, float age, float radius)
        {
            Vector3 up = ((Vector3)p.at).normalized, across = Vector3.Cross(up, p.wind).normalized;
            float falls = p.law.Falls(age) - CryoLaw.Wander(born, age, 2) * p.air, way = p.law.Way(age);
            return p.jet * way + p.wind * (age + CryoLaw.Wander(born, age, 0) / CryoLaw.Wind) + across * CryoLaw.Wander(born, age, 1)
                - up * Mathf.Min(falls, Mathf.Max(p.drop + Vector3.Dot(p.jet, up) * way - 0.35f * radius, 0f));
        }

        private void Create()
        {
            if (squares == null)
            {
                Vector3[] corners = new Vector3[Most * 4]; int[] triangles = new int[Most * 6], order = { 0, 2, 1, 2, 3, 1 };
                for (int i = 0; i < Most; i++)
                {
                    for (int c = 0; c < 4; c++) corners[4 * i + c] = new Vector3(c % 2 * 2 - 1, c / 2 * 2 - 1, i);
                    for (int c = 0; c < 6; c++) triangles[6 * i + c] = 4 * i + order[c];
                }
                squares = new Mesh { name = "PlumeTrails.ColdVapour", vertices = corners, triangles = triangles, bounds = new Bounds(Vector3.zero, 2f * Vector3.one) };
            }
            go = new GameObject("PlumeTrails.ColdVapour");
            go.SetActive(false);
            go.AddComponent<MeshFilter>().sharedMesh = squares;
            mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mat = new Material(ShaderCache.ColdVapourShader) { renderQueue = 3005 };
            mr.sharedMaterial = mat;
            mr.enabled = false;                  // drawn by HalfResSmokeRenderer, not by the camera
            SmokeRenderRegistry.Register(mr, block);
        }
    }
}
