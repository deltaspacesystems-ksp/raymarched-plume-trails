using System;

namespace RaymarchedPlumeTrails
{
    // THE DUST AN ENGINE BLOWS OFF THE GROUND. The exhaust presses on the ground with thrust / area of the jet there (Pressure). Above a limit it tears dust loose and
    // throws it out along the ground on all sides, as single puffs (CryoLaw.Vapour, drawn by ColdVapour). Air stops them within some ten metres: they pile up into a
    // rolling wall that hangs for seconds. Without air nothing stops them: flat fast streaks, gone as soon as the engine is off (what the crews of Apollo saw).
    // No Unity types here: Tools/test_dust.ps1 and the offline preview run this code outside the game.
    internal static class DustLaw
    {
        private static float Mix(float a, float b, float t) { return a + (b - a) * Math.Max(0f, Math.Min(t, 1f)); }

        // air = density of the air, 1 = Kerbin at sea level. In a vacuum the exhaust fans out at once.
        public static float JetRadius(float nozzleRadius, float height, float air) { return nozzleRadius + Mix(0.35f, PadJet.Spread, Root(air)) * Math.Max(height, 0f); }
        public static float Pressure(float thrustKN, float jetRadius) { return thrustKN * 1000f / (float)(Math.PI * jetRadius * jetRadius); }      // Pa

        // 0 = the ground holds, 1 = as much dust as there can be. Regolith is loose: Apollo 11 (12 kN when it landed) raised the first at 20 to 30 m
        public static float Raised(float pressure, float air)
        {
            float first = Mix(30f, 1500f, Root(air));
            return Math.Max(0f, Math.Min((pressure / first - 1f) / 4f, 1f));
        }

        public const int Most = 120;                 // puffs in the air at once
        public static float PerSecond(float air) { return Most / Life(air); }
        private static float Life(float air) { return Mix(2.2f, 6f, Root(air)); }

        // the colour of the dust from the colour of the ground: under grass there is brown earth, and fine dust is paler than what it comes from (its grains cast no
        // shadows on each other and let light through)
        public static void Colour(ref float r, ref float g, ref float b)
        {
            float green = Math.Max(g - Math.Max(r, b), 0f);
            r = Pale(r + 0.95f * green); g = Pale(g - 0.2f * green); b = Pale(b + 0.3f * green);
        }
        private static float Pale(float ground) { return Math.Min(1.55f * ground + 0.06f, 1f); }

        // how wide the jet is once the air has slowed it to the pressure that carries dust off (50 kPa): a big rocket raises a big cloud, however narrow its nozzles
        public static float Size(float thrustKN, float jetRadius) { return Math.Max(jetRadius, (float)Math.Sqrt(thrustKN * 1000f / (Math.PI * 5e4))); }

        // a puff at the edge of the jet, size = Size(); dice 0..1 make them uneven
        public static CryoLaw.Vapour Puff(float size, float raised, float air, float diceSize, float diceSpeed)
        {
            float thick = Root(air), life = Life(air), billow = thick * (float)Math.Sqrt(size);
            return new CryoLaw.Vapour
            {
                radius = (0.25f + 0.25f * diceSize) * size + 0.15f, speed = Mix(70f, 45f, thick) * (0.5f + 0.5f * raised) * (0.7f + 0.6f * diceSpeed), mixingLoss = Mix(0.75f, 0f, thick),
                spread = 0.55f * billow, fall = -0.7f * billow, life = life, dry = 0.6f * life, every = Mix(0.25f, 0.4f, thick), longest = Mix(6f, 1.2f, thick) * size,
                depth = raised * Mix(0.9f, 3f, thick)
            };
        }

        private static float Root(float air) { return (float)Math.Sqrt(Math.Max(0f, Math.Min(air, 1f))); }
    }
}
