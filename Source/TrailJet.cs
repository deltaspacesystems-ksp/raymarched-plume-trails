using System;

namespace RaymarchedPlumeTrails
{
    // THE JET OF A NOZZLE: ONE law for how far the fresh smoke is thrown and how much wider it gets on the way.
    // A round jet entrains the air around it: its radius grows by Entrainment metres per metre travelled, and as it keeps its momentum while taking in mass its
    // speed falls like (r0 / r)^2. Together:   r(t)^3 = r0^3 + 3 a U r0^2 t,   distance from the nozzle x = (r - r0) / a.
    // So smoke can never be far from where it left the flame and still be thin: it has moved 1 / a = 5 metres for every metre it has widened.
    // The smoke of the trail starts where the flame ends ('start' metres from the nozzle): it continues the jet from there.
    // No Unity types here: Tools/test_trail_jet.ps1 runs this code outside the game.
    internal struct TrailJet
    {
        public const float Entrainment = 0.2f;
        public const float StillSpeed = 3f;          // m/s: slower than this the jet is lost in the turbulence of the air and pushes no more

        public float nozzleRadius, speed, startRadius, stopRadius, mixingLoss;
        private float EntrainmentRate { get { return Entrainment * (1f - mixingLoss); } }

        public static TrailJet Make(float nozzleRadius, float releaseSpeed, float startDistance)
        {
            return Make(nozzleRadius, releaseSpeed, startDistance, 1f);
        }

        public static TrailJet Make(float nozzleRadius, float releaseSpeed, float startDistance, float relativeAirDensity)
        {
            TrailJet j = default(TrailJet);
            j.nozzleRadius = Math.Max(nozzleRadius, 0.05f);
            j.speed = Math.Max(releaseSpeed, 0f);
            // Thin air entrains less mass. Keep a minimum mixing rate for the visual trail.
            j.mixingLoss = 0.35f * (1f - (float)Math.Sqrt(Math.Max(0f, Math.Min(relativeAirDensity, 1f))));
            j.startRadius = j.nozzleRadius + j.EntrainmentRate * Math.Max(startDistance, 0f);
            j.stopRadius = Math.Max(j.nozzleRadius * (float)Math.Sqrt(j.speed / StillSpeed), j.startRadius);
            return j;
        }

        // how much wider the jet is, 'age' seconds after the smoke passed the start point
        public float Growth(float age)
        {
            if (age <= 0f || speed <= 0f) return 0f;
            double r0 = nozzleRadius, rs = startRadius;
            double volume = rs * rs * rs + 3.0 * EntrainmentRate * speed * r0 * r0 * age;
            double limit = stopRadius;
            // A margin around the transition keeps the original rounding near the cap.
            if (volume >= limit * limit * limit * 1.000000001) return stopRadius - startRadius;
            double radius = Math.Pow(volume, 1.0 / 3.0);
            return (float)(Math.Min(radius, limit) - rs);
        }

        // how fast it still runs at that age (m/s); 0 once the jet is lost in the air
        public float SpeedAt(float age)
        {
            float r = startRadius + Growth(age);
            return r >= stopRadius ? 0f : speed * (nozzleRadius / r) * (nozzleRadius / r);
        }

        // how far the smoke has moved along the jet beyond the start point
        public float Travel(float age) { return Growth(age) / EntrainmentRate; }

        public float MaxTravel { get { return (stopRadius - startRadius) / EntrainmentRate; } }

        // the age at which the smoke has travelled 'distance' beyond the start point (infinite if it never gets that far)
        public float AgeAt(float distance)
        {
            if (distance <= 0f) return 0f;
            if (speed <= 0f || distance > MaxTravel) return float.PositiveInfinity;
            double r0 = nozzleRadius, rs = startRadius, r = rs + EntrainmentRate * distance;
            return (float)((r * r * r - rs * rs * rs) / (3.0 * EntrainmentRate * speed * r0 * r0));
        }

        // The share of the trail that stays in the air when a rocket flies into its own exhaust (into = its speed along the exhaust, m/s: a landing burn). In full it
        // hid the rocket that lands.
        public static float LeftBehind(float into) { return 1f - 0.88f * Math.Max(0f, Math.Min((into - 2f) / 10f, 1f)); }

        // THE HANDOFF of nozzles standing 'spacing' apart to their common column, the LATER of two moments: a strand (born smokeRadius wide) has widened to 0.6 of the
        // spacing, and the jet has run ten spacings. A width it never reaches does not count; if it never runs ten spacings (our jet stops), the strands stay apart for
        // HandoffMax. Kept between HandoffMin and HandoffMax seconds.
        public const float HandoffWidth = 0.6f, HandoffSpacings = 10f, HandoffMin = 0.3f, HandoffMax = 3f;
        public float HandoffAge(float spacing, float smokeRadius)
        {
            spacing = Math.Max(spacing, 0f);
            float widened = AgeAt(Math.Max(HandoffWidth * spacing - smokeRadius, 0f) / EntrainmentRate);
            float travelled = AgeAt(HandoffSpacings * spacing);
            float age = 0f;
            if (!float.IsPositiveInfinity(widened)) age = widened;
            if (!float.IsPositiveInfinity(travelled)) age = Math.Max(age, travelled);
            else age = Math.Max(age, HandoffMax);
            return Math.Min(Math.Max(age, HandoffMin), HandoffMax);
        }

        // The strands reach past the start of the column, so there is never a gap between them: a tenth more of the way, which under this law (way ~ age^(1/3)) is
        // about a third more of the time; never less than 0.2 s.
        public static float MemberEndAge(float handoffAge) { return handoffAge + Math.Max(0.2f, 0.33f * handoffAge); }

        // WHICH PART OF A SEGMENT IS DRAWN when its smoke is only shown for some ages: a segment is CUT at that age, never faded (two half faded shapes do not add up:
        // the noise ate them both and left a hole). Ages in seconds, the older end first. fromAge = false: shown while age < limit (the strand of one nozzle);
        // true: shown from age >= limit (the common column). Returns false if nothing of it is shown; else the shown part is [u0, u1] along older -> newer.
        public static bool AgeWindow(float olderAge, float newerAge, float olderLimit, float newerLimit, bool fromAge, out float u0, out float u1)
        {
            u0 = 0f; u1 = 1f;
            float a = olderAge - olderLimit, b = newerAge - newerLimit;
            if (!fromAge) { a = -a; b = -b; }             // now: shown where the value is >= 0
            if (a >= 0f && b >= 0f) return true;
            if (a < 0f && b < 0f) return false;
            float cross = a / (a - b);
            if (a < 0f) u0 = cross; else u1 = cross;
            return true;
        }
    }
}
