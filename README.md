<p align="center">
  <img src="site/assets/banner.jpg" width="100%" alt="Raymarched Plume Trails · Volumetric rocket smoke, from ignition to burnout">
</p>

<h1 align="center"><img src="Icons/logo.png" height="32" alt=""> Raymarched Plume Trails</h1>

<p align="center">
  Sunlit smoke columns, wind-driven trails and glowing exhaust for <strong>Kerbal Space Program</strong>.
</p>

<p align="center">
  <a href="#credits-and-licence"><img src="site/assets/badges.png" width="667" alt="Release 2.0.1 · KSP 1.12.5 · Windows · Source under GPL v3 · Created 18 June 2026"></a>
</p>

<p align="center">
  <a href="https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases/latest"><strong>Download</strong></a> &nbsp;·&nbsp;
  <a href="https://spacedock.info/mod/4618">SpaceDock</a> &nbsp;·&nbsp;
  <a href="https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/issues">Issues</a> &nbsp;·&nbsp;
  <a href="https://discord.gg/mrWnhRyV3u">Discord</a>
  <br><br>
  <a href="#installation">Installation</a> &nbsp;·&nbsp;
  <a href="#tune-the-flight">Settings</a> &nbsp;·&nbsp;
  <a href="#optional-companions">Compatibility</a> &nbsp;·&nbsp;
  <a href="Docs/modding.md">Modding guide</a> &nbsp;·&nbsp;
  <a href="Docs/changelog_2.0.1.md">Changelog</a>
</p>

## In development

The new **Pad Smoke** model lets exhaust spread and rise in overlapping clouds as it leaves the launch pad. Smoke drawing order once again follows the cloud settings. These changes are still being tested and are separate from the 2.0.1 download.

## What's new in 2.0.1

- **Smoke rendering** · The shader bundle now ships uncompressed to address a loading error on KSP Retooled.
- **Cloud layers** · The option to draw smoke before the clouds now takes priority over “Draw the smoke last”.
- **Hovering** · A bend in the trail stays curved as the rocket tilts.

## From ignition to burnout

RPT draws smoke as a three-dimensional volume on the GPU. Sunlight, skylight and engine glow give each billow a bright face and a shaded interior.

| Flight phase | What changes |
| --- | --- |
| **Ignition** | Each solid booster starts a trail at its own nozzle. Engine light illuminates the smoke at night. |
| **Ascent** | The exhaust slows in the air. Trails widen, merge and cast a shadow on the ground. Smoke thins with altitude and stops forming at 25 km by default. |
| **Burnout** | Spent boosters give off a faint wisp. The column they leave behind keeps spreading and drifting through layers of wind. |

## Installation

1. Download the mod ZIP from [GitHub Releases](https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/releases/latest) or [SpaceDock](https://spacedock.info/mod/4618).
2. Merge its `GameData` folder into your KSP directory. Check that you have `GameData/RaymarchedPlumeTrails` directly under the game folder.
3. Launch a craft with solid boosters. Open the **RPT toolbar icon** in flight to adjust the effect.

**Upgrading?** Keep `GameData/RaymarchedPlumeTrails/PluginData` for your settings. Remove the other files from the old installation before copying the new ones. Remove the legacy `VolumetricContrails` folder if present.

The mod checks GitHub at startup and asks before updating. To disable the check, set `CheckForUpdates = False` in `PluginData/update.cfg`.

## Tune the flight

- **Smoke sources** · Solid boosters produce trails by default. Turn off the solid-only filter for kerolox, hydrolox and methalox.
- **Rendering** · Choose a preset in Simple view. Advanced view gives you temporal upscaling, automatic quality and controls for the altitude cutoff.
- **Flames** · Physical Plumes adds experimental shock diamonds. Real Flames renders glowing soot across a whole engine cluster. Both are off by default.
- **Lighting** · Try a launch at dusk to see the changing sky colour and the heat haze above the nozzle.

### Optional companions

RPT runs on Windows with KSP 1.12.x alone. The following integrations are optional.

| Mod | Integration |
| --- | --- |
| Waterfall + Avalanche Plumes | Continue a flame into smoke. RPT hides Avalanche's particle smoke where its trail takes over. |
| SmokeScreen | Required by Avalanche Plumes. |
| Scatterer + EVE | Match atmospheric lighting and integrate with cloud layers. |
| ModuleManager | Used by companion mods. Install separately when required. |

## Help and development

For a broken trail, press **Ctrl+Shift+T** in flight to save a trail dump and screenshot. Include your zipped `KSP.log`, craft, camera angle, quality preset and a screenshot with the settings window open in [a GitHub issue](https://github.com/deltaspacesystems-ksp/raymarched-plume-trails/issues) or on [Discord](https://discord.gg/mrWnhRyV3u).

[Modding guide](Docs/modding.md) · [2.0 overhaul](Docs/changelog_2.0.0.md) · [2.0.1 fixes](Docs/changelog_2.0.1.md) · [Generate the artwork](Tools/page_art.py)

## Credits and licence

Mod icon by Kyle Kerman (Discord `chez_tasty_26158`). The nebula banner is generated locally with Python.

The project source code and shaders are licensed under the [GNU General Public License, version 3 only](LICENSE) (`GPL-3.0-only`). See [licensing notes](NOTICE.md) for the mod icon and earlier releases.
