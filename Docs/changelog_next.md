**Settings window**
- Three icons in the title bar: minimise to the title bar, maximise / restore, close
- The advanced view is regrouped (Trail, Engine types, Engines, Sky & light, Effects, Quality, Developer); every setting has a plain explanation in the help line, a changed value is marked and has its own "reset", a setting locked by a config pack is greyed out
- One card per engine type (smoke, width, life, spread, soot); debug views and dumps moved to the Developer tab
- New: EVE's raymarched clouds cover smoke that is behind them (Sky & light); with Waterfall the smoke leaves as wide as the flame
**1.1.0 test build 2**
- Fix: side boosters leave their trail also on a rocket with a strong liquid core (they were dropped as "verniers")
- Fix: Waterfall flames no longer stay invisible when the physical plume of an engine stops being drawn
- Fix: a staged-away burnt-out booster no longer starts to smoke again
- Smoke after the transparent queue by default (both "Over the clouds" options off), brighter and whiter
- The log says what the emitter does ("[PlumeTrails] emit:" every 5 s) - please attach KSP.log to bug reports

- New: weather layers - the trail is thick and long-lived in moist, cold layers and thin in dry ones (slider "Weather layers").
- New: "Wide fan high up" opens the mist into a sunlit fan in the upper atmosphere (off by default).
- The mist no longer shows in vacuum.
- The trail is about 20% cheaper to draw when seen from far off or along its length.
- Nozzles of a cluster share one mist, and the mist is cheaper to draw.
- New: a thin mist behind liquid engines at altitude, starting where the flame ends and spreading wide, filled or hollow after the engine, its cluster, the pressure, the altitude and the air (or a wall set by hand), with ice crystals in cold air; lit by the sun, the planet below and the flame. Settings under Effects.
- New: a "Plume Trails" On / Off switch in the right-click menu of every engine, in the editor and in flight (needs ModuleManager).
- Fix: an engine switched off and on again leaves a gap in its trail instead of a streak across it, and the jet of the relit engine does not throw smoke back into the gap.
- "Hide the engines' own smoke" now covers stock, SmokeScreen and Waterfall smoke on every engine, and it no longer comes back when an engine stops or leaves no trail of ours.
- The mod no longer puts lights of its own into the scene (they lit the ground, the ocean and the rocket far too much). The light of the flames now only lights the smoke and the mist, by day and by night.
