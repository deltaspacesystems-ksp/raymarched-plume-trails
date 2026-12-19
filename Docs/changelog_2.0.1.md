# Raymarched Plume Trails 2.0.1

For Kerbal Space Program 1.12.5 on Windows. A fix release for 2.0.

## Fixed

- No smoke at all on KSP Retooled: the shader file could fail to load ("Archive file was modified while it was opened"). It is now stored uncompressed.
- "Test: draw the smoke before the cloud layers" did nothing while "Draw the smoke last" was on, which it is by default.
- When a rocket hovered and tilted, a bend in the trail could snap into a straight line after two seconds.

## Changed

- Clearer messages in KSP.log: the versions and the graphics card at start, one "ready" or "NOT READY" line, and every error says what stops working and what to do.

## Install

Delete the old RaymarchedPlumeTrails folder except PluginData, then copy GameData into your KSP folder. Settings you changed yourself keep their values.
