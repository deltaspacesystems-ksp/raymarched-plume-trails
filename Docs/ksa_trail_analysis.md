# How KSA renders trails (read from its shader sources, for IDEAS only; nothing is copied)

Source read: `Content/Core/Shaders/VolumetricTrail/*`, `Clouds/ScatteringFunctions.glsl`, `Clouds/Upscaling/*`, `VolumetricExhaust/*`, `Content/Core/PlumeTrailAssets.xml`.
The managed code (KSA.dll) was NOT decompiled: how segments are spawned on the CPU is inferred from the shader data layout only.

## Data model: the whole trail is a list of capsules
- `Segment`: start/end (camera-relative, so no floating-origin problem), start/end radius, previous radius, lifetime fade, colour+density multiplier. Nothing else.
- All dynamics are ANALYTIC: radius grows with age (template: end radius 80 m, lifetime 1200 s), density multiplier falls as 1/radius, noise scale falls as 1/radius.
- Explosions use the same list: a zero-length capsule = sphere, a flag for a hollow shell (shock front), sphere-local noise, a heat ramp for emission.
- Budget: 16384 segments per frame block, frame-buffered.

## Why the look is not flat
1. Shape = capsule profile p = 1 - d/r, eroded by ONE noise sample: density = clamp((noise*depth + (1-depth) - (1-p)) / (1-sharpness)). Solid core, cauliflower edge, structure never lost (depth limited).
2. The noise scale is coupled to the radius (features stay proportional to the plume = big lobes on a wide plume) and is blended between two neighbouring power-of-two scales (no popping). Stochastic tetrahedral anti-tiling (Deliot & Heitz 2018) hides repetition.
3. Lighting per sample: Beer along a short march to the sun (length = local radius, golden-ratio dither) * direct HG(0.8) lobe + multiple-scattering (Wrenninge 2013, rational approximation 1/(1+0.35d+0.065d^2)) * indirect lobes HG(0.2)+HG(-0.4) * DARK EDGE (profile remapped 0.05..1, Nubis 2023). Interior bright, rim dark.
4. Sky ambient from the atmosphere LUT, desaturated 0.6, brightness 0.6, occluded by the plume's own depth (BeerMS(profile*3)), multiplied by the cloud-shadow volume. Aerial perspective: colour * eye transmittance + atmosphere inscatter * (1 - T). Cloud shadow volume also adds to the sun-ray density.
5. Liquid-engine template is dark (colour 0.05, density 0.015, lifetime 20 s): hydrogen trails are nearly invisible; only SRB trails are white.

## Why it is fast
- Screen-space froxel grid (geometric depth slices) built on the GPU by counting sort: every ray reads only the segments that touch its cell, empty cells are skipped in one jump (negative count = skip length). Thousands of segments cost nothing.
- Step size = 0.075 * local radius (+ distance term): big steps in wide thin smoke.
- Low-res raymarch + temporal upscaling: per block ONE sub-pixel is rendered per frame (ray placement), history weight 0.9 with a per-pixel sample counter, neighbourhood clamp, bicubic Catmull-Rom history, motion vectors from the density-weighted average position and the segment's previous radius/endpoints (so expansion does not ghost). Near the eye the translation part of the motion is faded out.
- No CPU simulation of particles.

## Exhaust (not a trail)
Analytic plume: power-law bend of the centre line, retrograde fold, Prandtl-Meyer density expansion, normal-shock density jump (Rankine-Hugoniot) for diamonds/barrel shock, shock-cell radius oscillation, startup/shutdown transients baked into a LUT per frame, OIT composition, denoise + upscale.

## Consequences for our rewrite
- Trail = segments (body-relative doubles on the CPU) with radius(age), density ~ 1/r, noise scale ~ 1/r blended over two octaves. Physics only as a drift/wind modifier of segment positions, not a per-puff solver.
- One shared lighting function (dark edge, multi-scatter, ambient occlusion by profile) for trail, pad cloud and blast.
- GPU froxel culling instead of the CPU spine-point budget.
- Temporal upscaling with a sample counter and motion vectors from the previous radius.

# Second pass (more detail; still ideas only)

## Temporal upscaling (Clouds/Upscaling/*)
- One ray per block per frame, the sub-pixel is chosen so that every depth in the 3x3 neighbourhood stays represented (RDR2 2019 "ray placement"), then a repair pass reverts moves that would starve a depth.
- History: bicubic Catmull-Rom (5 taps, sharpness 0.5) from the previous frame along the motion vector of the HEAVIEST (least transparent) neighbour; weight min(1 - 1/counter, 0.9) with a per-pixel sample counter, reset on disocclusion.
- Rectify: the history is clamped to mean +- k*sigma of the 3x3 neighbourhood (k from 1.5 down to 0.75 with velocity disocclusion), then to its min/max. At large distance the clamp is relaxed (90% of the old colour kept) to stop flicker of small features; kept when the distance changes by >10%.
- Disocclusion: velocity = clamp(|v_prev - v_now| * 100); distance = |d_prev - d_now| / d > 0.1. Transparent pixels carry a marker in the motion vector so they never trigger it.
- Motion vectors come from the density-weighted average position of the march and the same point one frame ago (segment previous radius and endpoints).

## Light and air
- Cloud shadow volume: the density of the clouds in a paraboloid-mapped volume (tricubic B-spline filtering), added to the density of the march to the sun, and its ambient twin darkens the sky light (x0.7 + 0.3).
- Sun colour at the smoke = sun colour * transmittance LUT (sun -> object): this is what makes the trail red at sunset. View: aerial perspective LUT (inscatter + eye transmittance, bicubic); plume = plume * eyeT + inscatter * (1 - T).
- Sky light = ambient LUT (multiple scattering, by sun zenith cosine and altitude), desaturated 0.6, brightness 0.6, times the occlusion of the smoke itself BeerMS(3 * profile).
- Eclipse shadow multiplies everything; emission is self-lit and only attenuated by the air to the eye.

## Small puffs (Particles/Render/Volumetric.frag): a sphere, 4 steps
- Density = exp(-2.5 r^2) (soft gaussian) * smoothstep(edge, edge + 0.35, domain-warped fbm) with edge = mix(0.15, 0.62, r^2): the rim is eroded much more than the core.
- Light: fake self-shadow from the position inside the sphere (0.5 - 0.5 dot(local, sunDir)) -> BeerMS(7 * that); HG eccentricity 0.1; the sun is desaturated to 20% colour.
- Edge fade by the chord length (the puff dissolves instead of a hard cut), soft particles fade with pow(5) over 1 m of depth.
- Size / colour / alpha follow lifetime envelopes (start, peak at a fraction, end; smoothstep between).

## Explosions (ExplosionAssets.xml): three spheres + a shell, one silhouette
- Fireball r 6 -> 56 m at 8.7% of 7 s -> 85; smoke r 6 -> 70 at 2.5% of 32 s -> 95; the radii scale with the cube root of the energy; all peaks are FRACTIONS of life.
- Noise is in repetitions per radius, sphere-local (1.3-2): the turbulence grows with the ball. Edge sharpness 0.92 for the fire, 0.7 smoke, 0.3 shock.
- Albedo of the fire is DARK soot (0.24, 0.085, 0.02 -> 0.05) and the glow comes from a heat ramp (ember -> orange -> pale core, quadratic in heat); heat = 0.6 * profile + 1.1 * erosion depth.
- Smoke density starts thin (0.22) and reaches 0.82 at 18% of life, as the fire dies. The shader takes max() of the coverage of the volumes (one silhouette, monotonic growth) and blends colour / emission by density weight.
- Shock wave: a HOLLOW shell (thickness 25% of the radius), 0.45 s, r 2.5 -> 40 m, light cream colour.

## Trail templates
- DefaultPlumeTrail: white, density 1, end radius 80 m, life 1200 s. Liquid engines: colour 0.05, density 0.015, life 20 s (almost invisible).
