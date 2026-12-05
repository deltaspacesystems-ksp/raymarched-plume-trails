# Raymarched Plume Trails 1.1.0 Beta 2.1

**Still a beta.** This build has had little testing, and none on an unmodified KSP. Expect bugs, and keep a copy of the version you use now.

Test release for Kerbal Space Program 1.12.5 on Windows.

## Trail and lighting

- Crisper, cauliflower-like billows with a second, smaller scale of lobes.
- New daylight lighting: sunlit smoke no longer clips to flat white, shadows are deeper and bluer.
- Two new sliders in the Advanced view: exposure by day and shadow lift.
- The finer detail costs a little more GPU time.

## Engine light

- With "solid boosters only", liquid engines no longer light the surroundings.
- Much weaker light on the ground and the rocket; the smoke next to the nozzle keeps its own, stronger glow.

## Settings window

- The Simple view is rewritten with plainer names and a short explanation for each switch.

## Fixes

- Direct3D 12: the smoke had no noise at all (a smooth cone). The AssetBundle now covers Direct3D 11 and 12.

## Install

Extract GameData into the KSP installation. When upgrading, replace the old mod files and keep your PluginData folder to retain your settings. Settings you changed yourself keep your values; reset them to get the new look.

Please include the craft, quality preset and camera angle in reports.
