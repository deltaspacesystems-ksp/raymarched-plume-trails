using System;

namespace RaymarchedPlumeTrails
{
    // COLD PROPELLANT: the rime on a tank and the white vapour it gives off. Both are water out of the air: none without moist air. The rime reaches as high as the liquid
    // stands inside. No Unity types here: Tools/test_cryo.ps1 and the offline preview run this code outside the game. The times are set by eye: real rime takes an hour.
    internal static class CryoLaw
    {
        public struct Frost { public float line, thick; }                 // how high it reaches (share of the height of the tank), how thick it is (0..1)

        public const float LeastFill = 0.02f;                             // less than this in the tank does not keep it cold
        public const float Climb = 6f, Grow = 45f, Thaw = 90f;            // s: the line follows a rising level; bare metal gets its rime; warm metal loses it
        public const float Shaken = 0.55f, ShakeTime = 1.5f;              // the share that stays on when the engines light, and the time the rest takes to fall off

        // moist 0..1 = how much water the air has to give (Moist), firing = the engines of the rocket run, pressure = dynamic pressure (kPa), hot = K above the air
        public static Frost Step(Frost f, float fill, float moist, bool firing, float pressure, float hot, float dt)
        {
            bool cold = fill > LeastFill;
            float level = cold ? fill : 0f;
            if (level > f.line) f.line += (level - f.line) * Part(dt * moist, Climb);
            else f.line += (level - f.line) * Part(dt, Thaw);
            if (cold && !firing) f.thick += (1f - f.thick) * Part(dt * moist, Grow);
            if (!cold) f.thick -= f.thick * Part(dt, Thaw);
            if (firing && f.thick > Shaken) f.thick += (Shaken - f.thick) * Part(dt, ShakeTime);
            float torn = Math.Max(pressure, 0f) / 25f / 40f + Math.Max(hot - 60f, 0f) / 200f / 8f;      // 1/s: the wind (half a minute at max q), the heat of a reentry
            f.thick -= f.thick * Part(dt * torn, 1f);
            return f;
        }

        // WHAT FALLS OFF comes down as thin plates: how many when 'lost' of the thickness goes, how large (m; dice 0..1), and how fast they fall in the end (m/s)
        public static float Plates(float lost) { return 400f * Math.Max(lost, 0f) / (1f - Shaken); }
        public static float PlateSize(float tankRadius, float dice) { return tankRadius * (0.035f + 0.18f * dice * dice * dice); }
        public const float IceFalls = 8f;

        public static float Moist(float relativeAirDensity, bool ocean) { return Math.Max(0f, Math.Min(relativeAirDensity, 1f)) * (ocean ? 1f : 0.15f); }

        // THE VAPOUR leaves as single puffs. Each is thrown by its jet (TrailJet), carried by the wind, sinks to the ground, because it is colder than the air, and
        // dries up in seconds.
        public struct Vapour
        {
            public float radius, speed, spread, fall, life, dry, every, depth;      // m, m/s, m/s wider, m/s down, s, s, s between two puffs, optical depth when it is new
            public float settle;                                                    // s: how long it falls like a stone until the air holds it at 'fall'; 0 = at once
            public float mixingLoss, longest;                                       // TrailJet.mixingLoss (thin air stops it later, 1 = nothing does); m: the most it is stretched, 0 = no limit
            public TrailJet Jet { get { TrailJet j = TrailJet.Make(radius, speed, 0f); j.mixingLoss = mixingLoss; return j; } }
            // A puff is what came out during twice 'every' seconds: its front has run for 'age', its end for that much less. It reaches from the one to the other, so every
            // place of the stream lies in two puffs, one thinning out where the other is thickest (end to end they were a string of balls), and none is behind its outlet
            public float Tail(float age) { return Math.Max(age - 2f * every, 0f); }
            public float Way(float age) { return mixingLoss < 1f ? Jet.Travel(age) : speed * age; }
            public float Falls(float age) { return settle > 0f ? fall * (age - settle * (1f - (float)Math.Exp(-age / settle))) : fall * age; }
            public float RadiusAt(float age) { return radius + 0.5f * (Jet.Growth(age) + Jet.Growth(Tail(age))) + spread * age; }
            public float Shorten(float half) { return longest > 0f && half > longest ? longest / half : 1f; }      // half of the length (m) -> by how much it is cut
            // it is all there once it has moved by its own radius: a slow one that was there at once would pop up
            public float DepthAt(float age) { return age >= life ? 0f : depth * Math.Min(age * (speed + Wind) / radius, 1f) * (float)Math.Exp(-age / dry) * (1f - age / life); }
        }
        public const float Wind = 2.5f;                                   // m/s: the game has no wind; without any the vapour would hang where it came out
        // m: how far the gusts have carried a puff off its line, along the wind (0), across it (1) and up (2); those that left one after another go together
        public static float Wander(float born, float age, int way) { return (way == 2 ? 0.3f : 0.7f) * age * Wave(born * 0.13f, 411 + way); }

        // the vents let the gas out in long uneven puffs: 0 = shut, 1 = open
        public static float Open(float time, int vent)
        {
            float x = (Wave(time * 0.16f, vent * 7 + 11) + 0.35f * Wave(time * 0.9f, vent * 7 + 12) + 0.35f) / 0.5f;
            return Math.Max(0f, Math.Min(x, 1f));
        }
        // Many tanks share the puffs there are (ColdVapour.Most): each then lets go fewer and longer ones, so none of the streams is torn. outlets = of the whole rocket
        public const int Uncrowded = 8;
        public static float Crowd(int outlets) { return Math.Max(1f, outlets / (float)Uncrowded); }
        public static Vapour Rarer(Vapour v, float crowd) { v.every *= crowd; return v; }
        public static Vapour Vent(float tankRadius) { return new Vapour { radius = 0.09f * tankRadius, speed = 90f, spread = 0.42f, fall = 0.9f, life = 16f, dry = 5.5f, every = 0.45f, depth = 3.4f }; }

        // the air at the cold wall runs down it in wisps that wander round the tank
        public static Vapour Wisp(float tankRadius) { return new Vapour { radius = 0.3f * tankRadius + 0.3f, spread = 0.1f, fall = 3f, life = 9f, dry = 4f, every = 1.5f, depth = 1f }; }
        public static float WispAngle(float time, int wisp) { return 2f * (float)Math.PI * (0.618f * wisp + 0.25f * Wave(time * 0.07f, wisp * 5 + 211)); }

        // THE ENGINES ARE CHILLED once the tanks are more than half full: what runs through them falls out as a cloud under the rocket and pools on the ground
        public const int Pools = 3;
        public static float Chill(float fill) { return Math.Max(0f, Math.Min((fill - 0.5f) / 0.3f, 1f)); }
        public static Vapour Column(float tankRadius) { return new Vapour { radius = 0.65f * tankRadius, spread = 0.2f, fall = 3.5f, life = 9f, dry = 9f, every = 1.2f, depth = 1.4f }; }
        public static Vapour Pool(float tankRadius) { return new Vapour { radius = 0.55f * tankRadius, speed = 8f, spread = 0.25f, fall = 0f, life = 24f, dry = 10f, every = 2f, depth = 1.8f }; }
        public static float PoolAngle(float time, int pool) { return 2f * (float)Math.PI * (pool / (float)Pools + 0.12f * Wave(time * 0.11f, pool * 5 + 311)); }

        private static float Part(float time, float constant) { return 1f - (float)Math.Exp(-Math.Max(time, 0f) / constant); }

        // smooth noise in [-1, 1]
        private static float Wave(float x, int seed)
        {
            int i = (int)Math.Floor(x); float f = x - i; f = f * f * (3f - 2f * f);
            return Hash(i, seed) * (1f - f) + Hash(i + 1, seed) * f;
        }
        private static float Hash(int i, int seed) { unchecked { int h = i * 374761393 + seed * 668265263; h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffff) / 32767.5f - 1f; } }
    }
}
