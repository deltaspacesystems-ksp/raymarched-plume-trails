# TODO

## Landing / ground dust - "better KerbalFX" (parked 2026-09-29)
Goal: our own volumetric ground dust for landings and launches, modelled on KerbalFX
ImpactPuffs (bimo1d, Unlicense) and eventually replacing it. `LandingCloudEnabled` is OFF by
default until this is rebuilt; the old ray-chain splash code stays in place, opt-in.

- Expanding radial dust DISC/ring computed in the shader (not capsule chains, which give thin
  worms/domes): turbulent edge, radial streaks, thickness that lofts with size.
- KerbalFX rules to carry over: reach 10 m (low thrust) to 28 m (full), falloff (1-d/reach)^3
  with 0.04 emit threshold, exhaust must point into the surface (dot >= 0.18), surface not a
  wall, alpha up to ~0.25, size peaks ~1.9x mid-life then shrinks to 0.18x, thrust scaling
  pow(T/180, 0.6) clamped 0.35..3.8 and engine-count scaling.
- Surface colour from biome/terrain (KerbalFX blend 0.32), later mixed with plume colour.
- Water vs ground vs flame-deflector distinction; giant water-vapour cloud on water.
- Ideas to beat KerbalFX: dust that casts shadow / occludes terrain, ring that slows and
  mixes with the engine plume.

## Ideas from KSA's volumetric trail shader (read 2026-09-29, ideas only - do not copy code)
Same architecture as ours (SDF capsule segments, raymarched, no particles). In priority order:
1. **[DONE 29 IX] Threshold erosion instead of additive detail** (Horizon Zero Dawn 2015). profile = 1 - r/R, LINEAR from the
   axis (0 at the surface); density = clamp((noise*maxDepth + (1-maxDepth) - (1-profile)) / (1-edgeSharpness), 0, 1).
   The visible surface is where noise crosses the profile, so it is displaced by up to R*maxDepth - the real
   surface displacement our lobe experiment lacked - while maxDepth keeps the core solid. One noise sample.
2. **[DONE 29 IX] Multiple scattering shading** (Wrenninge 2013 / Nubis 2023): scatter = Beer(dLight)*directPhase +
   BeerMS(dLight)*indirectPhase*edge, BeerMS(d) = 1/(1+0.35d+0.065d^2), edge = remap(profile, 0..1 -> 0.05..1)
   ("dark edge": rim darker, interior brighter). Replaces our constant MieFloor and the FacingShade hack.
3. **[DONE 29 IX] Ambient occlusion from the profile**: skyOcclusion = BeerMS(profile*3) - no extra density samples, would let us
   drop the 3-sample SkyVisibility march.
4. Noise scale coupled to radius and crossfaded between power-of-two scales (we now do this: SampleNoiseLOD);
   density ~ 1/R; step = 0.075*R; light-ray length = local radius (matches our LightSizeScaling).
5. Stochastic tetrahedral anti-tiling of the 3D noise (Deliot & Heitz 2018) - hides the 8-cell repetition.
6. **Expanding volumes with sphere-local noise** (their explosions): coordinate = offset/R * repetitions-per-R,
   plus upward drift and dispersal scale, optional shell profile (gas front). This is the right tool for the
   landing dust / water-vapour cloud instead of capsule chains.
7. **Temporal reprojection with per-segment motion vectors** (previous radius + previous axis point per segment) and
   a denoise pass - the real reason their images are clean at low sample counts. Big job; would also un-block our
   disabled TemporalUpscale.

## Other open items
- Engine-flame lighting on the smoke (Waterfall/RealPlume integration).
- Ground shadow (`ShadowCastStrength` is 0): dither fix is in the shader, needs a redesign.
- Per-engine configs for non-SRB engines.
- Linux/Mac shaders.

## Round-lobe silhouette (EVE-style puffs), parked 2026-09-29
Adding sphere-lobe density around the surface (LobeMix) is safe but subtle: the visible surface of a
dense plume sits at coverage ~0.01-0.1, so density added there either does little or floats as flat
flakes. To get genuinely round lobes, displace the surface itself: take the union of the capsule chain
and per-cell spheres in the DISTANCE field (smooth-min), or warp the sample point radially by the lobe
field before SpineCoverage. Evaluate cost first (Worley per density sample); the preview harness
(`-previewShape giant`, views lit/shade/close/axis) is the way to iterate.

## More ideas from KSA (read 2026-09-30, ideas only - do not copy code)
Particle system (`Shaders/Particles`, `ParticleEmitterAssets.xml`):
- **Volumetric sphere particles** (`Volumetric.frag`): each particle is a ray-marched sphere with a soft
  Gaussian density base, local-space noise (stable under camera motion), an EDGE FADE over one radius of ray
  chord (no hard geometric cut-off) and SOFT-PARTICLE clamping against scene depth. Right tool for our ground
  dust / splash instead of capsule chains. Per-particle phase eccentricity, emissive brightness, density.
- **Planet-colour dust** (`PlanetColor.comp/.frag`): particle colour is sampled from the terrain under it
  (cubemap lookup) + hue shift. Dust takes the ground colour (KerbalFX does ~0.32 blend); water splash is blue-tinted.
- **Plane collision** (`PlaneCollision.comp`): particles collide with a ground plane through the emitter origin,
  normal opposite gravity, restitution + friction, rest threshold. View-independent (screen-space collision
  jitters and fails off-screen). Our splash could use the same analytic plane instead of raycasts per tick.
- PlanetImpact emitter recipe: burst of 16 rock debris + 16 volumetric puffs, lifespan 2-3 s, opacity 5,
  puff size 0.45-0.75 m, velocity 0.75 m/s, grow-over-lifetime; Volumetric base opacity only 0.05.
Exhaust (`Shaders/VolumetricExhaust`):
- **Refraction / heat haze** (`ExhaustRefraction.frag`): simplex-noise UV distortion on a cylinder around the
  plume, view-stretch correction so the noise does not look compressed at grazing angles, stochastic noise
  scale blending, Fresnel edge fade. Cheap "air shimmer" over our flame/smoke boundary.
- **Transient LUT** (`Transients.glsl`): ignition / shutdown pulses change cone angle, density and emissive size
  along the plume and travel down it - a start-up puff and a shutdown tail. We only have a fixed tail time.
- **Plume bend / fold** (`PlumeBend.glsl`): sheared bounding volume follows a bent centreline; folded tail.
- Order-independent transparency (`ExhaustOit`) + denoise + blur mips: soft composite of overlapping volumes.
Clouds:
- **Cloud shadow volume** (`ShadowVolume.comp`, `CloudShadows.glsl`): per-column total density LUT gives cloud
  shadows on terrain - same idea as our (disabled) ground shadow; a precomputed column density is cheaper than
  a per-pixel march.
- Anti-tiling of the noise volume via octahedron-mapped stochastic triangle-grid blending (3 samples).

## Visual reference (user, 30 IX): Space Shuttle launch plume from high altitude
Target look for the whole-trail view from far away / altitude:
- A THIN, long, slightly wavy thread - far narrower relative to its length than our current cone; width roughly
  constant-to-slowly-growing along most of the length, NOT a fat teardrop.
- Bright, compact, warm-white head right behind the vehicle; the trail fades gently with age.
- Wispy, fibrous and semi-transparent edges; soft and low contrast, with light wind-bend kinks along the length.
- Wide diffuse puff only at the pad (ground cloud), clearly separate from the thin column above it.
- Sits under/among clouds and shows atmospheric haze colouring (bluish at distance).
Implications: lower far-field radius growth (tune Time to full size / Spread rate / Size at high speed),
stronger thinning (opacity) with age, a soft head highlight, aerial-perspective tint on distant smoke.
Second reference (F-15 photo, 30 IX) - clearer view of the same thing:
- The column is a STRING OF ROUND PUFFS: a clear cauliflower silhouette with lobes about as wide as the column
  itself, stacked along its length, not a smooth cone. Width is nearly constant over tens of km.
- Lit side bright white/cream; shaded side and underside WARM tan/orange (bounce from the lit cloud and the
  low sun), not grey or blue - the shade colour should be warm-neutral here.
- Puffs get smaller and thinner with height; the pad cloud is a separate, wide, low, lumpy mass.
- Sharp-ish bright rim on the sunlit edge of every lobe.

## Flame-deflector side clouds (user, 30 IX) - TODO
Five more Shuttle references. At liftoff the exhaust is split by the flame trench / deflector and two big,
WHITE, rounded, cauliflower clouds are thrown out SIDEWAYS along the trench axis (one each side of the pad,
roughly symmetric, low and wide), while a thin column rises between them. Needed alongside the column:
- two lateral ground clouds fed along the pad outflow axis (`padOutflowAxis`, see SurveyPad), emitted for the
  first seconds of the burn while the vehicle is low, sized from engine thrust/count; bright white, dense, lumpy
  (steam + smoke), slowly rising and dissipating; NOT a dome around the pad.
- they should be volumetric blobs with the same cauliflower look as the column (or the future sphere-particle dust).
Other details seen in these photos:
- the column casts a long thin SHADOW on the cloud deck below (our ground/cloud shadow, currently off);
- the exhaust head is a small hot orange/white point, sometimes with a warm glow halo around it;
- distance: column stays almost constant-width, very thin from far away; wisps/shear along its length;
- warm pink/tan tint on the smoke at low sun; bluish haze on distant parts.
Close-up of the deflector clouds (Shuttle liftoff photo, user 30 IX): the lateral clouds are huge (each several
times the vehicle's width), very lumpy, cream-white on the lit side and grey-brown in shade, rolling outward
at pad level, already big within the first 2-3 s. The vehicle sits between them with only the two bright
flames below it - no dome over the pad and almost no smoke directly under the nozzles (it is all thrown out
sideways). Cloud edges are round billows, internal light/shade is strong and warm-neutral.
Five more liftoff photos (user 30 IX) - what they add to the deflector-cloud spec:
- Timeline: at ignition (sunset photo) only a small orange fireball under the stack and a thin wisp; the side
  clouds BUILD over ~5-10 s and are huge by the time the vehicle clears the tower (~100 m). So the lateral clouds
  are emitted continuously while low and grow, not a one-off burst.
- Two asymmetric masses, not perfectly symmetric; one side often bigger; cauliflower towers with flat dark
  bottoms and bright tops (strong self-shadow, flat-ish underside resting near ground level).
- Colour: cream/peach on the sunlit side, grey-brown in shade; near the flame the smoke glows orange/yellow
  (lit by the exhaust) - engine-flame lighting of nearby smoke matters here.
- Directly under the vehicle: bright white-yellow flame column, almost no smoke; the smoke is pushed outward
  along the trench and only later rises; the column above starts narrow.
- Clouds are lumpy at several scales (big towers with small billows on them) and have a soft wispy fringe.
- Shape: each side cloud is roughly a wide mound about as tall as it is wide, NOT a thin disc.
Stock KSC flame-deflector smoke (user screenshot, 30 IX, "ugly"): two thin, semi-transparent billboard ribbons
shooting out along the trench axis at pad level, pale grey, no volume, no self-shadow. Our lateral clouds should
REPLACE them: find the stock particle emitters on the pad model (KSC launch-site object, probably ParticleSystem
/ KSPParticleEmitter children of the launchpad flame trench) and disable or fade them while our volumes are
active, restoring them afterwards. Also matches the trench axis we already derive in SurveyPad (padOutflowAxis).

## Tuning data point (user, 30 IX): thin-thread look
Puff size (MaxPuffSize) 11.26 m (default 34) and Spawn offset 32.25 m (default 15) give a thin, long, slightly
curved thread like the Shuttle reference at altitude. Other sliders in that screenshot: Detail 0.97, Detail
add-only 1.0, Edge erosion 0.85, Grain 0.70/0.80, Warp 20, Lobe size 0.07, Swirl 3.9/0.20, Noise scale 0.13,
Wind 0. Not applied as defaults yet - user is still tuning from a clean reset.

## After 0.1.4
- Re-entry smoke as an add-on to Firefly (1.0.6) through FireflyAPI (both installed on the test KSP): an ionised / ablative wake behind the vehicle - hot glow near the body cooling to a dark smoke trail, ablator colour from its emission spectrum. First read the public API of FireflyAPI.dll (what it exposes: heating values, surface positions, events) - nothing is assumed about it yet. Reuse the half-res / temporal pipeline, the spine, PlumeSpectrum.
- Physical plumes: flatten and spread on the ground (ground effect), "Waterfall + our physics" mode, vacuum far field (Simons), twilight light colour, wind shear.

- SEPARATE SMALL MOD (after the 0.1.4 release, planned over 2-3+ sessions): "keep vessel active". A part module (pod / probe core) with a PAW switch that sets the vessel's own `vesselRanges` (pack / unpack / load / unload) large, so the vessel is never packed or unloaded and keeps full physics while the user flies another vessel. Two separate vessels, each running its own kOS script (e.g. a booster landing by itself); kOS needs the vessel loaded and unpacked, the mod itself steers nothing. Its cameras (HullCam etc.) must keep working. To test in game first: does kOS keep running on a far unpacked vessel, do the cameras work, floating-origin jitter and terrain loading at 10-20 km, CPU cost with 1-2 such vessels. Nothing here is verified yet (written from memory of KSP1).
  - Reference (read 5 X): LunaMultiplayer (github.com/LunaMultiplayer/LunaMultiplayer, LmpClient/Systems/VesselFlightStateSys) drives non-active vessels with `vessel.OnFlyByWire += callback` every FixedUpdate, and tracks OnVesselPack / OnVesselUnpack. So controlling a non-active unpacked vessel is a proven hook. NOT found there: anything that sets `vesselRanges` or keeps a far vessel unpacked (only the flight-state, immortal and folder list were read, not the whole client, e.g. not VesselPositionSys / SafetyBubble) - keeping it unpacked at distance is still the open point to test.
- Explosions (user, 5 X; reference https://en.wikipedia.org/wiki/Mushroom_cloud): (1) a MUSHROOM CLOUD for blasts of fuel tanks: the fireball rises as a buoyant thermal, rolls into a vortex ring (the cap) on a stem of drawn-up debris and smoke, entrains air, cools, flattens at the top. Today Explosions.cs draws a few expanding spheres sized by the cube root of the mass that burned (Effect: fireDir/smokeDir spheres); the mushroom needs a rising cap + stem in the same raymarcher. (2) SMOKE COLOUR AND FIRE BY PROPELLANT: today Spawn() only gets kg. Read the resources of the dying part (OnPartWillDie: LiquidFuel+Oxidizer = kerosene-like, Methane, LqdHydrogen, SolidFuel, MonoPropellant) and pass the mix: methane / hydrogen = whiter smoke (water vapour) and much more fire that fades more slowly (a longer fireLife, a larger fire share); kerosene / solid = dark soot. Reuse PlumeSpectrum for the flame colour.
  - 5 X: the first version of the "keep vessel active" mod is written: C:\claude-projects\KeepVesselActive (ModuleKeepActive switch on every ModuleCommand part via MM patch, KeepActiveAddon widens Vessel.vesselRanges, a Remote cameras window over HullCam VDS cameras, Alt+K). Not tested in the game yet.
- Explosions done (first version, not seen in game yet): mushroom cloud + fuel-dependent colour and fire (see changelog_next). To tune after a look: cap size / rise height, stem width, whiteness, fire life multipliers.

## Waterfall hybrid plume (after the pad streams are confirmed in game)
- Waterfall draws the flame as meshes on the thrust transform; today it passes THROUGH the pad (trench floor, deflector) because it knows no geometry.
- Plan: (1) measure the flame (WaterfallBridge.Measure, already there) and the distance to the pad surface (surfDist, already there); (2) shorten the flame
  to end at the surface - scale the effect's transform along the exhaust axis in LateUpdate AFTER Waterfall (it rewrites the scale itself, so the order must
  be checked), or fade it out past the surface; (3) hand over to our bouncing-ray streams (PadFluid.TraceStream) from the same impact point, so the flame
  "turns" into the wall jet; (4) a short bright fan (additive, our shader) at the impact for the part of the flame that is bent along the surface.
- The streams and the impact sources (SmokeVolumeGroup.NoteStreamImpact) are the shared piece, so this waits for the test of those.

## Our own flame (instead of Waterfall) - reference photo: Soyuz RD-107/108, shock diamonds
- A raymarched emissive volume along the exhaust axis: white-yellow core, orange body, soft turbulent edge, a train of bright DIAMONDS (Mach disks)
  down the plume. Same machinery as the explosion fireball (heat ramp, _FireEmission), spine = the exhaust axis.
- Physical drivers (EnginePlumeProfile already has chamberPressureMPa, expansionRatio, exitDiameter): Pe/Pa of the jet from the ambient pressure -> the
  plume widens and the diamonds get longer with altitude; diamond spacing ~ 1.3 D sqrt(M^2-1); intensity falls along the plume; fuel decides the
  colour (kerolox orange/soot, hydrolox pale blue and nearly transparent, methalox blue-white, solid orange-white with a bright core).
- It knows the pad: truncates at the surface (surfDist) and hands over to the wall-jet streams, so no Waterfall clipping problem. Waterfall flames are hidden
  with WaterfallBridge.SetFlameVisible(false) when ours is on (toggle, default on once it is good).
- Order: (1) one engine, static, in the offline preview (PlumeLab) to get the look; (2) multi-nozzle clusters (RS-25 x4, RD-107 4 chambers); (3) pad handover.

## Reference: launch pad cloud + rising smoke column (Falcon 9 / Shuttle photos, 7 X 2026)
- Pad cloud: a few big cumulus lobes (billows with a sharp bright top and a shaded base) heaped along the ground on BOTH sides of the pad, lit warm (orange-cream)
  by the flame near the plume and white-grey further out; the cloud reaches 2-3 times the height of the pad structures.
- Over the pad the smoke does not stop at the ground cloud: a warm-lit smoke COLUMN rises along the rocket, wide at the foot (as wide as the cloud), narrowing
  upward, with billowy edges, and goes on as the trail (cumulus-like billows, not a smooth tube).
- The flame itself is narrow and white-yellow at the nozzle, fading to orange in a few diameters; the smoke around it is lit orange.
- To do after 0.1.4: the pad cloud as lobes along the trench axis (the streams give the direction), the rising column as the first part of the trail with its own
  billow noise, the warm light from the flame on the smoke (EngineLights + the flame colour into the smoke volumes).
