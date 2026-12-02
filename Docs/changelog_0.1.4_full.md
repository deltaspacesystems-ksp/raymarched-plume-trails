**v0.1.4** (unreleased on SpaceDock)

**Launch pad**
- New (experimental): GPU pad cloud. A fluid solver on the GPU simulates the exhaust over the launch pad - the jet leaves the nozzle, is stopped by the pad, the launch mount and the trench walls (found with rays and with a top-down render of the scenery, so Kerbal Konstructs pads work), flows along the trench and rolls up into billows. Fire, steam and soot are one medium; the flame lights the cloud. Replaces the old billows-on-rails pad cloud while it runs and falls back to it when compute shaders are not available. Settings: Effects -> Pad fluid (GPU)
- Water-deluge steam and a glowing deflected flame on pads (toggle in the UI, "always water" option)
- Wall-jet physics for the flow along the ground (speed falls with distance, the layer thickens, it climbs walls only as fast as it entrains air)
- The smoke starts where the exhaust meets the surface, not 100 m below the pad

**Pad physics (new, each with a switch in Effects -> Pad fluid / Physical plumes)**
- Ignition shock wave: the pressure wave of the start (and of a booster lighting) runs out at the speed of sound; it pushes and tears the smoke and condenses a ragged ring of vapour on its front
- Water physics: the deluge water is liquid spray that evaporates in the hot gas, cooling it, and condenses into steam
- Flame turned by the pad: the physical plume is deflected by the surface it hits (a tilted deflector turns it like a mirror, a head-on surface makes a radial wall jet along the plate); the surface is the pre-rendered pad (trench floor, deflector)
- The pad's height map is taken from the rendered scenery, not from colliders: a Kerbal Konstructs trench has no collider of its own (the terrain collider lies over it as a flat lid)
- Debug view for the pad cloud: shows what the solver sees of the pad (green rays and render agree, yellow collider higher than the drawn surface, red / blue only one of them)
- Test switch "Over the clouds": composite the smoke before the transparent queue so that cloud layers are drawn over it

**Plumes**
- New (experimental, OFF by default): physical plumes. The free jet of every nozzle is computed from the engine's own numbers - nozzle size and exit pressure from the Isp curve (vacuum vs sea level), ambient pressure, atmosphere (temperature, gas, oxygen) and throttle: shock diamonds that stretch with altitude, Mach disk, turbulent tail, afterburning, the angle at the nozzle lip from the Prandtl-Meyer expansion, flow separation in over-expanded nozzles, aerospike altitude compensation. Colours come from the emission spectrum of the exhaust (soot / alumina black body, CH and C2 bands, hydrogen continuum and sodium). Switch on in Effects -> Physical plumes; it then replaces Waterfall's flame (given back when switched off)
- Rendered through the same reduced-resolution temporal pipeline as the smoke (follows the quality preset)

**Smoke**
- Fix: twitching of the trail. Old parcels used to be stepped every 2nd-8th tick and jumped; they now drift smoothly every tick and their drawn size is eased
- Plumes for liquid engines too (LF, CH4, H2): water-vapour look, smaller and thinner than SRB smoke
- Fix: half of the old trail no longer vanishes when boosters ignite (shared spine budget); spine capacity 200 -> 320 points
- Edge wisps/swirls, rim light, Powder up to 3, fine-detail octave
- Real physics mode: exit diameter from thrust, hot-jet entrainment (experimental)
- Cast shadow of the smoke on the terrain no longer smaller than the smoke

**Effects**
- Volumetric explosions replace the stock ones (fireball, smoke, shock lobes); the stock explosion effects are switched off
- Engine lights: real point lights per engine group, colour by propellant
- Heat haze over the nozzle: capped in size, no rectangle

**UI**
- Redesigned settings window: tabs, search, section shortcuts, resizable, default Unity look
- Per-engine configuration in `RPT_ENGINE` (plume kind, nozzle type bell / conical / aerospike, exit angle, expansion ratio, chamber pressure, exit diameter)

**Compatibility**
- GroundBlastFx: when it is installed the settings window and the log tell the player that both mods draw pad steam and which of its switches to use. Nothing of the other mod is changed

**Known limits**
- Windows / DirectX 11 only (Linux and macOS shaders are not built yet)
- The GPU pad cloud and the physical plumes are new: when something looks wrong, the log lines containing "PadFluid" and "plume" say what they saw
- Surface mode (rays / height map): the puffs of the pad smoke and the root of the trail collide with the pre-rendered pad surface (trench, deflector, walls - they have no colliders), walked in 30 cm steps with a smoothed normal, so the flow follows the geometry; the ignition wave pushes the puffs (shielded by the structure). Works with the GPU cloud off. Switch: Effects > Pad fluid > "Surface mode".
- The GPU pad cloud is OFF by default (experimental, opt-in in Effects > Pad fluid); the surface mode (smoke follows the pad surface) is on. Config version 15 resets "PadFluid" and "PhysJetMomentum" in older config files.
- Trail parcels start at rest in the air in flight (the exhaust momentum is only kept near the pad): a tilted thrust no longer leans the trail. A new chain starts when the emission point jumps (a separated booster no longer drags a straight line behind the rocket).
- The altitude bloom ("jellyfish") is OFF by default (Effects > Altitude bloom); config version 16 resets it in older config files.
- Wall jet along the pad keeps its sideways momentum while it entrains air (new slider "Wall jet momentum kept", Physics tab), so the pad smoke reaches the ends of the trench instead of stalling at the impact point.
- Pad smoke: the wall jet now starts from its speed AFTER the turn (it was taken from the speed before it, so a vertical jet counted as 5 m/s and the decay cap held the whole flow at 5 m/s).
- A trail whose emission point jumps by more than 1 km at once (revert, quickload, teleport) is cleared instead of left hanging in the air.
- Explosions: the replaced stock prefabs are checked twice a second; if one is gone the stock ones are put back (an exception every frame from the game's FXMonger was seen).
- Explosions: a MUSHROOM CLOUD for big tank blasts (about 6 t of propellant and more): the fireball rises as a thermal and rolls up into a vortex ring (the cap, its blobs turn round the tube) on a stem that is narrow in the middle and flared at the foot, with a skirt that curls in under the cap. Switch: Effects > Explosions.
- Explosions: the fuel decides the look. The resources of the part that dies (liquid hydrogen, methane, kerosene / liquid fuel, solid fuel, hypergolics; also the RealFuels names) set the colour of the smoke (hydrogen and methane: white water-vapour cloud; kerosene and solid: dark soot), how much fire there is and how long it burns (hydrogen x1.6, methane x1.35), and the tint of the flame. Test buttons in the Explosions tab (kerosene / methane / hydrogen, 50 t and 5 t).
- Pad flow (surface mode): a wall jet clings to the surface (no rebound out of the trench, the speed away from the surface is damped each tick), a head-on jet spreads radially in every direction, and the climb limit is lifted while the flow runs up a wall.
- Engine light on the smoke: the flame is a LINE of light (from the nozzle to the end of the flame, or to where the jet meets the pad), the side of a billow that faces the flame is lit and the far side is not, and a hot flame close by is yellower / whiter (the colour follows the brightness). Scene lights: a second white-orange light where the jet meets the pad (lights the trench walls, the mount, the lower stage from below), a flash at ignition and a richer flicker (three octaves).
