<p align="center">
  <img src="Icons/rpt_banner.png" alt="Raymarched Plume Trails: volumetric rocket smoke for KSP" width="100%">
</p>

<p align="center">
  <a href="https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases"><img src="https://img.shields.io/github/v/release/deltaspacesystems-ksp/raymarched-plume-trails?include_prereleases&label=newest&color=2563d6" alt="Newest release"></a>
  <a href="https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases"><img src="https://img.shields.io/github/downloads/deltaspacesystems-ksp/raymarched-plume-trails/total?color=e85a2c" alt="GitHub downloads"></a>
  <a href="https://spacedock.info/mod/4618"><img src="https://img.shields.io/badge/SpaceDock-download-2563d6" alt="SpaceDock"></a>
  <a href="https://www.kerbalspaceprogram.com/"><img src="https://img.shields.io/badge/KSP-1.12.5-15161d" alt="KSP 1.12.5"></a>
  <a href="https://discord.gg/mrWnhRyV3u"><img src="https://img.shields.io/badge/Discord-join-5865F2" alt="Discord"></a>
</p>

# Raymarched Plume Trails

Volumetric rocket smoke for KSP. Not particles: every trail is raymarched on the GPU and lit by the sun and the sky, so it has a soft bright core and a darker edge.

**Windows only** for now (Linux and macOS shaders coming later).

> **1.1.0 is in beta.** The newest build (Beta 2.1) has not been heavily tested. If it misbehaves, tell me on Discord, or use the older V1 RC1 from SpaceDock.
>
> **Get the newest build:** [1.1.0 Beta 2.1](https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases/tag/v1.1.0-beta.2.1). GitHub's front page shows V1 RC1 as "Latest" because betas are marked as pre-releases.

## 📸 Screenshots

<!-- in-game screenshots go here -->
<br><br><br>

## ✨ What you get

**The trail**
- Every solid booster leaves its own trail from its own nozzle. The trails widen and merge into one column.
- The smoke is thrown out of the flame, braked by the air and keeps swirling.
- It thins out with altitude and ends at 25 km (adjustable).
- Solid motors keep smoking faintly for a short while after burnout.
- Only solid boosters smoke by default. Switch that off to get kerolox, hydrolox and methalox trails too.

**Light**
- Takes the colour of the sun and sky (Scatterer) and reacts to EVE clouds.
- Casts a shadow on the ground.
- Lit by the engine flames at night.
- Heat haze over the nozzle.

**Settings**
- In-game window (toolbar icon in flight) with a Simple and an Advanced view.
- Quality presets, temporal upscaling, and optional automatic quality to hold your frame rate.
- Experimental physical plumes with shock diamonds (off by default).

## 📦 Installation

1. Download the zip from [SpaceDock](https://spacedock.info/mod/4618) or [GitHub releases](https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases).
2. Copy its `GameData` folder into your KSP folder, so you end up with `GameData/RaymarchedPlumeTrails`.

Upgrading? Replace the old files but keep the `PluginData` folder, that's where your settings are. If you still have an old `VolumetricContrails` folder, delete it.

The mod checks GitHub for a newer release when KSP starts and asks before updating. To turn that off, set `CheckForUpdates = False` in `PluginData/update.cfg`.

## 🤝 Works well with

Only KSP 1.12.x is required. All of these are optional:

| Mod | What it adds |
|---|---|
| Waterfall + Avalanche Plumes | The smoke continues from the flame, Avalanche's particle smoke is hidden under the trail. Looks best like this (peak plume mod btw) |
| SmokeScreen | Needed by Avalanche |
| Scatterer, EVE | Sky and cloud lighting |
| ModuleManager | Needed by the mods above (not bundled) |

## 🐛 Reporting a bug

Post on [Discord](https://discord.gg/mrWnhRyV3u) with:
- your zipped `KSP.log`,
- a screenshot with the mod window open,
- the craft, quality preset and camera angle.

For a broken looking trail, press **Ctrl+Shift+T** in flight: it saves a dump of the trail and a screenshot.

## 🚀 About

KSA inspired me to make this mod. AI assisted, learning C# on it, and I made it for fun!

Icon by Kyle Kerman (Discord: chez_tasty_26158), a veeeeeery peak one.

## 📄 Licence

[![CC BY-NC-SA 4.0](https://licensebuttons.net/l/by-nc-sa/4.0/88x31.png)](http://creativecommons.org/licenses/by-nc-sa/4.0/)

[Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International](http://creativecommons.org/licenses/by-nc-sa/4.0/)
