using System;

namespace RaymarchedPlumeTrails
{
    // THE FLAME TRENCH OF A LAUNCH PAD: how much of the exhaust falls into it and how it comes out of the openings at its ends. From there the smoke follows the law
    // of every other jet (TrailJet). No Unity types here: Tools/test_pad_jet.ps1 and the offline preview run this code outside the game.
    internal static class PadJet
    {
        public const float Spread = 0.12f;           // metres of radius per metre of way: a free jet of exhaust
        public const float HotDensity = 0.6f;        // kg/m3: exhaust mixed with steam and air
        public const float Kept = 0.12f;             // the share of the momentum left after the turn in the trench. Set by eye, not measured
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

        // What the smoke of an opening does: the liquid engines leave steam (thinner, gone sooner), the solid motors thick smoke. Set by eye.
        // It ends when the rocket is high enough that hardly any of its exhaust reaches the trench.
        public static float Density(float exitSpeed, float share, bool solid) { return (solid ? 1f : 0.6f) * Math.Min(exitSpeed / 40f, 1f) * Math.Min(share / 0.1f, 1f); }
        public static float Life(bool solid) { return solid ? 100f : 50f; }                                  // seconds
        public static float Lift(bool solid) { return solid ? 1.6f : 2.4f; }                                 // m/s: hot and wet, it rises faster than the trail
        public static float Interval(int exits) { return 0.1f * Math.Max(exits, 2); }                       // seconds between two nodes of one opening
        public static float Expansion(float stopRadius) { return 1.1f * stopRadius / 45f; }                 // of the trail's own final width (CapsuleTrail.JetRadius)
        public const float LampPower = 3f;
        public static float LampRange(float exitRadius) { return 12f * exitRadius; }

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
