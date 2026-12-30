using System;

namespace RaymarchedPlumeTrails
{
    // When the air round a vessel glows, and how. No Unity types: Tools/test_reentry.ps1 compiles it alone.
    internal static class ReentryLaw
    {
        // Brightness 0..2 of the plasma. Speed in m/s against the air, density in kg/m3, lowOrbit = speed of an orbit at the surface (2.4 km/s at Kerbin, 7.9 at Earth),
        // climb = rising speed / speed.
        public static float Strength(double speed, double density, double lowOrbit, double climb = 0.0)
        {
            return At(speed, density, lowOrbit, 0.5 * density * speed * speed, climb);
        }

        // the same with the dynamic pressure (Pa) known
        public static float At(double speed, double density, double lowOrbit, double pressure, double climb = 0.0)
        {
            // On the way down it glows until about 1 km/s at Kerbin and 1.3 at a world like Earth: half the orbit speed there would be 4 km/s, far too early.
            // A rocket on its way up is as fast in the same air, but has no glow: it keeps the higher limit.
            double full = Math.Max(0.95 * lowOrbit, 1710.0), up = Math.Min(Math.Max((climb - 0.03) / 0.09, 0.0), 1.0);
            double from = Math.Max(Math.Min(0.4 * lowOrbit, 1300.0), 900.0); from += up * (Math.Max(0.5 * lowOrbit, 900.0) - from);
            if (density <= 0.0 || speed <= from) return 0f;
            double range = Math.Min(full - from, 1500.0 + up * full), share = speed / Math.Min(full, 5500.0);
            // the heat of the flow goes with v^3 sqrt(density) (Sutton and Graves), here against that of a full-speed entry in air of 2e-5 kg/m3
            double flux = share * share * share * Math.Sqrt(density / 2e-5);
            double q = Math.Min(1.0, Math.Max(0.0, (pressure / (full * full) - 1e-6) / 4e-5));
            return (float)(q * q * (3.0 - 2.0 * q) * Math.Pow(Math.Min((speed - from) / range, 1.0), 0.7 + 0.3 * up) * Math.Sqrt(Math.Min(flux, 4.0)));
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
