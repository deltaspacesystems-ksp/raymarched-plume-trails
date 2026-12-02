**v1.0.0**

The first full release. The rocket trail is drawn by a new renderer, the settings window has a simple view, and everything from the 0.1.4 test builds is in.

**New volumetric trail**
- The trail is a chain of soft capsules drawn by one raymarched volume (the approach of Kitten Space Agency's trails, written from scratch): no particles, no per-puff simulation, thousands of segments at a fixed cost
- It grows out of the flame: the exhaust leaves along the nozzle, glows orange while it is hot, and curls into the track of a turning rocket
- Width grows like a real turbulent plume (fast near the nozzle, slower later) and wanders a little; the smoke lives for minutes and drifts with the planet
- Lighting: sun with self-shadowing and multiple scattering, dark edges, darker undersides (the sky light is blocked by the smoke above), the sun shining through thin smoke (silver lining), the flame lighting the smoke near the nozzle, Scatterer's sun colour
- Casts a shadow on the ground
- Temporal upscaling with motion vectors (the growth of the smoke does not smear), Catmull-Rom history and a statistical clamp: no grain
- The engines' own particle smoke (the dotted stock thread between the flame and the trail) is hidden while the trail is on; flames, sparks and sound stay
- The pre-1.0 puff renderer is still there as "Legacy trail" (off by default)

**Launch pad** (from the 0.1.4 test builds)
- GPU pad cloud: the exhaust flows over the pad, the trench and the deflector and rolls out as a cloud; Kerbal Konstructs pads work
- Ignition shock wave with a ring of condensation (no longer limited to the simulation box), water deluge that turns into steam, the flame turned by the deflector

**Explosions** (from the 0.1.4 test builds)
- Volumetric explosions replace the stock ones: a simulated fireball and cloud sized by the energy of the fuel, a shock front that bends the light, the bang arriving at the speed of sound, burning fragments, dust lifted by the wave, blasts in a vacuum

**Engines**
- Physical plumes (opt-in): shock diamonds, core and afterburning from the engine's own numbers
- Heat haze over the nozzle, real scene lights from the flames

**Settings**
- New simple view: the switches a player wants, each with one line saying what it does; every slider is under "Advanced" (now with its own "Trail" tab; the old renderer's tabs are marked Legacy)
- Default Unity look, no theme
- Settings are saved when the window closes, and only the values you changed are written, so new defaults in later versions reach you. Settings files from before 1.0 are set aside as `PluginData/tuning-pre1.cfg` and the 1.0 defaults are used

**Fixes**
- Holes and cuts at the joints of the trail
- The trail no longer starts as a ball hanging under the flame
