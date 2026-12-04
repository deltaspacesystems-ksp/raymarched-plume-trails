# Raymarched Plume Trails 1.1.0 Beta 2

**This beta has not been heavily tested.** Many of the changes below have only been compiled, not checked in game. Expect bugs, and keep a copy of the version you use now.

Test release for Kerbal Space Program 1.12.5 on Windows.

## Trail

- The smoke leaves the nozzle as a jet: it is thrown out, braked by the air and keeps swirling.
- Reworked handover between the per-nozzle strands and the merged column. Nozzles pointing more than 20 degrees apart do not merge.
- Faster nozzle tracking during manoeuvres, with extra detail in tight turns.
- Optional liquid engine trails with separate looks for kerolox, hydrolox and methalox (switch off "solid boosters only").
- Solid motors leave a faint tail-off smoke after burnout.
- With Waterfall or Avalanche Plumes the flame turns into smoke more gradually.

## Lighting and rendering

- Shadow maps for the shadow of the smoke on the ground and on itself.
- At night the smoke is lit by the engine flame lights.
- Reworked ray marching against layers, dotted thin trails and balls crawling along the strands.
- Longer march steps far from the camera, a tighter volume box and fewer wasted samples.

## Fixes

- No trail at all while boosters were attached.
- Smoke turning black in the shadow of EVE clouds.
- Trail turning pink or deep orange in daylight.
- Physical plumes (off by default): dark fringe, black cone at altitude and crawling balls.

## Debugging

- Ctrl+Shift+T writes a dump of the trail geometry with a screenshot. Please attach it to bug reports.

## Install

Extract GameData into the KSP installation. When upgrading, replace the old mod files and keep your PluginData folder to retain your settings.

Please include the craft, quality preset and camera angle in reports.
