# Raymarched Plume Trails 1.1.0 Beta 3

**Still a beta.** Much of this build has been seen in the game only briefly, and none of it on an unmodified KSP. Expect bugs, and keep a copy of the version you use now.

Test release for Kerbal Space Program 1.12.5 on Windows.

## Settings window

- The Advanced view is rebuilt: tabs for Trail, Engine types, Engines, Sky & light, Effects, Quality and Developer, a search box, and a plain explanation of every setting in the help line.
- A changed value is marked in yellow and has its own reset button; a setting locked by a config pack is greyed out.
- Three icons in the title bar: minimise to the title bar, maximise / restore, close.
- One card per engine type (smoke, width, life, spread, soot). Debug views moved to the Developer tab.

## Smoke

- Smoother edges: the smoke is blended with its neighbours by depth instead of copying the nearest texel, and the temporal history is used on edges too (the stairs seen on Low).
- Trail shadow maps follow the quality preset (Low 384 ... Ultra 1024 texels); they were fixed at 256, with 12 m texels far from the camera.
- Smoke types: soot per engine type (only kerolox is sooty by default), plus life and spread per type.
- Wind in layers (new Wind slider) and dusk colours that follow the height of the sun.
- Smoke carried away by the wind thins out and loosens instead of staying a chain of puffs.
- Fix: the nozzle is followed correctly in a fast turn.
- Close to the smoke the buffer is rendered smaller on every preset (also High and Ultra), which removes most of the slowdown when the smoke fills the screen.

## EVE and Waterfall

- With EVE's raymarched clouds, smoke that is behind a cloud is covered by it (Sky & light, "Clouds hide smoke behind them"; 0 = off).
- With Waterfall, the smoke starts where the flame ends, on the axis of the nozzle, and leaves as wide as the flame (setting "Smoke starts as wide as").

## Config packs

- `RPT_SETTINGS` nodes set default values for a pack (`lock = Field` keeps a value from the player); `RPT_ENGINE` nodes now merge, select by `engineID` or kind, and warn about typos. See `Docs/modding.md`.

## Known problems

- With EVE's raymarched clouds, a faint horizontal band or half-moon can cut through smoke that is close to the camera, where a cloud lies behind it on the horizon. Set "Clouds hide smoke behind them" to 0 in Advanced > Sky & light if it bothers you; it will be fixed.
- Thin straight white lines next to the flame of some rockets are not drawn by this mod (probably another one).

## Install

Extract GameData into the KSP installation. When upgrading, replace the old mod files and keep your PluginData folder to retain your settings. Settings you changed yourself keep your values; reset them to get the new look.
