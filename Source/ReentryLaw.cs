using System;

namespace RaymarchedPlumeTrails
{
    // When the air round a vessel glows, and how. No Unity types: Tools/test_reentry.ps1 compiles it alone.
    internal static class ReentryLaw
    {
        // The speeds follow the size of the world (a low orbit is 2.4 km/s at Kerbin, 7.9 at Earth), or a stock reentry would never glow. Below 900 m/s no air does.
        public static float GlowsFrom(double lowOrbit) { return (float)Math.Max(0.5 * lowOrbit, 900.0); }

        // brightness 0..2 of the plasma; speed m/s against the air, density kg/m3, lowOrbit = speed of an orbit at the surface
        public static float Strength(double speed, double density, double lowOrbit)
        {
            return Strength(speed, density, lowOrbit, 0.5 * density * speed * speed);
        }

        // Dynamic pressure in Pa. Scale the visual thresholds with orbital speed.
        public static float Strength(double speed, double density, double lowOrbit, double pressure)
        {
            double from = GlowsFrom(lowOrbit), full = 1.9 * from, share = speed / full;
            if (density <= 0.0 || speed <= from) return 0f;
            // the heat of the flow goes with v^3 sqrt(density) (Sutton and Graves), here against that of a full-speed entry in air of 2e-5 kg/m3
            double flux = share * share * share * Math.Sqrt(density / 2e-5);
            double q = Math.Min(1.0, Math.Max(0.0, (pressure / (full * full) - 1e-6) / 4e-5));
            return (float)(q * q * (3.0 - 2.0 * q) * Math.Min((speed - from) / (full - from), 1.0) * Math.Sqrt(Math.Min(flux, 4.0)));
        }

        // Four slices per solve, 59 along the wake. Target a tenth of the
        // airspeed, limiting apparent motion so that vortices remain visible.
        public static float Rate(double speed, float length)
        {
            return (float)Math.Min(60.0, Math.Max(18.0, 0.1 * speed * 59.0 / (4.0 * Math.Max(length, 1.0))));
        }

        // 0 = dense air, orange; 1 = thin air, pink
        public static float Thin(double density) { return (float)Math.Min(Math.Max(Math.Log(1e-3 / Math.Max(density, 1e-12)) / Math.Log(1e-3 / 2e-5), 0.0), 1.0); }

        // how far behind the vessel the wake is drawn (m)
        public static float Wake(float straight, float radius) { return 6f * (straight + 2f * radius) + 24f * radius; }
    }
}
