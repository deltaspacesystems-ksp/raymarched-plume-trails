using UnityEngine;

namespace RaymarchedPlumeTrails
{
    // Live-tunable parameters, driven from the in-flight slider window.
    //
    // Mostly shader values: these can't be pushed with Shader.SetGlobalFloat - a
    // material's own values win over globals - so SmokeVolumeGroup applies them to its
    // property block every frame. Defaults mirror the shader's Properties block; keep
    // them in sync. The simulation knobs at the bottom are read by LaunchSmokeController
    // instead, and live here so everything tunable is in one place.
    public static class SmokeTuning
    {
        // Overall smoke opacity, applied at composite: 1 = as rendered, 0 = invisible.
        public static float Opacity = 1.0f;
        public static float Density = 1.21591f;
        public static float Absorption = 1.5f;

        // Surface bumpiness. Above ~0.9 it shreds the volume into flat scraps.
        public static float DetailStrength = 0.966851f;
        // 0 = detail adds and subtracts density, 1 = add only. In the saturated core there
        // is no headroom to add, so the symmetric form only ever carved holes - patchy.
        public static float DetailBias = 1.0f;
        // 0 = noise frequency fixed in world space, 1 = it tracks puff size. Size-tracking
        // rescales the field as puffs grow, which makes the pattern swim.
        // Now 0.5 (28 IX): at 0 the noise wavelength is fixed in metres, so a big grown
        // puff is many wavelengths across and the lumps average out to a smooth blob -
        // small puffs looked great, big ones had no structure. Half tracking gives big
        // puffs bigger lumps; growth past the limit is now slow (SrbPostLimitGrowth),
        // which keeps the swim this trades against small.
        public static float SizeFreqTracking = 0.0f;
        public static float EdgeErosionStrength = 0.85f; // frays the outer rim
        // Fine grain, separate from DetailStrength: detail makes the lobes, grain textures
        // between them. Grain finer than a march step averages out and flickers.
        public static float GrainStrength = 0.7f;
        public static float GrainScale = 0.8f;

        // The warp is what makes LUMPS; DetailStrength only roughens the surface, because
        // coverage has headroom just in the thin shell around the capsule. Strength is how
        // deep, scale is how big (lower = bigger lobes).
        // Raised 28 IX ("looks like a cone with holes, not a cloud"), then partly rolled
        // back the same evening: the full jump to 26/1.4 (below) combined with
        // NoiseAnimation produced a flat "blade" silhouette that flickered/popped in and
        // out - almost certainly the warp pushing the capsule union past where it stays
        // coherent, made worse by a moving warp field on top of it. Smaller, safer step
        // up from the original 18/0.8 instead of the full jump.
        public static float SilhouetteWarpStrength = 20f;
        public static float SilhouetteWarpScale = 0.07f;
        // Swirl on top of the warp. Eased back alongside the warp, same reason.
        public static float VortexScale = 0.2f;
        public static float VortexStrength = 3.90055f;
        // Lower = bigger features.
        public static float SilhouetteNoiseScale = 0.129779f;

        // Ambient, washout and shadow darkness all set the same thing - lit-to-shaded
        // contrast - so they have to be moved together. Pushing ambient and washout up at
        // once clips the whole volume to white, which reads as flat AND glaring.
        // Lowered from 0.20 alongside MultiScatterIntensity (27 IX, same "za plaski"
        // report): the two together were the flattening culprit, not shadow strength
        // itself (already at 1.0, the ceiling).
        // 29 IX: shading retuned against the NVIDIA Mie cloud figure using the offscreen
        // preview. Their shade is NEUTRAL grey, soft and bright (multiple scattering fills
        // shadows); ours was dark blue with hard-edged patches. AmbientFloor, ShadowExtinction,
        // LightReach, ShadowStrength, ShadowDarkness (and its dark-end colour in Apply), Washout,
        // LightSizeScaling and DetailShadeStrength were moved together - they all set the same
        // lit-to-shaded contrast, so change them together.
        public static float AmbientFloor = 0.432873f;        // lower = deeper shadows
        // Fraction of the real extinction the shadow ray sees. Lower = softer gradient.
        // 0.12 was near the top of the range and that is the binary regime: exp() over a
        // multi-metre step is then effectively lit-or-black, so every density boundary
        // becomes a hard edge and the sunlit side breaks into dark blotches that read as
        // shadows which are not there. Halved after an offscreen A/B at matched settings.
        // Contrast lost here is better bought back with ShadowDarkness, which shapes the
        // final shading, than by making the exponential harsh again.
        public static float ShadowExtinction = 0.025f;

        // How far the shadow ray reaches. Must be comparable to the cloud's own thickness,
        // or a ray dies inside the lobe it started in and lobes never shadow each other.
        public static float LightReach = 320.028f;
        // Grows LightReach and SkyOcclusionDistance with the local puff size (exponent on
        // size relative to the 18 m reference, capped at 8x). 0 = fixed metres, which is
        // fine for small puffs and shades a big bloomed one flat, since the shadow ray
        // never leaves the lobe it started in.
        public static float LightSizeScaling = 0.2f;
        // Strength of the one-sample full-detail tap toward the sun that lets surface bumps
        // shade each other (the cheap light march has no noise, so texture was flat).
        public static float DetailShadeStrength = 0.896409f;
        // Hierarchical billows whose lattice follows the local puff radius (see
        // ApplyDetailBuildup): 0 = old single fixed-size detail, 1 = fully billows. Cell is
        // the largest lobe size relative to the radius.
        public static float BillowMix = 1.0f;
        public static float BillowCell = 0.9f;
        // Rim erosion with the billow noise (breaks the edge into detached clumps and wisps) and
        // rim feathering. The cheap shadow density erodes the same way, so the shadow ray does
        // not see phantom mass where the rim was carved away.
        // 29 IX, third pass: erosion 0.5 -> 0.1 and warp 20 -> 30 with a size-relative amplitude.
        // Strong erosion made ragged, oddly shaped detached fragments in flight (they read as ugly,
        // not as cumulus). The shape now comes from the silhouette warp (lobes), with only a
        // little erosion left to feather the rim.
        public static float BillowAmp = 0.2f;
        public static float BillowErode = 0.0f;
        // Sphere lobes: a Worley field of spheres sized from the local radius, added around the
        // visible surface (see ApplyDetailBuildup). Kept moderate on purpose: stronger settings
        // put density where the surface is almost empty and produce flat detached flakes, because
        // the visible surface of a dense plume is a thin shell at very low coverage. Real round
        // silhouettes need the surface itself displaced (a union of spheres in the distance field),
        // not density added on top - see the todo.
        public static float LobeMix = 0.0f;
        // ---- KSA-inspired rendering (29 IX; ideas only, own implementation) ----
        // Threshold erosion (Horizon Zero Dawn): the capsule's LINEAR radial profile is compared
        // against multi-octave noise, so the visible surface is displaced by the noise itself -
        // real round lobes and detached clumps - while the core stays solid. Depth = how deep into
        // the radius the noise may cut, Sharp = edge softness, Boost = scales the profile (the linear
        // profile is smaller than the old smoothstep coverage, so 1.3 restores the body size).
        // Supersedes LobeMix (now 0) and BillowErode (now 0), which did the same job badly.
        public static float ErodeMix = 1.0f;
        public static float ErodeDepth = 0.112983f;
        public static float ErodeSharp = 0.908011f;
        public static float ErodeBoost = 1.06298f;
        // Lobes standing out past the capsule (fraction of the radius, 0 = off) and a bright additive rim.
        public static float EdgeProtrusion = 0f;
        public static float RimLight = 0f;
        public static float EdgeWispStretch = 0.2f;
        public static float EdgeSwirl = 1.0f;
        // Liquid-engine exhaust is water vapour: this floor on its lit-ness and this pull toward white make it
        // brighter and whiter than SRB smoke. FineDetail adds a small-scale octave so big puffs are not smooth.
        // Bake the noise volume from periodic gradient (Perlin / simplex-like) noise instead of value noise: isotropic,
        // no blocky lattice-aligned streaks. Applied when the volume is baked, i.e. at the next game start.
        // Version of the saved tuning.cfg layout. When a build changes the DEFAULT of a value (see
        // SmokeTuningConfig.ResetBelow), an older saved file must not keep pinning the old one.
        public static int ConfigVersion = SmokeTuningConfig.Layout;      // not a setting: the layout of tuning.cfg (see SmokeTuningConfig)
        public static bool GradientNoise = true;
        // Aerial perspective: how strongly far-away smoke is pulled toward the sky colour, and the distance (m, at sea
        // level) at which 63% of the contrast is gone. The haze thins with the air density at the camera.
        public static float AerialStrength = 0.6f;
        public static float AerialDistance = 14000f;
        // Heat haze over the nozzle: screen-space refraction of what is behind the hot exhaust.
        // Physical plumes: the free jet of each burning nozzle (shock cells, Mach disk, core, afterburning), drawn volumetrically
        public static bool PhysicalPlumes = false;        // off by default: Waterfall draws the flame; switch on to replace it with the physical plume
        public static float PlumeExposure = 2.5f;
        public static float PlumeStreak = 0.8f;           // the long smooth streak of a high-altitude launch (a long exposure): 0 = off, 1 = full (it grows in with altitude)
        public static float PlumeScale = 1.0f;
        public static bool PlumeFromWaterfall = true;      // the physical plume takes the size and the colours of the Waterfall flame of the engine (when it has one)
        public static float PlumeWidthScale = 1f;          // x the width of the physical plume (its box: a few exit diameters plus a tenth of the length)
        public static float PlumeSootScale = 0.45f;        // x the soot of the plume: the soot is what makes it dark against a bright sky
        public static int PlumeSteps = 56;
        public static int PlumeMaxEngines = 16;
        public static bool PlumeHideWaterfall = true;     // switch off Waterfall's flame while ours is drawn
        // Pad fluid: a GPU smoke solver around the launch pad. The pad, trench and deflector are real obstacles (heights found with
        // rays), the jet hits them, is turned, confined, flows out of the trench and rolls up into billows by itself. Replaces the
        // billows-on-rails pad cloud while it runs (needs compute shaders).
        // Removed from the mod (the pad effects return as a module of the Core, the explosions are not part of the trail): switched off for good, whatever a config says
        public static bool SmokeLast = false;              // composite the smoke at the very end (before the image effects): after EVE's volumetric clouds, which know nothing of the smoke and cover it when a cloud lies on the same ray
        public static bool SmokeBeforeClouds = false;      // composite the smoke before the transparent queue: cloud layers (no depth) are then drawn over it
        public static bool PlumeDeflect = true;           // the physical plume is turned by the surface it hits (flame deflector, trench floor)
        public static float PlumeDeflectSpread = 1f;      // how fast the turned flame thickens
        public static bool AltitudeMist = true;            // liquid engines bloom into a thin mist behind the flame as the air thins (AltitudeMist.cs)
        public static float AltitudeMistAmount = 1f;
        public static float AltitudeMistSize = 1f;
        public static bool AltitudeMistWallManual = false; // off: the wall comes from the engine and the place (AltitudeMist.Character)
        public static float AltitudeMistWall = 1f;         // by hand: 1 = filled; less = hollow inside, the number is the wall as a share of the radius
        public static bool AltitudeMistFan = false;        // in the upper atmosphere the mist opens into a wide, sunlit fan
        public static bool HeatHaze = true;
        public static float HeatHazeStrength = 0.3f;     // overall, also scaled by throttle and air density
        public static float HeatHazeAmount = 0.1f;        // displacement size
        public static float HeatHazeLengthDiameters = 14f; // length of the hot region, in nozzle diameters
        public static float HeatHazeScale = 1.6f;         // noise cell size (m)
        public static float HeatHazeSpeed = 30f;          // m/s, how fast it streams away from the nozzle
        public static float SteamBright = 0.9f;
        public static float SteamWhite = 0.7f;
        public static float FineDetail = 0.3f;
        // Protruding edge made of round lobes (flat-looking discs) instead of wisps; off by default.
        public static bool EdgeRoundLobes = false;
        // Multiple scattering (Wrenninge / Nubis): indirect light = BeerMS(density toward the sun)
        // times a dark-edge factor (small at the rim, 1 inside). 0 = old constant floor.
        public static float MSMix = 1.0f;
        public static float DarkEdge = 0.6f;
        // Sky ambient occlusion from the radial profile instead of a 3-sample march (cheaper).
        public static bool ProfileAO = false;
        public static float LobeCell = 1.0f;
        // Borrowed from EVE (LGhassen): normal-based diffuse (bumps facing the sun brighter, away
        // darker; the normal comes from the density falling toward the sun) and a glow on thin
        // translucent edges (silver lining), stronger when looking toward the light.
        public static float FacingShade = 0.513812f;
        public static float EdgeGlow = 0.254144f;
        public static float EdgeFeather = 1.0f;
        // Amplitude of the light-march and primary-march dithers (1 = old full strength).
        // Full strength put a fine stipple over the whole surface; offscreen A/B at 0.15-0.3
        // removed it without visible banding. Raise if terraces show up in game.
        public static float LightJitter = 0.4f;
        public static float MarchJitter = 1.0f;
        // Eased from 1.0 (27 IX): at full strength, litness comes ONLY from the
        // self-shadow march (shadedLit) - zero floor from the phase/ambient-driven
        // flatLit path. On a long, thin, self-occluding column that means a spot the
        // sun geometrically faces can still read as shadowed if the shadow ray has to
        // cross another part of the SAME trail on its way to the sun (confirmed
        // reported: "sunlit side looks like it's in shadow"). Blending in some flatLit
        // gives sunlit-facing regions a brighter floor without discarding self-shadow
        // contrast entirely. Phase math itself was checked and is not inverted.
        public static float ShadowStrength = 0.50442f;       // 0 = flat, 1 = full self-shadowing
        // 0 = near-white shaded side, 1 = deep blue-grey.
        // Raised 28 IX alongside the warp strengths - deeper valleys between lobes were
        // one of the three things asked for ("more contrast between billows").
        public static float ShadowDarkness = 1.0f;
        // 0 makes SmoothMax fall through to max(), whose gradient jumps at every capsule
        // joint - and each joint then renders as a transverse rib, i.e. pancakes.
        public static float SpineBlend = 0.30f;

        // ScrollSpeed stays at zero: it translates the fine GRAIN noise field uniformly
        // through world space over time, which would make even long-frozen, fully-settled
        // sections of the trail visibly crawl. Lives here because the material had a
        // non-zero value baked in, which beat the shader's own default.
        public static Vector3 ScrollSpeed = Vector3.zero;
        // NoiseAnimation offsets the DOMAIN WARP sample point over time - it reshuffles
        // which lobes bulge where, not the trail's own silhouette shape in principle. Set
        // to 0.06 for 28 IX ("delikatny ruch/animacja"), rolled straight back to 0 the
        // same evening: right after this AND the warp strength increase went in, the
        // trail started flickering/popping (a lobe visibly there one frame, gone the
        // next). Warp strength is the prime suspect (see above) but this was reverted at
        // the same time and not independently re-tested, so it is not cleared either -
        // try it alone, later, before blaming warp strength exclusively.
        public static float NoiseAnimation = 0f;

        // Large-scale density variation - soft dark patches. Scale is 1/metres.
        public static float MacroNoiseScale = 0.02f;
        public static float MacroStrength = 0.154696f;

        // Washout stands in for the multiple scattering a single-scattering march can't
        // produce; it's what keeps real launch smoke bright and low-contrast.
        public static float Washout = 0.15f;
        public static float WashoutDesaturate = 0.18f;
        // Tint dials rather than raw colours, so they stay usable from sliders. Both at 0
        // now: the ambient is meant to come from the SCENE, split into sky and ground, and
        // adding our own blue and green on top of that is what made the smoke look tinted
        // rather than lit. These are only the fallback for when the scene has no usable
        // ambient probe.
        public static float SkyTint = 0f;
        public static float GroundTint = 0f;

        // Scattering. This group decides whether the smoke reads as a thick volume or as a
        // lit surface. ForwardScatterG is the Henyey-Greenstein eccentricity: high gives a
        // bright rim towards the sun, 0 is uniform and flat.
        public static float ForwardScatterG = 0.75f;
        public static float ScatterIntensity = 1.6f;
        // Mie phase function (HG+Draine blend, Jendersie & d'Eon 2023): one droplet-size
        // dial replaces the hand-tuned two-lobe HG scheme below. Fitted over 5-50 um; the
        // shader clamps to 3-50. Smaller = broader, softer scattering; larger = sharper
        // forward peak. Off falls back to ForwardScatterG/MultiScatterG for A/B comparison.
        public static bool UseMiePhase = true;
        public static float MieParticleDiameter = 12f;
        // Isotropic floor added to the Mie phase as a multiple-scattering stand-in: pure Mie is
        // ~0.002 of its forward peak at 90 degrees, which lit side-on smoke dark grey.
        // Soft ceiling on the phase function (0 = off). Stops the forward lobe from turning the
        // sun-facing side into a mirror-like hotspot; the rest of the phase range is untouched.
        public static float PhaseMax = 0.9f;
        // Anti-tiling of the noise volume: layers sampled through different rotations (free) plus an optional
        // third decorrelated sample (0 = off, 1 = full weight). Costs about +50% noise fetches when on.
        public static float AntiTile = 0.5f;

        // --- REAL PHYSICS mode (experimental, 2 X 2026) --------------------------------------
        // Replaces the hand-tuned puff kinematics with a Lagrangian entrainment model: each puff is a
        // parcel of exhaust that entrains air (Morton-Taylor-Turner), is buoyant in the real atmosphere,
        // is carried by the wind through the entrained air and meets the ground as a wall jet. See
        // Docs/PHYSICS.md. Off by default; the old model stays available for comparison.
        public static bool PhysicsMode = true;
        public static float PhysExhaustTemp = 2000f;      // K at the nozzle exit (solid motor)
        public static float PhysRadiusScale = 1.0f;       // visual size of the puff relative to its physical radius
        public static float PhysMaxDilution = 60f;        // cap on the jet dilution at the release point
        // Parcels that hit the ground / pad / trench leave the main chain and form separate side-cloud chains per
        // outflow direction (set false to keep them in the single trail chain).
        // Side-cloud branches are broken into lumps where consecutive puffs are further apart than this x their radii (0 = one tube).
        // Side-cloud puffs closer to the previous kept one than this x the sum of their radii are dropped, so a branch is a
        // string of distinct billows instead of a smooth tube (0 = keep all).
        // Condensation of the water vapour in liquid-engine plumes (see PuffPhysics.CondensedFraction): surface
        // relative humidity, the visibility an uncondensed (invisible-vapour) parcel keeps, and the liquid mass
        // fraction at which the cloud is fully dense.
        // Debug overlay: purple = empty pixels inside the march box, red = rays that ran out of march budget.
        public static bool DebugBox = false;
        // Directional light/shade from the column's own geometry: the side facing the sun is lit, the
        // far side shaded, with a clear terminator line (0 = off). Independent of surface bumps, so it
        // holds at any erosion depth.
        public static float NormalShade = 0.6f;
        public static float MieFloor = 0.45f;
        // Multiple scattering, faked with a second wide lobe. It's what makes a cloud glow
        // from within instead of looking like a shell.
        public static float MultiScatterG = 0.27f;
        // Cut from 4.0 (27 IX): this fakes multi-scatter as a second wide, nearly
        // omnidirectional lobe, and at 4x it was strong enough to wash the shadowed side
        // up close to the lit side regardless of ShadowStrength/ShadowDarkness - the
        // "za plaski" report. Lower value leaves it doing its job (glow from within
        // instead of a hard shell) without erasing the lit/shadowed contrast that reads
        // as a round volume rather than a flat card.
        public static float MultiScatterIntensity = 2.5f;
        // Darkens the sun-facing side of a billow, which stops it reading as a flat disc.
        public static float PowderStrength = 0.5f;
        public static float SkyTintStrength = 0.7f;
        // How far ambient follows the scene's light probe instead of the fixed colours.
        public static float SceneAmbientBlend = 1.0f;
        // Analytic sky ambient (30 IX, after the KSA comparison: their shaded side reads as
        // clean sky-blue fill, ours as dull grey). Built from the sun's elevation: blue zenith,
        // paler horizon, warm twilight glow, dim at night, and a ground bounce tinted like grass
        // and scaled by how much sun reaches the ground. 0 = only the scene probe / fixed pair.
        public static float AnalyticAmbient = 0.75f;

        // Ambient occlusion towards the sky. Without it a crevice between two lobes gets
        // as much fill light as the lobe tops, which flattens the form.
        public static float SkyOcclusionDistance = 45f;
        public static float SkyOcclusionStrength = 0.75f;

        // Ambient kept on the night side of the terminator. Night smoke is dim, not
        // black - there is still skyglow and moonlight.
        public static float NightAmbient = 0.18f;
        // Metres over which the terminator softens. Also sets how gradually a climbing
        // plume comes back into sunlight after the ground below has gone dark.
        public static float TerminatorSoftness = 4058.01f;

        // Shadow the cloud casts onto the terrain and the vessel. 0 disables the pass
        // outright, which is also the first thing to try if it costs too much: it is a
        // screen-covering march, so it is paid per pixel rather than per volume.
        // How much softer a thinned section's edge becomes. 1 = the same hard falloff as
        // launch smoke, lower = the boundary spreads out. This is what separates mist from
        // a solid slab; see SolidityOf in the shader.
        public static float ThinEdgeSoftness = 0.45f;

        // How much interior detail survives thinning. 0 = the high bloom is smooth haze,
        // 1 = it keeps the same cauliflower as smoke at the pad.
        public static float ThinDetailFade = 0.25f;

        // OFF again (28 IX), rolled back within the hour of re-enabling it. Dithering
        // fixed the dotted look (kept in the shader, see fragShadowCast), but right after
        // turning it back on the user reported a NEW bug: the trail size flickering
        // bigger/smaller and the vehicle appearing to "hop". Not confirmed, but the prime
        // suspect: this pass is a screen-covering per-pixel march, the single most
        // expensive thing added tonight, and StaleTipWatchdog in SmokeVolumeGroup.cs
        // force-freezes the live tip and starts a fresh one (back at spawn size) if
        // SetLiveTip goes unrefreshed for LiveTipStaleAfter=0.5s - exactly a
        // bigger-to-smaller snap. A frame hitch from this pass tripping that watchdog
        // fits both symptoms in one mechanism. Disabled again to isolate the variable
        // before chasing it further; re-enable only after retesting confirms or rules
        // this out.
        public static float ShadowCastStrength = 0.7f;
        public static bool ShadowIntoSunMask = false;       // EXPERIMENTAL, deferred rendering: the shadow goes into the sun's screen-space mask. Unity's deferred path may not use that mask (the shadow did not show), so it is off: the shadow is a multiply over the lit picture
        public static bool ShadowMaskFlip = false;          // developer: flips the sun-mask shadow upside down (if it lands mirrored)
        // optical-depth scale of the cast shadow and the lowest it can get (sky light still reaches the ground)
        public static float ShadowCastDensity = 0.5f;
        public static float ShadowCastFloor = 0.3f;
        public static float ShadowCastDistance = 2500f;
        public static float ShadowCastSteps = 48f;
        // 0 off, 1 = tint everything the pass reaches, 2 = tint only non-sky pixels.
        // Verbose per-second logging. Off by default - every line is a Debug.Log with a
        // stack trace and a disk write, landing exactly in the window where frame drops
        // get reported. Lives here rather than on the controller so the debug menu can
        // reach it without holding a reference to a per-vessel module.
        public static bool DebugLogging = false;

        // Emit only from solid rocket motors. ON by default: dense white smoke is what
        // aluminised solid propellant does, and liquid engines emitting the same column
        // was the single biggest source of wrong-looking trails. Liquid-engine smoke is
        // gated off, not deleted - clear this to bring it back.
        public static bool SrbOnly = true;
        public static bool PhysicalJetBend = true;           // the plume bends the way the gas moves (the air frame u0 = v + ve e, slowing by entrainment, the rocket going on): it curls into the track of a turning rocket

        // Plumes for LIQUID engines too. They run the same solid-jet / physics model as the boosters, but a
        // kerolox / hydrolox / methalox exhaust carries far less condensate than aluminised SRB smoke, so it is
        // drawn smaller and much thinner (scaled by the share of thrust that is liquid, so a mixed cluster
        // blends). 0.35 / 0.3 keeps a clear but slim, translucent column.
        public static bool LiquidPlumes = true;
        public static float LiquidSizeScale = 0.5f;
        // Liquid engines: the nozzle diameter is estimated from the engine's thrust (D = 2.4 m * (F / 2280 kN)^0.4, which
        // fits RS-25, F-1, Merlin and RL10 within the expansion-ratio spread) instead of from the width of the PART, which
        // for a core stage or a cluster is the whole stage. Times this scale.
        public static bool NozzleFromThrust = true;
        // solid motors: nozzle exit relative to the same thrust formula (a real SRB nozzle is a bit smaller than a liquid
        // engine of the same thrust, which has a much larger expansion ratio)
        public static float NozzleSolidScale = 0.8f;
        // Waterfall (engine-flame mod): read the flame's real length and width. The smoke starts at WaterfallHandoff x the
        // flame length (so it continues from the flame instead of overlapping it); the haze wraps WaterfallHazeLength x it.
        public static bool WaterfallIntegration = true;
        public static float WaterfallHandoff = 0.3f;
        public static float WaterfallHazeLength = 0.6f;
        // the smoke is released at least this share of the flame's width wide (the flame is a bell: high up it is far wider than the nozzle, and a thin string of
        // smoke in the middle of it looks stuck on). 0 = the nozzle's own size, as before.
        public static float WaterfallHandoffWidth = 0.3f;
        // EVE's raymarched clouds: smoke that is BEHIND a cloud is covered by it (clouds write no depth, so without this the smoke is laid over them). 0 = off.
        public static float EveCloudOcclusion = 1f;
        // Volumetric explosions replace the stock blast effect (fireball + smoke cloud, size from the energy)
        // Physics mode: the smoke's release radius is matched to the flame's width (x this) so it continues the flame
        // Physical plumes: how far the exhaust may be diluted by entrained air and still count as visible smoke, as a
        // multiple of the engine kind's own value (SRB 90, kerolox 45, methalox 30, hydrolox 22). 0 = no limit.
        // Largest widening of a physical parcel's visible radius relative to its release radius (soft asymptote); keeps the
        // column from being a needle at the engine and fat far behind. 0 = off.
        // largest shift of the heat haze, as a fraction of the screen
        public static float HeatHazeMaxShift = 0.003f;
        public static float NozzleThrustScale = 1f;
        public static float LiquidDensityScale = 0.3f;
        // relative to kerolox: liquid hydrogen exhaust is almost pure water vapour, methane burns clean
        public static float HydrogenPlumeVisibility = 0.9f;   // hydrogen exhaust is ~90 % water: it condenses to a dense white fog
        public static float MethanePlumeVisibility = 0.7f;

        // Exponent on how a spreading solid-motor trail thins. 2 is mass conservation along
        // a line (density ~ 1/r^2, optical depth ~ 1/r); 0 turns thinning off and the old
        // column stays as dense as the new. Eased to 1.5 (27 IX): full mass-conservation
        // thinning combined with the altitude bloom made the trail read as vanishing too
        // quickly right behind the vehicle instead of thinning gradually - real launch
        // smoke stays visibly opaque for longer than pure 1/r^2 predicts, because it is
        // not actually a 1-D line source once it billows this wide.

        // Sideways/downward kick given to puffs spawned near the ground (see
        // groundImpingementRange/Speed in LaunchSmokeController), simulating exhaust
        // deflecting off the pad. OFF by default (28 IX) after a report of it
        // misbehaving hard - shooting smoke UPWARD - when the vessel sits at some exact
        // angle relative to the pad. Root cause not found yet (the random per-puff
        // lateral direction shouldn't depend on vessel orientation at all, so whatever
        // is happening needs its own investigation) - EXPERIMENTAL, opt-in only until
        // then.

        // --- solid-motor plume shape ---------------------------------------------------

        // Seconds over which the spawn point follows a change in nozzle direction or in
        // flight path. Short = it whips with every attitude change; long = it lags a turn
        // and the base of the plume stops lining up with the nozzle.
        public static float SrbTurnSmoothing = 0.30f;

        // How hard the relative wind bends the plume when the rocket turns. 0 = the smoke
        // always leaves straight down the nozzle axis; 1 = physical-ish; higher exaggerates
        // it, so the plume leaves along the flame and is then swept sideways as if nothing
        // were pushing it out of the nozzle.
        public static float SrbCrossflowBend = 2.0f;

        // Draw the plume from the nozzle itself, on a curve through the flame, instead of
        // starting it a jet-length behind the engine.
        // Radius of the plume at the nozzle, as a fraction of the emission radius.
        // How much the smoke FADES IN along the root from the nozzle to the first puff (0 = uniform, as before,
        // 1 = fully faded at the nozzle). With it, the visible smoke starts about where the flame ends and the
        // Spawn offset slider visibly moves that point.

        // Multiplier on how fast the trail spreads, and the length of the slow near-field
        // phase before turbulent spreading takes over (seconds).
        // Reversed 27 IX: an earlier cut to 0.35 was backwards. t0 sits in the
        // denominator of t^2/(t+t0) - a SMALLER t0 makes the curve rise FASTER at
        // small t, not slower (checked numerically: t0=0.35 reaches 61% of max width
        // by age 2s, t0=1.0 only 33%). Raised past the original 0.6 as well, paired
        // with the longer growthTime below, to actually flatten the early rise instead
        // of steepening it.
        public static float SrbJetPhaseTime = 4.0f;
        // Fraction of the diffusion rate a puff keeps once it passes its size limit
        // (growthTime). 1 = the old unbounded sqrt(t) spread, 0 = stops dead at the limit.
        public static float SrbPostLimitGrowth = 0.2f;

        // How long a motor keeps shedding thin, decaying smoke after it goes quiet, in
        // seconds. 0 disables the tail and reproduces the old instant cutoff.

        // --- quality / performance ------------------------------------------------------
        // 0 Low, 1 Medium, 2 High, 3 Ultra. Low + temporal upscaling is the default (30 IX): it looks best.
        public static int QualityPreset = 0;
        // Let the frame-time governor trade resolution and sample counts down on demand.
        public static bool AutoQuality = false;
        // Frame time the governor defends, in milliseconds (22 = ~45 fps).
        public static float TargetFrameMs = 22f;

        // Accumulate detail across frames when the smoke renders below screen resolution
        // (Low, Medium, or after the governor has stepped down). It never runs at full
        // resolution, so High and Ultra look exactly as they did without it.
        // OFF by default (2026-09-27). The governor can legitimately drop resolution
        // below 100% even on High under load (exactly what happened: a background OSMRoads
        // tile build stalled a frame, the governor stepped down for a few seconds), and
        // that is enough to arm this path - which then blanked the whole screen to black
        // for as long as it stayed armed, recovering on its own the moment the governor
        // stepped back up. Real, reproducible, and not something to debug blind without a
        // GPU frame debugger on a release day. Left in the code, opt-in only, until it can
        // be diagnosed properly.
        public static bool TemporalUpscale = true;
        // How much of the previous frame is kept, 0..1. Higher = smoother and sharper at
        // rest but slower to react; lower = more shimmer, less ghosting.
        public static float TemporalFeedback = 0.88f;
        public static bool ScattererSunTint = true;          // light the smoke with the colour that Scatterer gives the sun (red at a low sun)
        public static float ScattererTintStrength = 1.0f;      // measured against the clouds of a game: the full Rayleigh tint (blue 0.86 of red) made a trail r/b 1.14 where a sunlit cloud next to it was 1.05
        // THE NEW TRAIL (CapsuleTrail + TrailCapsules.shader): the track of the emitters as capsules, radius and fade from the age, no puffs. Drawn IN ADDITION to the old
        // smoke while it is being developed: turn the old trail off (Smoke on/off in Effects) to see it alone.
        public static bool NewTrail = true;
        public static bool NewTrailCloudShadow = true;      // EVE's volumetric clouds shade the trail (their light volume: the sun that gets through the clouds)
        public static float NewTrailCloudShadowStrength = 1f;
        public static int NewTrailEveMapVariant = 0;
        public static bool EveCalibOverlay = false;          // red over the ground where the trail thinks EVE's clouds cast their shadow (calibration)        // the axes of the mapping of EVE's light volume (calibration; 0..15)
        public static bool NewTrailPhysicalLight = true;    // sun scattering + sky light added (the model of cloud renderers and KSA) instead of the blend of the old palette
        public static float NewTrailSunBright = 7f;          // the physical light: brightness of the sun
        public static float NewTrailSkyBright = 1f;          // the physical light: brightness of the sky light
        public static float NewTrailExposure = 1f;           // the physical light by day: exposure of the film curve (0 = off, the light is written as it is and clips to white)
        public static float NewTrailGamma = 1.2f;              // ... and the gamma after the curve (higher = lighter shadows)
        public static float NewTrailRoundLobes = 1.0f;      // 0 = the fbm noise (stringy), 1 = round perlin-worley lobes (like KSA); above 1 the lobes are fuller (less eroded)
        public static float NewTrailGlow = 1.6f;            // the glow of the smoke next to the nozzle: the hot exhaust and the light of the flame on it (not the ground)
        public static bool NewTrailPowder = false;          // the powdery fringe around the edge: off by default (a matter of taste)
        public static float NewTrailDust = 0.7f;            // the powdery fringe around the edge (fine grains of thin smoke), 0 = a clean edge
        public static float NewTrailTailSeconds = 30f;      // s: after a solid motor burns out it keeps giving off a faint smoke this long (0 = off)
        public static float NewTrailTailDensity = 0.12f;    // how dense that smoke is at burnout, as a share of the burning trail (it fades to nothing)
        public static float NewTrailRootWidth = 0.6f;       // the width of the root at the nozzle, as a share of the nozzle radius (1 = the old, wider root that could swell out over the bell)
        public static bool NewTrailRoot = true;            // the new trail grows out of the flame (a tapering root from inside the flame) instead of starting as a round cap below it
        public static bool HideStockSmoke = true;           // with the new trail on: the engines' own smoke is not drawn (stock, SmokeScreen, Waterfall)
        public static bool HideOldTrail = true;             // hides the old trail (puffs) only: the pad, the plumes, the explosions and the new trail stay
        public static float NewTrailMaxRadius = 45f;        // the radius the smoke grows to (m)
        public static float NewTrailGrowTau = 6f;          // the time of growth (s)
        public static float NewTrailLife = 300f;            // the life of the smoke (s), it fades over the last 45%
        public static float NewTrailDensityK = 8f;           // optical density control. The renderer compresses high values before dividing by radius.
        public static bool NewTrailSoftDensity = false;      // false = the classic density law (the control is the extinction, a firm edge, as in the first 1.1.0 build); true = the soft law of build 12 (high values compressed, feathered edge, a weaker erosion inside)
        public static float NewTrailErosion = 0.8f;         // how deep the noise cuts into the shape (0..1)
        public static float NewTrailSharpness = 0.95f;       // the sharpness of the eroded edge (high = crisp cauliflower; 0.45 with the thin smoke of K 8 read as fog)
        public static float NewTrailLightSoft = 0f;       // the edge sharpness the LIGHT march sees (the eye sees NewTrailSharpness): soft shadows inside the smoke (0 = same as the eye)
        // THE TRAIL BY ENGINE TYPE: how much smoke (density) and how wide (size) the trail of an engine that burns this is, relative to a solid motor (1). 0 density = no trail
        public static float TrailDensSolid = 1f, TrailSizeSolid = 0.85f;
        public static float TrailDensKerolox = 0.8f, TrailSizeKerolox = 0.85f;
        public static float TrailDensHydrolox = 0.35f, TrailSizeHydrolox = 0.65f;
        public static float TrailDensMethalox = 0.5f, TrailSizeMethalox = 0.7f;
        public static float TrailDensHypergolic = 0.3f, TrailSizeHypergolic = 0.6f;
        public static float TrailDensNuclear = 0f, TrailSizeNuclear = 0.5f;
        public static bool TrailOnlySolid = true;       // on: solids only; off: use the individual propellant profiles
        public static float TrailDensity(PlumeKind k)
        {
            if (TrailOnlySolid && k != PlumeKind.Solid) return 0f;
            switch (k)
            {
                case PlumeKind.Solid: return TrailDensSolid;
                case PlumeKind.Kerolox: return TrailDensKerolox;
                case PlumeKind.Hydrolox: return TrailDensHydrolox;
                case PlumeKind.Methalox: return TrailDensMethalox;
                case PlumeKind.Hypergolic: return TrailDensHypergolic;
                case PlumeKind.Nuclear: return TrailDensNuclear;
                default: return 0f;
            }
        }
        // How long each kind's trail stays (x "Stays for") and how wide it grows (x "Spread"), relative to a solid motor. Art-directed: a hydrogen engine leaves
        // only vapour that is gone in seconds.
        public static float TrailLifeSolid = 1f, TrailSpreadSolid = 1f;
        public static float TrailLifeKerolox = 1f, TrailSpreadKerolox = 0.85f;
        public static float TrailLifeHydrolox = 0.12f, TrailSpreadHydrolox = 0.65f;
        public static float TrailLifeMethalox = 0.35f, TrailSpreadMethalox = 0.75f;
        public static float TrailLifeHypergolic = 1f, TrailSpreadHypergolic = 1f;
        public static float TrailLifeNuclear = 1f, TrailSpreadNuclear = 1f;
        public static float TrailPersistence(PlumeKind k)
        {
            switch (k)
            {
                case PlumeKind.Solid: return TrailLifeSolid;
                case PlumeKind.Kerolox: return TrailLifeKerolox;
                case PlumeKind.Hydrolox: return TrailLifeHydrolox;
                case PlumeKind.Methalox: return TrailLifeMethalox;
                case PlumeKind.Hypergolic: return TrailLifeHypergolic;
                case PlumeKind.Nuclear: return TrailLifeNuclear;
                default: return 1f;
            }
        }
        public static float TrailSpread(PlumeKind k)
        {
            switch (k)
            {
                case PlumeKind.Solid: return TrailSpreadSolid;
                case PlumeKind.Kerolox: return TrailSpreadKerolox;
                case PlumeKind.Hydrolox: return TrailSpreadHydrolox;
                case PlumeKind.Methalox: return TrailSpreadMethalox;
                case PlumeKind.Hypergolic: return TrailSpreadHypergolic;
                case PlumeKind.Nuclear: return TrailSpreadNuclear;
                default: return 1f;
            }
        }

        // SOOT: how dark the smoke of each kind is where it leaves the engine (0 = white, 1 = black). RP-1 burns fuel-rich and leaves soot; hydrogen and methane none to
        // speak of; the white smoke of a solid motor (alumina) is the look the trail was tuned on, so it stays at 0. The soot thins out with age as the air dilutes it, and
        // the smoke goes on as the plain white-grey one.
        public static float TrailSootSolid = 0f, TrailSootKerolox = 0.55f, TrailSootHydrolox = 0f;
        public static float TrailSootMethalox = 0.08f, TrailSootHypergolic = 0.12f, TrailSootNuclear = 0f;
        public static float TrailSootTime = 18f;            // s: the soot falls to 1/e of its first value in this time
        public static float TrailSootDarkness = 0.8f;       // how dark full soot is: the smoke keeps 1 - this of its light
        public static float TrailSoot(PlumeKind k)
        {
            switch (k)
            {
                case PlumeKind.Solid: return TrailSootSolid;
                case PlumeKind.Kerolox: return TrailSootKerolox;
                case PlumeKind.Hydrolox: return TrailSootHydrolox;
                case PlumeKind.Methalox: return TrailSootMethalox;
                case PlumeKind.Hypergolic: return TrailSootHypergolic;
                case PlumeKind.Nuclear: return TrailSootNuclear;
                default: return 0f;
            }
        }

        public static float TrailSize(PlumeKind k)
        {
            switch (k)
            {
                case PlumeKind.Solid: return TrailSizeSolid;
                case PlumeKind.Kerolox: return TrailSizeKerolox;
                case PlumeKind.Hydrolox: return TrailSizeHydrolox;
                case PlumeKind.Methalox: return TrailSizeMethalox;
                case PlumeKind.Hypergolic: return TrailSizeHypergolic;
                case PlumeKind.Nuclear: return TrailSizeNuclear;
                default: return 0.5f;
            }
        }
        public static bool ModEnabled = true;               // the master switch: off = no assets loaded, no hooks, nothing runs (saved with the settings)
        public static float NewTrailEndAltitude = 25f;      // km: the trail does not exist above this altitude (0 = no limit); below it the smoke thins out over the fade length
        public static float NewTrailFadeLength = 10f;       // km: the length over which the trail thins out before it ends
        public static float NewTrailFill = 0f;              // the inner fill: from this profile inward the smoke is solid (the noise shapes only the surface; 0 = off)
        public static float NewTrailNoiseFreq = 0.005f;    // noise frequency (1/m) at the radius of 80 m: the lobes are about 1 / this wide
        public static float NewTrailShadowExt = 1.4f;       // how much of the extinction the light feels (self-shadow depth)
        public static float NewTrailLightReach = 1.2f;      // the length of the light march (in radii)
        public static float NewTrailSkyOcc = 0.8f;          // how much the smoke above blocks the sky light (dark undersides)
        public static float NewTrailEngineLight = 1.0f;     // the light of the engine's flame on the smoke next to it (0 = off)
        public static float NewTrailNoiseMip = 0.25f;        // the noise is read at the mip of the step of the ray (the footprint x this; 0 = always the finest level, 0.25 = two levels sharper than the step)
        public static float NewTrailLod = 1f;                // level of detail: the trail uses every 2nd node beyond 1 km and every 4th beyond 3 km from the camera (x the distances; 0 = off)
        public static bool NewTrailMergeNozzles = true;     // close nozzles pointing the same way hand over to one common column; off = every nozzle keeps its own trail
        public static float NewTrailJetPush = 1f;          // how hard the jet of a nozzle throws the fresh smoke on: 1 = by the jet law (TrailJet: it also widens it), 0 = it stays where it is born
        public static float NewTrailWind = 2.0f;              // m/s: winds that differ with the altitude bend the old smoke (0 = off)
        public static float NewTrailWeather = 1f;             // moist and dry layers of the air change the trail laid in them (CapsuleTrail.Weather; 0 = off)
        public static float NewTrailRise = 0.5f;             // m/s: how fast the heat lifts the smoke at first (it slows down with the age)
        public static float NewTrailLively = 1.4f;           // x the wander of the column, and how fast it moves on (0 = frozen where it was laid)
        public static float NewTrailWobble = 0.3f;           // how much the width wanders and the column meanders (0 = a straight machined cone)
        public static bool NewTrailAerial = false;          // aerial perspective (far smoke veiled by the air): off for now, to be done properly later
        public static bool NewTrailShadow = true;           // the trail casts a shadow on the ground and the scene (strength and floor: the cast shadow settings)
        public static bool NewTrailLightEverySample = true;  // every sample of the smoke gets its own light while the ray lets through more than a tenth; off = reused for 2-4 samples (faster, flat plates)
        public static bool NewTrailShadowMap = true;        // the cast shadow and the far part of the light of the trail come from shadow maps (cascades drawn from the sun); off = every pixel marches a ray toward the sun
        public static float NewTrailFarShadow = 0.5f;       // how much of the smoke farther toward the sun than the light march reaches (from the maps) shades the smoke itself (0 = none)
        public static float NewTrailDetail = 0.35f;           // the second, smaller scale of lobes (cauliflower) on the big ones
        public static float NewTrailSilver = 6f;            // the light that shines through the thin parts of the smoke toward the sun (silver lining), 0 = off
        public static float NewTrailTint = 0.4f;           // how much of the colour of the light (low sun, sky, ground) the smoke keeps: 0 = neutral grey, 1 = all of it
        public static float NewTrailBillow = 0f;             // how far the big lobes move the edge (fraction of the radius)
        public static float NewTrailBillowFreq = 0.37f;     // the frequency of the big lobes relative to the erosion noise
        public static float NewTrailLightGain = 0.7f;      // how much of the sun the smoke takes (low = more contrast inside the plume)
        public static float NewTrailSun = 5f;               // the brightness of the sun-lit smoke
        public static float NewTrailAmbient = 0.35f;       // the least light (shadow floor)
        public static float NewTrailDarkEdge = 0.05f;        // the multiple scattering at the rim (1 = no dark edge)

        public static bool TrailSpatialIndex = true;
        public static bool TrailLightRayCulling = true;
        public static bool TrailDepthSlices = true;
        public static bool TrailCostDebug = false;
        public static float ShadowCastDebug = 0f;

        // Brightness of the lit side. The shader's default is already at the ceiling,
        // which leaves shading no range to work in.
        public static float SunlitBrightness = 0.78f;

        // ---- simulation, read by LaunchSmokeController (not shader values) ----

        // Retropropulsion umbrella. Firing into the airstream, the exhaust cannot simply
        // stream ahead: it meets the oncoming air, stagnates where its momentum balances
        // the freestream, and turns radially outward into a canopy that the airstream then
        // sweeps back around the vehicle.
        //
        // Mechanically this is the same thing as the ground cloud - an axial jet hitting a
        // barrier and converting to radial spread - except the barrier is the air rather
        // than the pad, which is why the numbers here look like the ground cloud's.
        // Slow wander in the column's thickness. See ColumnWander in SmokeVolumeGroup.
        public static float ColumnWander = 0f;

        // Puff size and spawn standoff, both in METRES - so both are tied to the scale of
        // the system being flown. The defaults were tuned on stock Kerbin; on a real-scale
        // system the rockets are several times larger and a trail sized for stock reads as
        // far too thin next to the vehicle.
        // Horizontal drift every puff converges to, in m/s. Coherent and cumulative, so
        // small numbers travel a long way over a 150s life - see the note in Tick.

        // Reference: Space Shuttle's twin SRBs - the plume billows out to many times the
        // booster's own diameter within the first couple of seconds off the nozzle, not
        // over a slow multi-second ramp. 18 was tuned for a slimmer trail; this is closer
        // to that reference. See also SrbJetPhaseTime and clusterStartSize below.
        // Nozzle-size scaling: plume size follows the engine's physical diameter (part width
        // across the thrust axis) instead of just the engine count, so a small motor no
        // longer smokes like a giant one. The reference is the diameter that gets exactly
        // MaxPuffSize - roughly a Shuttle-class booster, what the sizes were tuned on.
        // Power 1 = plume width proportional to nozzle diameter.
        public static bool NozzleScaleEnabled = true;
        public static float NozzleReferenceDiameter = 3.7f;
        public static float NozzleScalePower = 1f;
        public static float NozzleScaleMin = 0.1f;
        // Seconds over which the nozzle-size factor eases when the set of firing engines changes (a booster
        // burns out, an engine cuts off). Longer = the trail narrows more gradually instead of in a step.
        public static float NozzleFactorEase = 1.5f;
        // Spine detail falloff with age, in seconds (0 = one global stride as before). A puff older than
        // bandT keeps every 2nd spawn index, older than 3 bandT every 4th, and so on, so points leave the spine
        // one at a time instead of half of them at once.
        public static float MaxPuffSize = 11.2597f;
        // --- emission density (30 IX, live) --------------------------------------------------
        // Seconds between puffs while flying slowly; gaps between physics frames are filled by
        // interpolation anyway. Lower = denser chain, so single puffs no longer read as separate blobs.
        public static float SpawnInterval = 0.03f;
        // Scales both spacing limits (as a fraction of the puff radius). Lower = puffs packed closer.

        // --- engine-flame lighting of the smoke (30 IX) --------------------------------------
        // The exhaust is a light source: smoke near the nozzle picks up warm orange light, strongest at
        // the flame and fading with distance (1 / (1 + (d/range)^2)). 0 = off.
        // Distance (m) at which the flame light has fallen to half, before the nozzle-size factor.
        // Real Unity point lights for the engine flames (lights the pad, ground, rocket and scenery)
        // Flame deflector / pad: water deluge steam and the glowing deflected flame
        // Pad flow rays (experimental, off): rays find where the exhaust meets the pad and where it flows from there
        // Pad cloud: billows on rails along the PadFlow paths (the Saturn V cloud); needs the pad flow rays, which it switches on
        // --- plume growth (30 IX, all live) --------------------------------------------------
        // Radius of the smoke at the nozzle, before the nozzle-size factor. Small = narrow start.
        public static float StartSize = 1.5f;
        // Seconds for a puff to reach MaxPuffSize. Longer = gentler, more gradual widening.
        // Shape of the non-SRB growth curve (1-(1-t)^n); only matters outside SRB mode.
        // Below this speed (m/s) puffs keep their full size; above SpeedThinTrailMax they shrink to
        // ThinTrailSizeMult of it (fast flight leaves a thinner trail).
        public static float SpeedBillowMin = 20f;
        public static float SpeedThinTrailMax = 500f;
        public static float ThinTrailSizeMult = 0.8f;
        public static float SpawnOffset = 32.2541f;

        // --- landing cloud (28 IX) -------------------------------------------------------
        // Big, dramatic ground-effect cloud during a powered landing - the Starship/booster
        // "flame diverter" look. Deliberately an EXCEPTION to SrbOnly rather than a reason
        // to reopen it: it bypasses the solid-motor filter only while IsLanding is true
        // (see LaunchSmokeController.IsLanding), so a liquid engine still emits nothing at
        // any other point in flight. Reuses the existing trail/puff system rather than the
        // old raycast-based ground cloud (groundCloudEnabled), which flickered badly and
        // stayed off - a local size/density boost on ordinary puffs is far less code to
        // get wrong. Water/ground/deflector material distinction is a later pass.
        // OFF by default (29 IX). The ray-chain splash rendered as thin, banded domes off to
        // the side of the lander; the dust the user actually liked at the vessel's feet was
        // KerbalFX's. Stays in the code, opt-in, until it is rebuilt as a proper radial
        // dust ring instead of capsule chains.
        // Altitude below which a descending, firing engine counts as "landing".
        public static float LandingCloudAltitude = 150f;
        // Vertical speed (m/s, negative = falling) below which the vessel counts as
        // descending. Small negative rather than 0, so a hover right at this altitude
        // does not flicker in and out of landing mode.
        // Size of each ground-splash puff (see LaunchSmokeController's isLanding block),
        // as a multiplier the same way groundCloudSizeScale works for the old pad-deflector
        // system. NOT applied to the live tip any more - see below.
        // 0.5, was 2.5 (29 IX): splash puffs grow to MaxPuffSize * engine size factor and
        // are THEN multiplied by this, so 2.5 gave a ~12 m radius cloud from a 0.8 m
        // engine - the "oversized second smoke" next to the correct small young puffs.
        // Reworked (28 IX, second pass): this used to BOOST the live tip's density/size in
        // place, which is exactly what produced the reported "mushroom"/"balloon" - the
        // tip barely moves while hovering to land, so growing it there just inflates a
        // sphere at one point instead of a cloud that spreads. Real ground effect is the
        // opposite of dense: exhaust that has just bounced off a hard surface and is
        // OUTRUNNING the smoke behind it reads as thin and fast, not thick and slow. Now
        // the density of each ground-splash puff instead (see LandingCloudSpreadSpeed
        // below), and defaults far below 1 rather than above it.
        // Outward speed of the splash, m/s at full throttle - this is what makes it a
        // skirt spreading out along the ground rather than a cloud growing in place.
        // Reference: real ground-effect gas is moving fast (it just left a nozzle and
        // bounced), well above the ~15-25 m/s the ordinary launch-pad ground impingement
        // kick uses, which is tuned for a much smaller, grazing deflection instead of a
        // near-vertical impact.
        public static float LandingCloudSpreadSpeed = 90f;
        // Number of FIXED, evenly-spaced rays the splash spreads along, once the
        // exhaust-to-ground raycast connects - not a per-tick random-direction count any
        // more. One puff is added to every ray each tick (see AddGroundPuff/
        // BuildActiveOrderedList), so each ray keeps extending the same streak instead of
        // scattering a new random heading every frame - the "jet stream" look asked for,
        // rather than a puffy cloud.
        // How far below the engine the ground raycast looks before giving up. Generous
        // next to LandingCloudAltitude so the splash starts a little before the vessel
        // is technically "on the ground" - real ground effect builds up over the last
        // stretch of the descent, not instantaneously at touchdown.
        // Multiplier on the splash reach, which itself follows KerbalFX ImpactPuffs
        // (bimo1d, Unlicense): 10 m at low thrust to 28 m at full thrust, scaled up for
        // engines larger than the reference. Ground effect is a close-range phenomenon.

        // OFF by default. Retropropulsion is a liquid-engine manoeuvre, and in SRB-only
        // mode the detector's only remaining effect was a false positive: a hard
        // pitch-over could swing the nozzle close enough to the flight path to trip it,
        // and the plume was then flung sideways and ahead as if the rocket were on fire.
        // Radial speed given to a puff as it stagnates. Sets how wide the canopy opens.
        // Speed of the jet leaving the nozzle into the airstream, before it stagnates.
        // How much of the vessel's OWN speed the canopy is swept back at. 1 means the
        // stagnated gas is fully at rest in the air, which is the physical case; lower
        // keeps it hanging with the vehicle for longer.
        // Extra metres the spawn point is pushed AHEAD of the vehicle while retro-burning,
        // standing in for how far the plume penetrates before it stagnates. Without a
        // standoff the canopy forms on top of the vessel instead of ahead of it.

        // Altitude plume bloom - the "jellyfish". As ambient pressure falls the nozzle is
        // increasingly underexpanded, so the exhaust stops being a column and flares into a
        // huge translucent bell. It is the SAME plume as the launch column, not a second
        // effect: driven by one continuous pressure term, a real ascent passes smoothly
        // from one look to the other. Two discrete modes would visibly switch mid-flight.
        // How the plume thins as it expands, as an exponent on the size boost.
        //
        // Derived rather than dialled in by hand, because the two are not independent: the
        // same exhaust spread over a plume N times wider fills N^3 the volume, so density
        // falls as 1/N^3, while the path a ray takes through it only grows as N. Optical
        // depth therefore goes as 1/N^2 - which is why a real high-altitude plume is
        // enormous and see-through at the same time.
        //
        // 2 is that physical value. Lower keeps more of the milky look, 0 disables
        // thinning entirely and gives back a fat opaque column.
        // Radial speed at full bloom. This is what opens the bell.
        // Seconds for the bell to open. Deliberately short and separate from growthTime:
        // at orbital speed even a few seconds is tens of kilometres of trail, and the
        // plume is supposed to flare right behind the nozzle.
        // Puff size multiplier at full bloom. Note the sign: the plume gets BIGGER with
        // altitude, where the old altitude fade shrank it.
        // Calibrated against Avalanche's SolidSmoke rather than set by eye. Its particle
        // growth curve (logGrowScale) runs from 1x at sea level to 5x in vacuum; 150x was
        // a guess that overshot by a factor of thirty and produced the balloons and giant
        // spheres. A solid motor also burns out around 40-50km, well before the regime
        // where anything like a jellyfish bloom would form.
                // Multiplier on the EXCESS over the physical sqrt(pressure ratio) curve - see
        // PlumeBloomWidth in LaunchSmokeController. 1 = the honest physical relation with
        // no exaggeration; raise it if that still reads too subtle next to a reference
        // photo once actually seen in-game.

        // Ambient pressure (kPa) below which the bloom stops growing further. Real physics
        // has no such floor - an underexpanded jet keeps widening all the way to vacuum -
        // this exists purely so the box, sample count and puff density stay in a sane
        // range once the air is functionally gone. 0.05 kPa is close to where a real-scale
        // SRB burns out anyway, so it is rarely the limiting factor in practice.
        // Thin air means a thin plume, but not an absent one - the jellyfish is faint and
        // translucent, so alpha fades toward this floor rather than to zero.

        // Whether to emit at all on a body with no atmosphere. Off: this is a SMOKE
        // trail, and smoke needs air - the exhaust has nothing to entrain and nothing to
        // hold it in a column, so a dense plume on the Mun reads as a bug, which is
        // exactly how it was reported. On for anyone who wants the look anyway.
        //
        // Keyed on whether the BODY has an atmosphere, not on the local pressure: above
        // Kerbin's atmosphere the pressure is zero too, and gating on that would delete
        // the high-altitude bloom just where it is most worth seeing.
        public static bool AirlessBodyPlume = false;

        public static void Apply(MaterialPropertyBlock block)
        {
            block.SetFloat("_Density", Density);
            block.SetFloat("_Absorption", Absorption);
            block.SetFloat("_DetailStrength", DetailStrength);
            block.SetFloat("_DetailBias", DetailBias);
            block.SetFloat("_SizeFreqTracking", SizeFreqTracking);
            block.SetFloat("_EdgeErosionStrength", EdgeErosionStrength);
            block.SetFloat("_GrainStrength", GrainStrength);
            block.SetFloat("_GrainScale", GrainScale);
            block.SetFloat("_SilhouetteWarpStrength", SilhouetteWarpStrength);
            block.SetFloat("_SilhouetteWarpScale", SilhouetteWarpScale);
            block.SetFloat("_VortexScale", VortexScale);
            block.SetFloat("_VortexStrength", VortexStrength);
            block.SetFloat("_SilhouetteNoiseScale", SilhouetteNoiseScale);
            block.SetFloat("_AmbientFloor", AmbientFloor);
            block.SetFloat("_SpineBlend", SpineBlend);
            block.SetVector("_ScrollSpeed", new Vector4(ScrollSpeed.x, ScrollSpeed.y, ScrollSpeed.z, 0f));
            block.SetFloat("_NoiseAnimation", NoiseAnimation);
            block.SetFloat("_MacroNoiseScale", MacroNoiseScale);
            block.SetFloat("_MacroStrength", MacroStrength);
            block.SetFloat("_ShadowExtinction", ShadowExtinction);
            block.SetFloat("_SkyOcclusionDistance", SkyOcclusionDistance);
            block.SetFloat("_SkyOcclusionStrength", SkyOcclusionStrength);
            block.SetFloat("_LightMarchDistance", LightReach);
            block.SetFloat("_LightSizeScaling", LightSizeScaling);
            block.SetFloat("_DetailShadeStrength", DetailShadeStrength);
            block.SetFloat("_BillowMix", BillowMix);
            block.SetFloat("_BillowCell", BillowCell);
            block.SetFloat("_BillowErode", BillowErode);
            block.SetFloat("_BillowAmp", BillowAmp);
            block.SetFloat("_LobeMix", LobeMix);
            block.SetFloat("_ErodeMix", ErodeMix);
            block.SetFloat("_ErodeDepth", ErodeDepth);
            block.SetFloat("_ErodeSharp", ErodeSharp);
            block.SetFloat("_ErodeBoost", ErodeBoost);
            block.SetFloat("_Protrude", Mathf.Clamp01(EdgeProtrusion));
            block.SetFloat("_RimLight", RimLight);
            block.SetFloat("_WispStretch", EdgeWispStretch);
            block.SetFloat("_Swirl", EdgeSwirl);
            block.SetFloat("_SteamBright", SteamBright);
            block.SetFloat("_SteamWhite", SteamWhite);
            block.SetFloat("_FineDetail", FineDetail);
            block.SetFloat("_AerialStrength", AerialStrength);
            block.SetFloat("_RoundLobes", EdgeRoundLobes ? 1f : 0f);
            block.SetFloat("_MSMix", MSMix);
            block.SetFloat("_DarkEdge", DarkEdge);
            block.SetFloat("_ProfileAO", ProfileAO ? 1f : 0f);
            block.SetFloat("_LobeCell", LobeCell);
            block.SetFloat("_FacingShade", FacingShade);
            block.SetFloat("_EdgeGlow", EdgeGlow);
            block.SetFloat("_EdgeFeather", EdgeFeather);
            block.SetFloat("_LightJitter", LightJitter);
            block.SetFloat("_MarchJitter", MarchJitter);
            block.SetFloat("_ShadowStrength", ShadowStrength);
            block.SetColor("_SunlitColor",
                new Color(SunlitBrightness, SunlitBrightness * 0.99f, SunlitBrightness * 0.97f));          // the colour of the sun at the smoke's place: ScattererSun.ApplyAt
            block.SetColor("_ShadowColor", Color.Lerp(
                new Color(0.95f, 0.96f, 0.99f), new Color(0.30f, 0.34f, 0.42f), ShadowDarkness));

            block.SetFloat("_UseMiePhase", UseMiePhase ? 1f : 0f);
            block.SetFloat("_MieParticleDiameter", MieParticleDiameter);
            block.SetFloat("_MieFloor", MieFloor);
            block.SetFloat("_PhaseMax", PhaseMax);
            block.SetFloat("_AntiTile", AntiTile);
            block.SetFloat("_DebugBox", DebugBox ? 1f : 0f);
            block.SetFloat("_NormalShade", NormalShade);
            block.SetFloat("_ForwardScatterG", ForwardScatterG);
            block.SetFloat("_ScatterIntensity", ScatterIntensity);
            block.SetFloat("_MultiScatterG", MultiScatterG);
            block.SetFloat("_MultiScatterIntensity", MultiScatterIntensity);
            block.SetFloat("_PowderStrength", PowderStrength);
            block.SetFloat("_ThinEdgeSoftness", ThinEdgeSoftness);
            block.SetFloat("_ThinDetailFade", ThinDetailFade);
            block.SetFloat("_ShadowCastDebug", ShadowCastDebug);
            block.SetFloat("_NightAmbient", NightAmbient);
            block.SetFloat("_TerminatorSoftness", TerminatorSoftness);
            block.SetFloat("_SkyTintStrength", SkyTintStrength);
            block.SetFloat("_Washout", Washout);
            block.SetFloat("_WashoutDesaturate", WashoutDesaturate);

            // The tint dials interpolate from a grey of the SAME luminance, so changing hue
            // doesn't also change brightness. Both then blend towards the scene's own light
            // probe: the fixed colours were picked under one lighting condition and stayed
            // that way at sunset and on other bodies. Blend, not replace - the probe can be
            // very dim, and ambient is all that keeps the shaded side off black.
            Color skyBase = Color.Lerp(
                new Color(0.72f, 0.72f, 0.72f), new Color(0.55f, 0.68f, 0.92f), SkyTint);
            Color groundBase = Color.Lerp(
                new Color(0.46f, 0.46f, 0.46f), new Color(0.46f, 0.47f, 0.44f), GroundTint);
            // Guarded. RenderSettings only carries a split sky/ground ambient when the
            // scene is in trilight mode; in flat-ambient mode those two read near black,
            // and following them at full blend would drain the shaded side to nothing.
            // Fall back to the hand-picked pair when the probe has nothing to say.
            Color probeSky = RenderSettings.ambientSkyColor;
            Color probeGround = RenderSettings.ambientGroundColor;
            float probeBlend = (probeSky.grayscale + probeGround.grayscale) > 0.02f
                ? SceneAmbientBlend : 0f;
            Color skyFinal = Color.Lerp(skyBase, probeSky, probeBlend);
            Color groundFinal = Color.Lerp(groundBase, probeGround, probeBlend);
            if (AnalyticAmbient > 0.001f)
            {
                Vector4 sv = Shader.GetGlobalVector("_SmokeSunDir");
                Vector4 uv = Shader.GetGlobalVector("_SmokeUpDir");
                Vector3 toSun = new Vector3(sv.x, sv.y, sv.z);
                Vector3 up = new Vector3(uv.x, uv.y, uv.z);
                if (toSun.sqrMagnitude > 0.0001f && up.sqrMagnitude > 0.0001f)
                {
                    float elev = Vector3.Dot(toSun.normalized, up.normalized);
                    float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.12f, 0.35f, elev));
                    float twi = Mathf.Exp(-Mathf.Pow((elev - 0.03f) / 0.16f, 2f));
                    Color zenith = Color.Lerp(new Color(0.03f, 0.04f, 0.09f), new Color(0.36f, 0.56f, 1.0f), day);
                    Color horizon = Color.Lerp(new Color(0.05f, 0.06f, 0.10f), new Color(0.80f, 0.86f, 0.97f), day);
                    Color skyA = Color.Lerp(horizon, zenith, 0.55f);
                    skyA = Color.Lerp(skyA, new Color(1.0f, 0.58f, 0.36f), 0.40f * twi);
                    float skyLevel = Mathf.Lerp(0.30f, 1.0f, day);
                    skyA = new Color(skyA.r * skyLevel, skyA.g * skyLevel, skyA.b * skyLevel);
                    float sunOnGround = Mathf.Clamp01(elev * 1.2f + 0.1f);
                    float bounce = 0.22f + 0.78f * sunOnGround;
                    Color groundA = new Color(0.40f, 0.44f, 0.30f);
                    groundA = Color.Lerp(groundA, new Color(0.55f, 0.36f, 0.26f), 0.5f * twi);
                    groundA = new Color(groundA.r * bounce, groundA.g * bounce, groundA.b * bounce);
                    skyFinal = Color.Lerp(skyFinal, skyA, AnalyticAmbient);
                    groundFinal = Color.Lerp(groundFinal, groundA, AnalyticAmbient);
                }
            }
            block.SetColor("_AmbientSkyColor", skyFinal);
            block.SetColor("_AmbientGroundColor", groundFinal);
        }
    }
}
