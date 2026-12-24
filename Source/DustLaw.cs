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

        // THE CLOUD of it in thick air (LaunchSmokeController.EmitGround): cold, so it rolls out lower and slower than the hot smoke and hangs, thinning for half a minute
        public const float CloudLife = 26f, CloudThins = 11f, CloudLift = 0.5f, CloudSpeed = 0.6f, CloudMixing = -0.4f;
        public static float CloudDensity(float thrustKN, float nozzleRadius, float height, float air) { return 0.9f * Raised(Pressure(thrustKN, JetRadius(nozzleRadius, height, air)), air); }

        public const int Most = 120;                 // puffs in the air at once
        public static float PerSecond(float air) { return Most / Life(air); }
        private static float Life(float air) { return Mix(2.2f, 6f, Root(air)); }

        // the colour of the dust from the colour of the ground: under grass there is brown earth, and fine dust is paler than what it comes from (its grains cast no
        // shadows on each other and let light through)
        public static void Colour(ref float r, ref float g, ref float b)
        {
            float green = Math.Max(g - Math.Max(r, b), 0f);
            r = Pale(r + 0.95f * green); g = Pale(g - 0.6f * green); b = Pale(b + 0.3f * green);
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
                spread = 0.55f * billow, fall = -0.7f * billow, life = life, dry = 0.6f * life, every = Mix(0.125f, 0.2f, thick), longest = Mix(6f, 1.2f, thick) * size,
                depth = raised * Mix(0.9f, 3f, thick)
            };
        }

        // WHAT LANDS throws up a ring of puffs, as wide as its energy allows (kJ = t m2/s2): the ground or the water gives way until it is used up
        public static int BurstPuffs(bool sea) { return sea ? 24 : 12; }
        // how steeply they go up (1 = 45 degrees): out over the ground; off the sea higher, and every third one nearly straight up from the middle
        public static float BurstRise(int puff, bool sea) { return !sea ? 0.35f : puff % 3 == 0 ? 3.5f : puff % 3 == 1 ? 0.7f : 1.4f; }
        public const float LeastBurst = 0.35f;       // m: smaller ones are not worth drawing
        public static float Burst(float energy) { return Math.Min(0.5f * (float)Math.Pow(Math.Max(energy, 0f), 1.0 / 3.0), 12f); }

        // one puff of it, hit = how fast it came down (m/s). The hole in the water throws it out until it closes, so a big splash stays a column for a second. Water and whatever flies in a vacuum come down again as fast as they fall, dust hangs in the air
        public static CryoLaw.Vapour BurstPuff(float size, float hit, bool sea, float air, float gravity, float diceSize, float diceSpeed)
        {
            float thick = Root(air);
            CryoLaw.Vapour p = new CryoLaw.Vapour
            {
                radius = (0.3f + 0.25f * diceSize) * size, speed = Math.Min((sea ? 1.5f : 1f) * hit + 2f, 40f) * (0.6f + 0.6f * diceSpeed), mixingLoss = Mix(0.75f, sea ? 0.7f : 0f, thick),
                spread = 0.3f * thick * (float)Math.Sqrt(size), every = 0.075f, depth = Mix(1.8f, 2.2f, thick)
            };
            if (sea) { p.radius *= 0.6f; p.spread = 0.25f; p.every = 0.45f * (float)Math.Sqrt(size / gravity); p.longest = 3f * size; p.depth = 3f; p.settle = 1.2f; p.life = Airborne(p.speed, gravity) + 1.2f; }
            else if (air < Vacuum) { p.mixingLoss = 1f; p.spread = 0.12f * p.speed; p.settle = 30f; p.life = Airborne(p.speed, gravity) + 0.3f; }
            else p.life = 4f + 0.4f * size;
            p.fall = p.settle > 0f ? gravity * p.settle : -0.15f * thick;
            p.dry = 0.7f * p.life;
            return p;
        }
        private const float Vacuum = 0.01f;
        // s until something thrown up at 45 degrees is down again
        private static float Airborne(float speed, float gravity) { return Math.Min(1.4f * speed / Math.Max(gravity, 0.1f), 8f); }

        // WHEELS lift dust once they roll faster than a walk, all there is at some 15 m/s (without air at 5). It leaves the tyre upwards; the air behind the vehicle whirls it wide,
        // without air it is a low fan that falls back at once (the rover of Apollo).
        public const int WheelPuffs = 25;            // a second, of all wheels of a vessel together
        public static float Rolled(float speed, float air) { float first = Mix(0.7f, 2.5f, Root(air)); return Math.Max(0f, Math.Min((speed - first) / Mix(4f, 12f, Root(air)), 1f)); }
        public static CryoLaw.Vapour WheelPuff(float wheelRadius, float speed, float air, float gravity, float diceSize, float diceSpeed)
        {
            float thick = Root(air), thrown = Math.Min(Mix(0.45f, 0.2f, thick) * speed, 12f) * (0.5f + 0.5f * diceSpeed);
            CryoLaw.Vapour p = new CryoLaw.Vapour
            {
                radius = 0.55f * wheelRadius * (0.7f + 0.6f * diceSize) + 0.1f, speed = thrown, mixingLoss = Mix(0.75f, 0f, thick), spread = thick * (0.4f + 0.06f * Math.Min(speed, 40f)),
                every = 0.05f, depth = Rolled(speed, air) * Mix(2.6f, 3.2f, thick)
            };
            if (air < Vacuum) { p.mixingLoss = 1f; p.spread = 0.2f * thrown; p.settle = 30f; p.fall = 30f * gravity; p.life = Airborne(thrown, gravity) + 0.3f; } else { p.fall = -0.1f; p.life = 4f; }
            p.dry = 0.8f * p.life;
            return p;
        }

        private static float Root(float air) { return (float)Math.Sqrt(Math.Max(0f, Math.Min(air, 1f))); }
    }
}
