![Raymarched Plume Trails](https://raw.githubusercontent.com/deltaspacesystems-ksp/raymarched-plume-trails/main/Icons/rpt_banner.png)

I wanted rocket smoke in KSP that looks like it has some actual volume, so I made this. It's not particles. Each trail is raymarched on the GPU and lit by the sun and sky, so you get a soft bright middle and darker edges.

Windows only for now. Linux and macOS will come later.

**1.1.0 is still in beta.** I've only briefly seen a lot of the newest build in game, so expect bugs and keep a copy of the version you're using now. If something breaks, tell me on Discord.

## What it does

Every solid booster leaves its own trail, and they spread out and merge into one big column. The air slows the smoke down, wind pushes it around, it thins out as you climb (gone at 25 km by default, you can change that), and burnt out boosters keep smoking a bit for a while.

By default only solid boosters smoke. If you want your liquid engines to leave trails too, there's a switch for that, and kerolox, hydrolox and methalox each look a bit different.

The smoke takes its colour from the sun and sky, casts shadows on the ground, glows from the engine flames at night, and there's some heat haze over the nozzle.

There's a settings window in flight (toolbar icon) with a simple view and an advanced one. If your frame rate suffers, lower the quality preset or let the mod adjust it for you. The shock diamond plumes in there are experimental and off by default.

## Install

Download the zip and copy its `GameData` folder into your KSP folder. You should end up with `GameData/RaymarchedPlumeTrails`.

Updating? Replace the old files but keep the `PluginData` folder, your settings live there. If you still have an old `VolumetricContrails` folder, delete it.

The mod checks GitHub for a new version when KSP starts and asks before updating. If you don't want that, set `CheckForUpdates = False` in `PluginData/update.cfg`.

## Goes well with

You only need KSP 1.12.x. Everything else is optional.

- **Waterfall + Avalanche Plumes**: the smoke starts where the flame ends. This is how I think it looks best (peak plume mod btw). Avalanche also needs SmokeScreen.
- **Scatterer and EVE**: sky colours and clouds light the smoke.
- **ModuleManager**: needed by the mods above, not included.

## Found a bug?

Post it on [Discord](https://discord.gg/mrWnhRyV3u) with your zipped `KSP.log`, a screenshot with the mod window open, and tell me which craft, quality preset and camera angle. If a trail looks broken, press **Ctrl+Shift+T** in flight first. It saves a dump of the trail and a screenshot.

Source is on [GitHub](https://github.com/deltaspacesystems-ksp/raymarched-plume-trails).

## About

KSA inspired me to make this. It's AI assisted, I'm learning C# on it, and I made it for fun!

Icon by Kyle Kerman (Discord: chez_tasty_26158), a veeeeeery peak one.

[CC BY-NC-SA 4.0](http://creativecommons.org/licenses/by-nc-sa/4.0/)
