<!-- SpaceDock page of the mod (https://spacedock.info/mod/4618): paste the SHORT DESCRIPTION into "Short description" and the rest into "Description" (it is markdown). -->

## SHORT DESCRIPTION

Volumetric, raymarched rocket smoke trails for KSP 1.12.x: every solid booster leaves its own soft, sun- and cloud-lit trail. Works best with Waterfall and Avalanche Plumes.

## DESCRIPTION

![Raymarched Plume Trails](https://raw.githubusercontent.com/deltaspacesystems-ksp/raymarched-plume-trails/main/Icons/banner_1280x640.png)

Volumetric exhaust smoke for rockets. It's raymarched (not particles!): every trail is a chain of capsules marched by the GPU and lit with Henyey-Greenstein phase scattering and multiple scattering, so it has a soft bright core and a darker edge.

### Features

- **Every solid booster leaves its own trail** from its own nozzle; the trails widen and merge into one column. By default only solid boosters smoke (one switch in the window gives every engine a trail)
- The smoke starts where the engine flame ends and grows out of it. It leaves the flame with a speed, the air brakes it, the heat lifts it, and the column keeps swirling. It thins out with altitude (ends at 25 km by default, adjustable)
- Lit by the colour of the sun and the sky (Scatterer) and by the clouds (EVE); casts a shadow on the ground
- Cleared on Revert Flight and when you leave to the space centre; a burnt-out booster that is staged away stops smoking
- **Waterfall and Avalanche Plumes**: the smoke continues from the end of the Waterfall flame, motors with Avalanche's SolidSmoke effect count as solid, and Avalanche's own particle smoke is hidden under the trail
- Optional physical plumes (shock diamonds, afterburning) that take their size, expansion and colours from the Waterfall flame of the engine (off by default, experimental)
- Heat haze over the nozzle, and a scene light of the flame that follows Waterfall's own flame light
- In-game config editor (Simple and Advanced view), quality selector with auto adjusting to the frame rate, optional temporal upscaling on lower presets

**Windows only** for now (Linux and macOS shaders later).

### Installation

Download the zip, open your KSP folder and copy the `GameData` folder from the zip into your KSP `GameData`, so that you end up with `GameData/RaymarchedPlumeTrails`. If you have an older `VolumetricContrails` folder from a previous version, delete it first.

Nothing is required except KSP 1.12.x. Recommended, optional: Waterfall and Avalanche Plumes (flames and ignition), SmokeScreen (Avalanche needs it), Scatterer and EVE (sky and cloud lighting), ModuleManager. The settings are in the in-game mod window (toolbar icon in flight).

### Reporting a bug

Please attach your `KSP.log` (zipped) to the bug on Discord. The mod writes the lines `[PlumeTrails] emit:` and `[PlumeTrails] trail:` every few seconds while an engine fires: they say what the mod did. A screenshot with the mod window open helps too.

### Links

- Source: https://github.com/deltaspacesystems-ksp/raymarched-plume-trails
- Discord: https://discord.gg/mrWnhRyV3u

KSA inspired me to make this mod. AI assisted, learning C# on it, and I made it for fun! Icon by Kyle Kerman.

### Licence

CC BY-NC-SA 4.0 (https://creativecommons.org/licenses/by-nc-sa/4.0/)
