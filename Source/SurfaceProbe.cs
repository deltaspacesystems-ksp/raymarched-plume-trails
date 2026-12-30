using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Distance along a ray to the first scenery / terrain surface that is not a part of any vessel (the ground, the pad, a building), for where the exhaust hits.
    internal static class SurfaceProbe
    {
        private static readonly RaycastHit[] hits = new RaycastHit[64];      // a ray down through a tall rocket meets dozens of its colliders
        private static int mask = -1;

        private static int Mask()
        {
            if (mask == -1)
            {
                mask = 0;
                foreach (string name in new[] { "Local Scenery", "Default", "TerrainColliders" })
                {
                    int layer = LayerMask.NameToLayer(name);
                    if (layer >= 0) mask |= 1 << layer;
                }
            }
            return mask;
        }

        public static bool Along(Vector3 origin, Vector3 dir, float maxDist, out float dist, out Vector3 normal)
        {
            Collider surface;
            return Along(origin, dir, maxDist, out dist, out normal, out surface);
        }

        public static bool Along(Vector3 origin, Vector3 dir, float maxDist, out float dist, out Vector3 normal, out Collider surface)
        {
            dist = -1f; normal = Vector3.up; surface = null;
            int n = Physics.RaycastNonAlloc(origin, dir, hits, maxDist, Mask(), QueryTriggerInteraction.Ignore);
            int bi = -1;
            for (int i = 0; i < n; i++)
            {
                Collider c = hits[i].collider;
                if (c == null || c.GetComponentInParent<Part>() != null) continue;
                float d = hits[i].distance;
                if (d > 0f && (bi < 0 || d < dist)) { dist = d; bi = i; }
            }
            if (bi >= 0) { normal = hits[bi].normal; surface = hits[bi].collider; }
            return bi >= 0;
        }

        // with the surface of the sea, which has no collider: the ray went on to the sea bed and the smoke was born under water
        public static float Along(Vector3 origin, Vector3 dir, float maxDist, CelestialBody body)
        {
            float d; Vector3 n;
            if (!Along(origin, dir, maxDist, out d, out n)) d = -1f;
            if (body == null || !body.ocean) return d;
            float down = -Vector3.Dot(dir, (Vector3)((Vector3d)origin - body.position).normalized);
            if (down <= 0.001f) return d;
            float sea = Mathf.Max((float)body.GetAltitude((Vector3d)origin) / down, 0.02f);
            return sea <= maxDist && (d < 0f || sea < d) ? sea : d;
        }
    }
}
