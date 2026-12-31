# Raymarched Plume Trails 3.0.0 Beta 2 - New Year Edition

For Kerbal Space Program 1.12.5 on Windows.

**This is a pre-release.** It was tested only partly in the game. If you want the stable version, take 2.0.1.

## Reentry (off by default)

Switch it on in the "Cool things" tab.

- The air round the vessel is now simulated over its real surface (Direct3D 11): the glow takes the shape of the craft, swirls behind it, and other vessels within 2 km glow too.
- The dark gaps in the glow are filled.
- While it is on, Firefly and Billow do not draw their reentry glow.
- The glow lasts down to lower speeds.

## Trail

- Every engine leaves a trail by default, not only solid boosters. "Which engines smoke" sets it back.
- Smoke that has just left the flame still glows and cools into smoke.
- Smoke lies on the sea instead of under it, and the smoke next to the engine stays when the engine stops.
- Waterfall flames are drawn in front of the smoke.
- The trail of RPT takes the place of the trail of Billow while it is on.

## Known problems

- Over a bright day side the reentry glow can turn almost white and lose its shape.
- The reentry simulation costs frame time.
- The trail costs frame time when it fills the screen. Lower the preset in the "Quality" tab if the game gets slow.

## Install

Delete the old RaymarchedPlumeTrails folder except PluginData, then copy GameData into your KSP folder. Settings you changed yourself keep their values. Please attach KSP.log to bug reports.
