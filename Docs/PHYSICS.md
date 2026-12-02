# Real-physics smoke model (experimental, 2 X 2026)

Switch: debug menu -> "Real physics: entrainment, buoyancy, wind, wall jet". Off by default; the old kinematic model
is untouched for comparison. Code: `Source/PuffPhysics.cs` (equations), `SmokeVolumeGroup.AddPhysicalJetPuff /
StepPhysicalPuff` (game side), `LaunchSmokeController` (jet parameters per emission).

## What a puff is
A parcel of exhaust gas that obeys conservation of mass, momentum and heat. State: velocity (surface frame), total
mass M, exhaust mass Me, temperature T. Radius follows from M and the ideal-gas density of the mixture at the
ambient pressure. Nothing is fitted to a look.

## Equations
* **Entrainment** (Morton, Taylor & Turner 1956; Turner 1973): dM/dt = rho_a * 4 pi r^2 * alpha * |v - v_wind|.
  alpha = 0.055 for a momentum jet (Fischer et al. 1979: 0.0535-0.057), 0.25 for a buoyant thermal (Turner 1973),
  blended by forced velocity / (forced + sqrt(g' r)). A small ambient-turbulence floor (0.15 m/s) keeps a resting
  parcel growing slowly.
* **Momentum**: (M + k rho_a V) dv/dt = dM/dt (v_wind - v) + (rho_a - rho_p) V g, k = 0.5 (added mass of a sphere).
  Entrained air arrives with the wind velocity, so deceleration and wind-bending are the same mechanism.
* **Heat**: mass-weighted mixing T' = (M T + dM T_a)/(M + dM); dry-adiabatic cooling g/cp = 9.8 K/km while rising,
  so a stable layer / inversion stops the rise by itself. Ambient P, T, rho come from the body's real atmosphere.
* **Release** (the point where the jet has become smoke): turbulent-jet entrainment of Ricou & Spalding (1961),
  mdot(x)/mdot0 = 0.32 (x/d) sqrt(rho_a/rho_e). The parcel is diluted and cooled by that factor and, by momentum
  conservation, slowed by it. mdot0 = thrust / ve, exhaust T = 2000 K (solid motor), R_exhaust = 354 J/kg/K.
* **Wind**: neutral-layer logarithmic profile u(z) = u10 ln(z/z0)/ln(10/z0), direction from the drift setting.
* **Ground / surfaces**: a parcel does not bounce like a ball. Normal momentum becomes a WALL JET along the surface
  (fraction 0.9 of the normal speed), a small rebound remains (restitution 0.1), wall friction slows the tangential
  flow. Surfaces are real scene colliders (pad, trench, buildings) via raycast with the true surface normal, so a
  slanted deflector turns the flow along its slope and walls confine it; terrain / sea level is the fallback.

## Offline check (Tools/phystest)
Pad, no wind: after 1 s the cloud is 15 m radius at 64 m/s; 60 s: 65 m, 3.6 m/s; it lifts ~150 m in 2 min.
Flight at 3 km: jet slows 262 -> 67 m/s in the first second (dilution x10 -> x86).

## References
* Morton, Taylor, Turner (1956), Turbulent gravitational convection from maintained and instantaneous sources.
* Turner (1973), Buoyancy Effects in Fluids. Scorer (1957) on thermals.
* Fischer, List, Koh, Imberger, Brooks (1979), Mixing in Inland and Coastal Waters (jet/plume alpha).
* Ricou & Spalding (1961), Measurements of entrainment by axisymmetrical turbulent jets, JFM 11.
* Briggs plume-rise family as used for rocket exhaust ground clouds, e.g. the REEDM model (NASA, shuttle launch
  support) and "Atmospheric dispersion modeling to simulate rocket exhaust clouds" (WIT Press CMEM 2015):
  initial radius 3.5 m, entrainment gamma 0.33-0.64, stability parameter s = (g/theta) dtheta/dz.
* NASA TP-1041 (buoyant exhaust cloud rise model, scanned).
* Wall jets: radial wall-jet decay ~ r^-1.1, half-width grows linearly (impinging-jet literature; Glauert 1956).
* Pasquill-Gifford / Briggs dispersion coefficients for later far-field spreading.

## Not modelled yet
Coanda attachment to curved surfaces, condensation / latent heat of the exhaust water, shock cells and the
potential core (the jet is entered at xs), wind from the real KSP weather mods (WindAPI), radiation, the
inversion layer from real weather data.
