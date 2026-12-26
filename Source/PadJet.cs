using System;

namespace RaymarchedPlumeTrails
{
    // THE FLAME TRENCH OF A LAUNCH PAD: how much of the exhaust falls into it and how it comes out of the openings at its ends. From there the smoke follows the law
    // of every other jet (TrailJet). No Unity types here: Tools/test_pad_jet.ps1 and the offline preview run this code outside the game.
    internal static class PadJet
    {
        public const float Spread = 0.12f;           // metres of radius per metre of way: a free jet of exhaust
        public const float HotDensity = 0.6f;        // kg/m3: exhaust mixed with steam and air
        public const float Kept = 0.5f;              // the share of the momentum left after the turn in the trench. Set by eye, not measured (at 0.12 the smoke crept out)
        public const float Mixing = 0.4f;            // TrailJet.mixingLoss out of an opening: a narrower jet that shoots out before it swells into a ball
        public const float LeastSpeed = 6f;          // m/s: slower than this nothing is blown out of an opening

        public static float JetRadius(float nozzleRadius, float height) { return nozzleRadius + Spread * Math.Max(height, 0f); }

        // the part of a round (Gaussian) jet that falls into an opening of this half-width, 'miss' metres beside its middle, 'height' metres under the nozzle
        public static float Share(float opening, float miss, float nozzleRadius, float height)
        {
            if (opening <= 0f || height < -5f) return 0f;
            double jet = Math.Max(JetRadius(nozzleRadius, height), 0.1f);
            double inside = 1.0 - Math.Exp(-2.0 * opening * opening / (jet * jet));
            double beside = Math.Max(miss - opening, 0f) / jet;
            return (float)(inside * Math.Exp(-2.0 * beside * beside));
        }

        // momentum: thrust x Kept = density x area x speed^2, shared by all openings
        public static float ExitSpeed(float thrustKN, int exits, float exitRadius)
        {
            if (thrustKN <= 0f || exits < 1 || exitRadius <= 0f) return 0f;
            return (float)Math.Sqrt(thrustKN * 1000.0 * Kept / (exits * HotDensity * Math.PI * exitRadius * exitRadius));
        }

        // What the smoke of an opening does: the liquid engines leave steam (as thick at the opening, but it evaporates on its way), the solid motors smoke. Set by eye.
        // It ends when the rocket is high enough that hardly any of its exhaust reaches the trench.
        public static float Density(float exitSpeed, float share, bool solid) { return (solid ? 1f : 0.6f) * Math.Min(exitSpeed / 40f, 1f) * Math.Min(share / 0.1f, 1f); }
        public static float Life(bool solid) { return solid ? 100f : 34f; }                                  // seconds
        public static float Evaporation(bool solid) { return solid ? 25f : 5.5f; }                            // seconds until a third of it is left
        // ONE CLOUD: dying smoke of a pad keeps its full extent and only gets thinner, down to nothing at the end of its life. Shrunk by its age like the trail (FadeAt), it
        // came apart: the noise ate all but separate tufts.
        public static float Thin(float evaporation, float age, float life) { return (float)Math.Exp(-age / evaporation) * Math.Max(0f, 1f - age / life); }
        public const float Whole = 2f;              // the 'firm' of such smoke: above 1 the noise only shapes its surface (Density in TrailCapsules.shader)
        public static float Lift(bool solid) { return solid ? 1.6f : 2.4f; }                                 // m/s: hot and wet, it rises faster than the trail
        public static float Interval(int exits) { return 0.05f * Math.Max(exits, 2); }                      // seconds between two nodes of one opening
        public static float Expansion(float stopRadius) { return 1.1f * stopRadius / 45f; }                 // of the trail's own final width (CapsuleTrail.JetRadius)

        // THE FIRE in front of an opening: the share of hot exhaust left where the jet has widened to 'radius' (it falls like 1 / radius in a round jet), nothing below
        // FireEnd, and never longer than FireTime (a weak jet stops before it is that wide). Less comes out as the rocket climbs; the steam puts most of it out.
        public const float FireEnd = 0.3f, FireTime = 5f;
        public static float Fire(float exitSpeed, float share, bool solid) { return (solid ? 1f : 0.55f) * Math.Min(exitSpeed / 40f, 1f) * share; }
        public static float Heat(float fire, float exitRadius, float radius, float age)
        {
            return fire * Math.Max(0f, (exitRadius / Math.Max(radius, exitRadius) - FireEnd) / (1f - FireEnd)) * Math.Max(0f, 1f - age / FireTime);
        }
        public const float LampPower = 3f;
        public static float LampRange(float exitRadius) { return 12f * exitRadius; }

        // THE GROUND: the exhaust that misses the trench (all of it, where there is none) hits the ground and runs out along it, where the shape of the site lets it
        // (PadFlow). On flat ground these are jets side by side that widen as fast as they part (GroundMixing), so they are one low cloud and not a star of stripes.
        public const int Spokes = 6;
        public const float GroundInterval = 0.3f;    // seconds between two nodes of one jet: at 0.8 the front of a fresh jet was a blurred box, below 0.3 nothing gets better
        public const float GroundKept = 0.5f;        // the share of the momentum left after the turn on flat ground. Set by eye
        public const float GroundMixing = -1f;       // TrailJet.mixingLoss: 0.4 m of radius per metre of way; drawn 1.6 times as wide (CapsuleTrail.Inflate) 6 jets overlap
        public const float LeastGround = 0.2f;       // density: thinner than this it is hardly seen, but costs the most (no ray ends in it)
        // 0 = none, 1 = all of it, eased in and out (0.7 s). The cloud GROWS out from under the rocket (GroundWidth): thinned out instead, it came in torn pieces all over
        // its width that filled up afterwards
        public static float GroundEase(float shown, float density, float seconds) { return Eased(shown, density < LeastGround ? 0f : 1f, seconds); }
        public static float Eased(float value, float goal, float seconds) { return value + (goal - value) * (1f - (float)Math.Exp(-seconds / 0.7f)); }
        public static float GroundWidth(float shown) { return 0.25f + 0.75f * shown; }
        public const float GroundTrace = 0.02f;
        public static float GroundLift(bool solid) { return 0.4f * Lift(solid); }                           // it spreads low before it rises
        public static float GroundRadius(float nozzleRadius, float height) { return 0.8f * JetRadius(nozzleRadius, height); }
        public static float GroundSpeed(float thrustKN, float radius) { return (float)Math.Sqrt(Math.Max(thrustKN, 0f) * 1000.0 * GroundKept / (HotDensity * Math.PI * radius * radius)); }      // of one jet and its part of the thrust
        public static float GroundDensity(float speed, bool solid) { float s = Math.Min(speed / 60f, 1f); return (solid ? 1f : 0.6f) * s * s; }      // hardly any from high up

        // Whether a way between walls this far apart is a flame trench: the exhaust fills it within a few metres. (Asked only against the width of the jet, a small rocket over
        // a wide trench ran out as if over an open field, without fire and light; from high up the open field itself became a trench: 15 m is half of PadFlow.Open.)
        public static bool Trench(float halfWidth, float radius) { return halfWidth < Math.Min(15f, Math.Max(1.5f * radius, radius + 3f)); }

        // The jet of one way found by PadFlow, for its share of the thrust: along the ground, or as wide as the trench it runs in (then it is the smoke of an opening, with
        // its fire). radius = GroundRadius, inTrenches = the part of the exhaust that runs in trenches. Returns whether it is a trench.
        public static bool WayJet(float thrustKN, float share, float inTrenches, float halfWidth, float radius, bool solid, out float jetRadius, out float speed, out float density, out float fire)
        {
            bool trench = Trench(halfWidth, radius);
            jetRadius = trench ? Math.Max(Math.Min(0.9f * halfWidth, radius + 2f), 0.8f) : radius;
            speed = trench ? ExitSpeed(thrustKN * share, 1, jetRadius) : GroundSpeed(thrustKN * share, jetRadius);
            density = trench ? Density(speed, inTrenches, solid) : GroundDensity(speed, solid);
            fire = trench ? Fire(speed, inTrenches, solid) * Math.Min(1f, 3f * share) : 0f;      // a tenth of the exhaust up the back of a trench is no second flame
            return trench;
        }

        // how far the point x, z misses a hole of halfX by halfZ: 0 along the middle line of a long hole, the distance from the centre of a square one
        public static float Miss(float x, float z, float halfX, float halfZ)
        {
            float half = Math.Min(halfX, halfZ);
            float a = Math.Max(0f, Math.Abs(x) - halfX + half), b = Math.Max(0f, Math.Abs(z) - halfZ + half);
            return (float)Math.Sqrt(a * a + b * b);
        }

        // OLD SMOKE NEEDS FEWER NODES: every time its age doubles, every second node goes. Which ones is fixed by their number (order) in the chain, and a node slides
        // to the middle between its neighbours before it goes, so nothing jumps. (Chosen by distance, one node less changed the choice of all after it: whole
        // lumps of smoke vanished and came back.) Its neighbours are the nodes order - Stride and order + Stride: they stay twice as long.
        public static int Stride(int order) { return order == 0 ? 1 << 20 : order & -order; }              // 1, 2, 1, 4, 1, 2, 1, 8 ...; the first node stays
        public static float GoneAge(int order, float every) { return 5f * every * Stride(order); }
        public static float Slide(int order, float every, float age)                                        // 0 = in its own place, 1 = between its neighbours
        {
            float x = Math.Max(0f, Math.Min(1f, (age / GoneAge(order, every) - 0.6f) / 0.4f));
            return x * x * (3f - 2f * x);
        }

        // The share of the trail that stays in the air when a rocket flies into its own exhaust (into = its speed along the exhaust, m/s: a landing burn), or stands on it close
        // to the ground: the jet takes the rest down and it runs out over the ground (THE GROUND, or DustLaw). In full it hid the rocket that lands.
        public static float LeftBehind(float into, bool nearGround)
        {
            float braking = Math.Max(0f, Math.Min((into - 2f) / 10f, 1f)), standing = nearGround ? Math.Max(0f, Math.Min((into + 4f) / 4f, 1f)) : 0f;
            return 1f - 0.88f * Math.Max(braking, standing);
        }

        // s: how long a pattern of lobes is carried by the jet before a new one takes over (TrailCapsules.shader, FlowingLobes). At 0.8 s the lobes of a pad flickered: they
        // came in torn pieces, filled up and were gone. At most this many radii in one cycle, or the pattern is squeezed into stripes.
        public const float FlowPeriod = 2f, FlowReach = 2.5f;
        public static float Carried(float speed, float radius) { return Math.Min(speed, FlowReach * radius / FlowPeriod); }      // the speed at which the pattern is seen to move

        // The jet out of an opening sways and pulses. Without it all smoke of a pad that stands still would run along one line: a smooth cone.
        // Swing to the side and up (as tangents), and the speed as a factor.
        public static void Sway(float time, int exit, out float side, out float up, out float speed)
        {
            side = 0.30f * Wave(time * 0.9f, exit * 3 + 101) + 0.16f * Wave(time * 2.3f, exit * 3 + 102);
            up = 0.12f + 0.10f * Wave(time * 1.1f, exit * 3 + 103);
            speed = 1f + 0.35f * Wave(time * 1.7f, exit * 3 + 104);
        }

        // smooth noise in [-1, 1]
        private static float Wave(float x, int seed)
        {
            int i = (int)Math.Floor(x); float f = x - i; f = f * f * (3f - 2f * f);
            return Hash(i, seed) * (1f - f) + Hash(i + 1, seed) * f;
        }
        private static float Hash(int i, int seed) { unchecked { int h = i * 374761393 + seed * 668265263; h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffff) / 32767.5f - 1f; } }
    }
}
