# Raymarched Plume Trails 2.0

For Kerbal Space Program 1.12.5 on Windows.

The smoke trail is new compared to V1: every booster has its own trail, the smoke billows, grows wider with time and merges into one column.

## Smoke

- The trail keeps widening for two minutes into a broad billowing column (300 m by default) and thins out evenly over its life (7 minutes by default).
- Wind in layers, weather layers (thick in moist cold air, thin in dry air) and dusk colours that follow the sun.
- No more kink below the nozzle, gap at booster separation or streak after an engine is lit again.
- Smoother edges and better shadows.

## Flames, Waterfall and EVE

- With Waterfall the smoke starts where the flame ends and leaves as wide as the flame.
- "Hide the engines' own smoke" covers stock, SmokeScreen and Waterfall smoke, also Waterfall's orange fireball behind solid boosters (a switch keeps it).
- With EVE's raymarched clouds, clouds hide the smoke behind them. The altitude of those clouds can be set.
- The smoke is lit by the flame by day and by night. The mod puts no lights of its own into the scene.

## Engine mist (off by default)

- A thin mist behind liquid engines in thin air and in vacuum, with settings for density, brightness, width, length and altitude.

## Settings

- New settings window with tabs, a search box and an explanation of every option.
- A "Plume Trails" On / Off switch in the right-click menu of every engine (needs ModuleManager).
- Config packs can set default values. See Docs/modding.md on GitHub.

## Known problems

- EVE does not say how far away a cloud is, so which smoke a cloud covers is an estimate.
- Close to the nozzle the smoke is drawn over the Waterfall flame.

## Install

Delete the old RaymarchedPlumeTrails folder except PluginData, then copy GameData into your KSP folder. Settings you changed yourself keep their values.
