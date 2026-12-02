# KSA trail, second reading (build 2026.11.16.5901, read 2026-11-25). Ideas only: write our own code, copy nothing.

Replaces the claims of `ksa_trail_analysis.md` / `ksa_trail_implementation.md` where they differ. In particular "KSA supplies stationary endpoints" is WRONG for this build: vertices are moved by the exhaust jet.

## Read
CPU (decompiled into the session scratchpad, not kept in the repo): TrailCursor, PlumeVertex, PlumeSegment, PlumeTimingProfile, emitter tracker / grouping / group / group cursors, maintenance, upload builder, Vehicle emitter submit.
GPU: RaymarchVolumetricTrail.comp (density, light march, view march, main), trail part of the profile blending, erosion / phase functions, UpscaleCloud + history rectification.
Only comments: shadow cascades, voxel grid build, volume caches, ray placement. Not read: explosions, LOD tree internals, Vulkan plumbing.

## Jet motion and width are ONE law (entraining jet)
- Release velocity = emitter surface velocity (with body rotation) + nozzle exhaust velocity.
- Jet radius: rj(t)^3 = r0^3 + 3 a U r0^2 t, a = 0.2. Distance travelled along the release velocity: (rj(t) - r0) / a.
- Smoke radius: sqrt((rStart * cbrt(1 + t / ts))^2 + (rEnd * t / 120)^2), capped at rEnd; ts = r0 / (3 a U); rStart = 1.65 nozzle radius.
- So the smoke is thrown about 3 of its own radii: it cannot be far from the nozzle and still thin. Our drift (v tau (1 - e^-t/tau)) is independent of the width.
- Heat (glow) = (r0 / rj)^2. Extra vertices are committed by heat level so the curved young part is resolved.
- Shutdown: 2.5 s tail, exhaust speed and density fall off.

## Emission
Open end dragged every frame; up to 16 interpolated sub-samples per frame (position AND rotation); commit on: moved + turned more than 1 deg, longer than 200 m, property change, heat level. Old short segments are merged, long ones split. Slow wind noise drifts old vertices and speeds their fading.

## Groups and handoff: no cross-fade
- Join: distance <= 0.4 * expanded radius AND exhaust aligned within 20 deg (split: 0.5, 25 deg). Id = smallest member identity.
- Handoff age is physical: when each jet radius reaches 0.6 of the neighbour spacing, or travel exceeds 10 spacings.
- Members live to (handoff + 10 % travel); the group starts at the handoff age. Both are CLIPPED at that age (endpoint interpolated), never faded.
- Group start radius encloses all members at that moment; the group cursor follows the same jet law with the summed nozzle area (merged radius).

## Density and shape
Profile = (1 - d / r) * lifetime fade (linear). Overlap: max profile; radius / colour / noise scale weighted by profile * density. Density = 0.1 * 80 / r (= 8 / r) * vertex multiplier; noise scale 0.8 / r. Erosion depth 0.8, edge sharpness 0.95 (firmer than ours).

## Sampling
Step = 0.075 * min(blended radius, nearest-surface radius) + 0.002 * distance, up to x2 as the ray turns opaque, up to 2048 iterations (no "reach the end of the ray" floor).
Dither covers the FULL step on every step: when the step size changes, the old offset is removed and the new one applied; restarted after empty-cell and surface jumps (the jumps themselves are not dithered). Noise: a temporal blue-noise texture, new slice each frame, separate slices for view and light.

## Light
4 squared-spaced steps toward the sun (fewer when nearly opaque, min 2), trapezoid for the first stretch, plus the shadow cascade beyond. Computed for EVERY dense trail sample. Their comment: reusing a neighbour's shadow from half transmittance showed as flat patches (they reuse only for explosion gas below 0.1 transmittance). Sky = BeerMS(3 * profile), sun = Beer * HG(0.8) * 0.2 + BeerMS * (2.5 HG(0.2) + 0.7 HG(-0.4)) * smoothstep(profile + eroded).

## Temporal (the "smoothing")
TRAIL MOTION IS STATIONARY (checked in VolumetricTrailRenderer: every plume segment gets TrailSegmentMotionData.Stationary): the reprojection is told only the previous radius, never the travel of the vertices, because the noise is anchored in the world. We do the same since 2026-11-25 (`CapsuleTrail.PackMotion`).
Noise: inverted Worley, 8 octaves, 1 base cell per tile, tile = 1.25 r, remapped to full range; ours 3 cells per tile of 3.1 r. Trails start at the nozzle's FX location, young trail gas glows (heat = (r0/r)^2), liquid engine trails are nearly invisible (density 0.015, 20 s).
One sub-pixel per block per frame with depth-aware ray placement; history weight min(1 - 1/counter, 0.9), per-pixel counter reset on disocclusion; Catmull-Rom history; clamp mean +- k sigma with k 1.5 -> 0.75 by velocity change, then min/max; clamp relaxed at distance against flicker. View samples always use full density so the history can converge.

## Shadow cascades
Per-segment analytic chord, ADDITIVE, 4 power moments (moment shadow maps, Peters & Klein 2015); joined segments are cut by the bisector plane so nothing counts twice; one noise sample per chord; blended over update cycles and blurred 3x3. Ours is MAX-blended uniform slabs, no blur: cruder, possible facets.

## Our differences, in the order worth fixing
Done the same day (each after re-reading the KSA code of that part), awaiting in-game validation: 3 (`Source/TrailJet.cs`) and 4 (age windows), test `Tools/test_trail_jet.ps1`.
Details seen on the re-read: joining a group clips only the segment being laid; leaving it closes that segment and starts afresh. Merged jets continue with a LARGER merged nozzle radius after the handoff.
Where ours differs on purpose or for now: our jet stops pushing at 3 m/s; our column does not continue with the merged jet radius (it keeps the members' track, only its width floor encloses them); join distance stays ours (theirs 0.4 of the end radius); no extra vertices by heat; no per-frame sub-samples; dead strand nodes stay in the node list.
Done 2026-11-25, awaiting in-game validation: 1 (toggle `NewTrailLightEverySample`) and 2 (`DitheredAdvance`, test `Tools/test_ray_dither.py`; steps also no longer cut at our depth slices).
1. Light reused for 2 dense samples (4 on Low / Medium, `_TrQuality.w`) -> compute it while transmittance is high. Prime suspect for flat plates.
2. Dither: we shift once on entering smoke (2026-11-25) -> shift per step.
3. Jet law for push AND young radius instead of an independent drift.
4. Handoff by age clipping, physical handoff age, exhaust-angle test, enclosing group radius.
5. Temporal: sample counter, wider adaptive clamp.
6. Froxel grid (performance only), then caches / LOD.

## Third reading, same day: the parts about performance and stability
Read now: volume cache bake and scoring, cell density sampling (subset), view and light march ends and main(), empty-cell skips, trail noise sampling, ray placement, motion dilation, cloud/trail upscale, segment merge maintenance, LOD selection.
- Segment LOD (`TrailSegmentLodFrame`): a tree per chain; each frame the coarsest node with error <= 4 px (+ 10 % of the radius, plus a fade-age error limit) is drawn, with frustum culling. The source segments stay. Maintenance merges only short pairs (under half the radius, or fully expanded and under 10 m), never past 200 m. OURS: `Thin()` drops every second old node for good, by count alone: spans of kilometres (22 km seen in a dump), huge bounds, long rays.
- Froxel grid (default 32 x 16 x 64 in the code read) built on the GPU, empty cells hold the skip to the next occupied one.
- Cells with >= 33 segments and no cache: only a rotating subset of 32 per sample, temporal accumulation averages it. Dense cells: 16^3 / 8^3 / 4^3 caches, prefiltered by the texel footprint so thin segments are not lost (Mip-Splatting).
- Noise: stochastic tetrahedral anti-tiling (Deliot & Heitz 2018), mip rounded down with 0.25 / upscale sharpening. Dither: temporal blue noise, separate cycles for view, light and subset choice. OURS: interleaved gradient noise (a regular lattice when it shows), rotation only against tiling.
- Temporal: one sub-pixel per block per frame, depth-aware ray placement with a repair pass; motion vectors DILATED into transparent pixels from neighbours of similar depth (3 x 3, growing steps), so a pixel whose ray missed keeps its history. Per-pixel sample counter, weight min(1 - 1/n, 0.9), reset on disocclusion; pixels not traced keep rectified history. OURS: `SmokeComposite` returns the raw current sample when `aux.y <= 1e-4`.
Suggested order: dilation of motion into empty pixels; own blue noise; LOD by screen error instead of Thin; sample counter + adaptive clamp; anti-tiling; then froxel grid, subset, caches.
