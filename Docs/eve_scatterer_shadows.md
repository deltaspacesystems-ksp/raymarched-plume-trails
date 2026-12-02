# Shadows from EVE and Scatterer on our smoke - research (2026-10-16)

Sources read: Scatterer master (public, github.com/LGhassen/Scatterer), EVE Redux branch `release-5` (public C# + some shaders,
github.com/LGhassen/EnvironmentalVisualEnhancements), strings of the installed `Atmosphere.dll`. EVE's raymarched-cloud shaders
(`RaymarchedClouds/RaymarchedCloudCore.cginc`, `LightVolumeShadow`, `ReprojectLightVolume`) are NOT public.

## 1. EVE volumetric clouds: the light volume (cloud shadow in 3D) - the best source
`Atmosphere/RaymarchedClouds/LightVolume/LightVolume.cs`, `Update()`: every frame EVE sets GLOBAL shader values:
- `lightVolume`, `directLightVolume` - 3D render texture: the sun light that reaches each point of the cloud shell through the clouds
  (also an ambient part in other slices; `lightVolumeZClamp`, `ambientVolumeZClamp` separate them)
- `worldToParaboloid`, `paraboloidToWorld` (matrices), `paraboloidPosition` (world position of the volume)
- `lightVolumeDimensions`, `combinedLightVolumeDimensions`, `invCombinedLightVolumeDimensions`
- `innerLightVolumeRadius`, `outerLightVolumeRadius` - the cloud shell (radii from the planet centre)
- the volume frame: `Matrix4x4.TRS(volumePos, LookRotation(normalize(volumePos - planetPos)), 1)` -> local z = up at the volume centre;
  the volume sits above the camera, its radius covers the clouds up to the horizon (`MoveLightVolumeIfNeeded`), reprojected when it moves.
- Unknown (in the private shaders): how a world point maps to the texture coordinates (a paraboloid mapping of the horizontal position,
  altitude between inner and outer radius as the third coordinate). Needed before we can sample it.
Use for the smoke: from a smoke point go toward the sun to the INNER cloud radius (the cloud base); the light volume there = how much sun
gets through the clouds. Multiply the sun term of the trail by it (KSA does the same with its cloud shadow volume).

## 2. EVE 2D layers and the shadow caster (fallback)
`ScreenSpaceCloudShadow.shader` (public): per scene pixel, a ray toward the sun to the shadow-caster sphere (`_Radius`), the cloud
coverage there (`_MainTex` cubemap / alpha map through `_MainRotation`, `_DetailRotation`), remapped by `cloudTimeFadeCoverage`,
times `_ShadowFactor`. With volumetric clouds it calls `SampleCloudDensity` (private) at that point, transmittance
`fakedMultiScatteringBeerAbsorption(density * 20)`. Material values reachable by reflection the way Scatterer does it
(`EVEReflectionHandler.cs`: `Atmosphere.CloudsManager.instance` -> `ObjectList` -> `layer2D.screenSpaceShadow.material`).
Our version: same sphere intersection from the smoke point, sample the coverage with the same rotation -> sun multiplier.

## 3. Scatterer: the sun's shadow map (terrain, buildings, the rocket on the smoke)
`ShadowMapRetrieveCommandBuffer.cs`: on the sun light, `LightEvent.AfterShadowMap`, `SetGlobalTexture("_ShadowMapTextureScatterer", CurrentActive)`.
`ShadowMapCopier.cs`: a copy `_ShadowMapTextureCopyScatterer` on request. With the cascade matrices (`unity_WorldToShadow[4]`,
`_LightSplitsNear/Far`, still set later in the frame in the built-in pipeline - to verify) a smoke point can be tested against the
shadow map: the launch tower / the pad / the rocket shadow on the pad cloud and the lowest part of the trail.

## 4. Scatterer: sun colour at the smoke (already used: ScattererSun) - includes the atmosphere; planet shadow (eclipse) via `day`.

## Next step
A runtime dump (Tools/AutoTest, `script = diag`, writes envdiag_pad.txt): which of these globals are set, the texture types and sizes,
EVE's cloud objects and materials. Then: (a) cloud coverage shadow on the trail (2), (b) the light volume once its mapping is known (1),
(c) the sun shadow map for the pad cloud (3).

## Result of the dump (2026-10-16, Kerbin/JNSQ at the KSC, PluginData/eve_dump)
- `directLightVolume` = 224x224x64 RHalf, slices 0-31 direct, 32-63 ambient (`lightVolumeZClamp` = 0..0.492).
- The texel is the OPTICAL DEPTH between the point and the sun through the clouds, not the light: ~0.006 in clear air, 0.1-0.4 under
  cumulus, 0 above the clouds; the pattern of a lower slice is the slice above moved away from the sun by tan(sun zenith) per metre.
- Mapping (the slices line up in world space at correlation 0.75-0.92): local = worldToParaboloid * p, d = normalize(local),
  uv = d.xy / (1 + d.z) * 0.5 + 0.5 (no swap or flip; x verified by the shadow shift, y assumed), w = altitude fraction in the shell * 0.5.
- The origin of the volume sits at the cloud base (here the inner radius is 20 m below sea level), so the ground and the smoke map near the
  rim: about 180 m per texel radially at 2 km, a few km per texel at 10 km. Fine for cloud shadows on nearby smoke.
- The trail uses T = exp(-14 * strength * od), sampled at the smoke point itself (sun angle included by EVE).
