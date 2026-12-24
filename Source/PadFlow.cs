using System.Collections.Generic;
using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // WHERE THE EXHAUST GOES from the spot it hits, found with rays in the shape the site really has at this moment (a trench with its covers open is another one than with
    // them closed): over flat ground to all sides, along a trench to its ends, up a flame wall. The jet is cut into Parcels; each runs over the ground, slides along the
    // walls and climbs what it cannot pass, and those that go the same way are one Way.
    // No KSP types here: Tools/test_pad_flow.ps1 and the offline preview run this code outside the game.
    internal sealed class PadFlow
    {
        public delegate bool Ray(Vector3 from, Vector3 direction, float length, out float distance, out Vector3 normal);

        public sealed class Way
        {
            public Vector3 at, direction;                // where its smoke comes to light, and the way it runs from there
            public Vector3 turned; public float turnAt;  // after so many metres it turns this way (a wall it climbs); 0 = it runs straight on
            public float share;                          // of the exhaust
            public float halfWidth;                      // m: of the trench it runs in; Open = no walls
            public int key = -1; public float shown, dense;     // for who draws it: its chain of smoke, how much of the cloud is there and its density (both eased)
        }

        public const int Parcels = 12, MostWays = 6;
        public const float Open = 30f;                   // m: walls farther apart than twice this are none
        private const float Step = 3f, Clear = 0.8f;     // m: along the way; above the ground
        private const float Low = 1.5f;                  // m: it runs over what is not higher
        private const int Steps = 20;
        private const float Passage = 10f;               // m: the first wall is followed where there is this much room beside it, any later one hit head on is climbed

        public readonly List<Way> Ways = new List<Way>();
        private readonly Way[] parcels = new Way[Parcels];
        private int next = -1;
        private static readonly List<Vector3> points = new List<Vector3>();

        // One parcel at every call (they all take a few hundred rays), all of them at the first. distance = from the nozzle to the ground along the exhaust,
        // jetRadius = of the exhaust there.
        public void Update(Ray ray, Vector3 nozzle, Vector3 along, Vector3 up, float distance, float jetRadius)
        {
            bool first = next < 0;
            for (int n = first ? Parcels : 1; n > 0; n--) { next = (next + 1) % Parcels; parcels[next] = Follow(ray, next, nozzle, along, up, distance, jetRadius); }
            if (next == Parcels - 1) Gather(Mathf.Max(2f * jetRadius, 4f));
        }

        public void Forget() { next = -1; Ways.Clear(); }

        // null = it ends under a roof and comes out nowhere
        private static Way Follow(Ray ray, int index, Vector3 nozzle, Vector3 along, Vector3 up, float distance, float jetRadius)
        {
            float angle = (index + 0.5f) * 2f * Mathf.PI / Parcels, dist; Vector3 normal;
            Vector3 north = Vector3.ProjectOnPlane(Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.forward, up).normalized, outward = north * Mathf.Cos(angle) + Vector3.Cross(up, north) * Mathf.Sin(angle);
            Vector3 centre = nozzle + along * distance, down = (centre + outward * (jetRadius * (index % 2 == 0 ? 0.35f : 0.75f)) - nozzle).normalized;
            if (!ray(nozzle, down, distance + Open, out dist, out normal)) return null;
            Vector3 pos = nozzle + down * dist + normal * Clear;
            // a slope throws it down its side, flat ground lets it run on outward
            Vector3 heading = Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(along, normal) + outward * 0.35f, normal).normalized;
            float roof = Mathf.Min(distance + 1f, 15f);      // what hangs higher than the nozzle is not over the trench

            points.Clear(); points.Add(pos);
            int start = 0, free = 0; bool walled = false;
            for (int k = 0; k < Steps && free < 2; k++)
            {
                if (Roof(ray, pos, up, heading, roof)) start = points.Count;
                bool climbs = Vector3.Dot(heading, up) > 0.5f;
                if (Wall(ray, pos, heading, up, out dist, out normal))
                {
                    pos += heading * Mathf.Max(dist - Clear, 0f);
                    Vector3 slide = Vector3.ProjectOnPlane(heading, normal);
                    if (slide.magnitude < 0.35f)
                    {
                        Vector3 wall = Vector3.Cross(normal, up);
                        if (climbs || wall.magnitude < 0.5f) return null;
                        wall = wall.normalized * (Vector3.Dot(wall, heading) < 0f ? -1f : 1f);
                        if (Room(ray, pos, wall) < Passage) wall = -wall;
                        slide = walled || Room(ray, pos, wall) < Passage ? up : wall;
                    }
                    walled |= Vector3.Dot(normal, up) < 0.5f;
                    heading = slide.normalized;
                }
                else
                {
                    pos += heading * Step;
                    if (climbs) free++;
                    else if (ray(pos + up * Low, -up, 2f * Step + Low, out dist, out normal))
                    {
                        pos += up * (Clear + Low - dist);
                        if (Vector3.Dot(normal, up) > 0.3f) heading = Vector3.ProjectOnPlane(heading, normal).normalized;
                    }
                }
                points.Add(pos);
            }
            if (start >= points.Count - 1) return null;

            // the way as one line, or two where it turns: at the point farthest from the straight line between its ends
            Way way = new Way { at = points[start], share = 1f };
            Vector3 end = points[points.Count - 1], line = (end - way.at).normalized;
            int corner = start; float off = 2f;
            for (int k = start + 1; k < points.Count - 1; k++)
            {
                float from = Vector3.ProjectOnPlane(points[k] - way.at, line).magnitude;
                if (from > off) { off = from; corner = k; }
            }
            way.direction = way.turned = line;
            if (corner > start)
            {
                way.direction = (points[corner] - way.at).normalized; way.turned = (end - points[corner]).normalized;
                way.turnAt = Vector3.Distance(points[corner], way.at);
            }
            // the trench it runs in, measured above the kerbs; the smoke starts in the middle of it
            Vector3 side = Vector3.Cross(up, way.direction);
            way.halfWidth = Open;
            if (side.magnitude > 0.5f)
            {
                side = side.normalized;
                float left = Room(ray, way.at + up * 2f, side), right = Room(ray, way.at + up * 2f, -side);
                way.halfWidth = 0.5f * (left + right);
                if (left < Open && right < Open) way.at += side * (0.5f * (left - right));
            }
            return way;
        }

        private static float Room(Ray ray, Vector3 from, Vector3 direction) { float d; Vector3 n; return ray(from, direction, Open, out d, out n) ? d : Open; }

        // Sites are full of posts, railings and pipes: a wall goes on 2 m higher (a slope: 1 m) and to one side, seen from straight in front of it. A roof is there on
        // both sides.
        private static bool Wall(Ray ray, Vector3 from, Vector3 heading, Vector3 up, out float distance, out Vector3 normal)
        {
            if (!ray(from, heading, Step + Clear, out distance, out normal) || Vector3.Dot(heading, normal) >= 0f) return false;
            float d; Vector3 n, front = from + heading * distance + normal, beside = Vector3.Cross(normal, up);
            beside = beside.magnitude > 0.1f ? beside.normalized : Vector3.Cross(heading, normal).normalized;
            Vector3 higher = Vector3.Cross(beside, normal); if (Vector3.Dot(higher, up) < 0f) higher = -higher;
            return ray(front + higher * (Vector3.Dot(normal, up) > 0.3f ? 1f : 2f), -normal, 2.5f, out d, out n) &&
                   (ray(front + beside * 1.5f, -normal, 2.5f, out d, out n) || ray(front - beside * 1.5f, -normal, 2.5f, out d, out n));
        }
        private static bool Roof(Ray ray, Vector3 from, Vector3 up, Vector3 heading, float height)
        {
            float d; Vector3 n, aside = (heading + Vector3.Cross(up, heading)) * 1.5f;
            return ray(from, up, height, out d, out n) && ray(from + aside, up, height, out d, out n) && ray(from - aside, up, height, out d, out n);
        }

        // side by side, and in a trench also one behind the other
        private static bool Together(Way a, Way b, float near, float likeness)
        {
            Vector3 apart = b.at - a.at, run = a.direction.normalized;
            if (a.halfWidth < 0.5f * Open && b.halfWidth < 0.5f * Open) apart -= run * Vector3.Dot(apart, run);
            return apart.magnitude < near && Likeness(a, b) > likeness;
        }
        private static float Likeness(Way a, Way b) { return Mathf.Min(Vector3.Dot(a.direction.normalized, b.direction.normalized), Vector3.Dot(a.turned.normalized, b.turned.normalized)); }

        // b (one parcel or several) joins a; in a trench the smoke starts where the one farther out does, the other was still under something
        private static void Join(Way a, Way b)
        {
            float part = b.share / (a.share + b.share);
            bool trench = a.halfWidth < 0.5f * Open && b.halfWidth < 0.5f * Open;
            a.at = trench ? (Vector3.Dot(b.at - a.at, a.direction) > 0f ? b.at : a.at) : Vector3.Lerp(a.at, b.at, part);
            a.direction = Vector3.Lerp(a.direction, b.direction, part); a.turned = Vector3.Lerp(a.turned, b.turned, part);
            a.turnAt = Mathf.Lerp(a.turnAt, b.turnAt, part); a.halfWidth = Mathf.Lerp(a.halfWidth, b.halfWidth, part);
            a.share += b.share;
        }

        // parcels that go together become one way (on flat ground two neighbours each: six ways); a way that was there before stays the same way, moved gently
        private void Gather(float near)
        {
            List<Way> found = new List<Way>(); float all = 0f;
            foreach (Way p in parcels)
            {
                if (p == null) continue;
                all++;
                Way way = found.Find(w => Together(w, p, near, 0.82f));
                if (way != null) { Join(way, p); continue; }
                found.Add(new Way { at = p.at, direction = p.direction, turned = p.turned, turnAt = p.turnAt, halfWidth = p.halfWidth, share = 1f });
            }
            // on a cluttered site there are many: the smallest joins the one most like it
            while (found.Count > MostWays)
            {
                Way least = found[0], like = null;
                foreach (Way w in found) if (w.share < least.share) least = w;
                found.Remove(least);
                foreach (Way w in found) if (like == null || Likeness(w, least) > Likeness(like, least)) like = w;
                Join(like, least);
            }
            for (int i = 0; i < found.Count; i++)
            {
                Way way = found[i], old = Ways.Find(w => Together(w, way, near, 0.7f));
                way.share /= all;
                if (old == null) continue;
                Ways.Remove(old);
                way.key = old.key; way.shown = old.shown; way.dense = old.dense;
                way.at = Vector3.Lerp(old.at, way.at, 0.5f); way.direction = Vector3.Lerp(old.direction, way.direction, 0.5f); way.share = Mathf.Lerp(old.share, way.share, 0.5f);
            }
            Ways.Clear(); Ways.AddRange(found);
        }
    }
}
