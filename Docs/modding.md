# Configuring Raymarched Plume Trails from config files

Modpack authors and engine-mod authors can change what the smoke does without touching the DLL, with plain config nodes.
They are ordinary KSP config nodes: put them in any `.cfg` under `GameData`. [ModuleManager](https://github.com/sarbian/ModuleManager) patches them like
any other node, and nothing here needs ModuleManager.

| Node | Changes |
|------|---------|
| `RPT_SETTINGS` | the mod's settings (the same values as the settings window): defaults for the whole install |
| `RPT_ENGINE` | how one engine, or every engine of one kind, is drawn |

Mistakes are reported, not ignored: an unknown key, a value that is not a number, or a node that selects nothing writes a warning to `KSP.log`
(search for `[PlumeTrails] RPT_`).

## `RPT_SETTINGS`: the defaults of the install

```
RPT_SETTINGS
{
    NewTrailWind = 0            // any setting, by its name: see the table below
    TrailOnlySolid = False
    lock = NewTrailWind         // optional, may be repeated: the player cannot change this one
}
```

Where a value comes from, the last one winning:

1. the value built into the mod,
2. `RPT_SETTINGS` nodes (several nodes are fine; a later one wins over an earlier one),
3. the player's own choices (`PluginData/tuning.cfg`, written by the settings window),

except that a setting named by `lock` keeps the value the pack gave it, whatever the player's file or the window says.

The values from `RPT_SETTINGS` are the *defaults*: "Reset to defaults" in the window returns to them, and the window counts as "changed" only what differs from them.

Settings are the public `float`, `int` and `bool` fields of `SmokeTuning`; `True` / `False` for the booleans. The ones a pack is most likely to want:

| Setting | Meaning |
|---------|---------|
| `ModEnabled` | the master switch: `False` = the mod loads nothing and draws nothing |
| `RealFlame` | the raymarched flame in place of the Waterfall flame: 0 off (default), 1 the engines with a `bellRadius` (see `RPT_ENGINE`), 2 every kerosene engine |
| `RealFlameBrightness`, `RealFlameLength` | how bright and how long that flame is (1 = as made) |
| `TrailOnlySolid` | `True`: only solid boosters leave a trail; `False`: every engine does, by its kind |
| `NewTrailLife` | how long the smoke stays (s) |
| `NewTrailMaxRadius` | how wide it grows (m) |
| `NewTrailWind` | the winds at different heights that bend old smoke (m/s, 0 = off) |
| `QualityPreset` | 0 Low, 1 Medium, 2 High, 3 Ultra |
| `AutoQuality` | lower the quality automatically when the game slows down |
| `TrailDens<Kind>` | how much smoke a kind leaves, relative to a solid motor (0 = no trail) |
| `TrailSize<Kind>` | how large the trail of a kind starts |
| `TrailSpread<Kind>` | how wide it grows, relative to a solid motor |
| `TrailLife<Kind>` | how long it stays, relative to a solid motor |
| `PadSmoke` | smoke and steam out of the flame trench of a launch pad, or over the ground where it has none; `False` leaves the pad its own smoke |
| `GroundDust` | dust off the bare ground of a planet, in the colour of the terrain mesh, or white spray off the sea: under engines (launch sites and buildings get `PadSmoke` instead), behind wheels, under a touchdown, a splash. While it and `HideStockSmoke` are on, the same dust of KerbalFX (ImpactPuffs, RoverDust) is not drawn |
| `CryoFrost`, `CryoVapour` | rime on the tanks that carry `ModuleRPTCryo`, and the white vapour round them on the ground |
| `ReentryPlasma`, `ReentryBrightness` | the glowing air of a reentry: bow shock and swirling wake (with Firefly installed the wake alone), and how bright it is. The colours come from Firefly's configs, with or without Firefly: `ATMOFX_BODY` of the planet (`trail_primary`, `trail_secondary`, `trail_tertiary`, `trail_streak`, `shockwave`; `strength_multiplier`, `length_multiplier`, `opacity_multiplier`), `trail_streak` of `ATMOFX_PART` for a heat shield |
| `EveCloudOcclusion` | EVE's raymarched clouds cover the smoke that is behind them (0 = the smoke is always laid over the clouds) |
| `WaterfallHandoffWidth` | with Waterfall, the smoke leaves at least this share of the flame's width wide (0 = the nozzle's size) |
| `TrailSoot<Kind>` | how dark it is where it leaves the engine (0 white .. 1 black) |
| `TrailSootTime`, `TrailSootDarkness` | how fast the soot thins out (s), and how dark full soot is |

`<Kind>` is `Solid`, `Kerolox`, `Hydrolox`, `Methalox`, `Hypergolic` or `Nuclear`.

### Launch pads

The trench is read from the pad itself: the emitters of the stock pads, or the module `PadSmoke` of a Kerbal Konstructs static (`smokeReceiverName` = the hole in
the deck, `smokeEmittersNames` = the emitters, one direction for every opening). A receiver that lies on the floor of a trench open to the sky, with a collider over it level
with the deck, gets smoke along the whole trench (LC-39A of Katniss's Cape Canaveral).

Any other pad needs no setup: the smoke finds its own way along the **colliders** of the site. It runs through trenches and under decks, turns at walls, climbs up
at a blind end or a flame wall, and spreads evenly where nothing is in its way. So give a trench hollow colliders, not one box over the whole pad; posts and railings
do not matter. Tested on the models of Pathfinder Ground Systems and
Starship Launch Expansion.
`KSP.log` names what was found (search for `[PlumeTrails] flame trench`).

## `ModuleRPTCryo`: rime and cold vapour on a tank

`Patches/cryo.cfg` gives this module to the tanks of the Starship Expansion Project and to the storage tank of Starship Launch Expansion. Any other tank can have it:

```
@PART[myTank]:NEEDS[RaymarchedPlumeTrails]
{
    MODULE
    {
        name = ModuleRPTCryo
        tanks = Oxidizer|LqdOxygen 0 0.6; LqdHydrogen 0.6 1   // resource, bottom, top; up to 4 tanks; a|b = whichever it holds. 0 = attach node "bottom", 1 = attach node "top"
        vents = VentTransform                        // optional: transforms the vapour leaves by (forward = outwards); of more than four, the four farthest apart; without it one at the top of every tank
        bare = heatshield|tiles                      // optional: regular expression, meshes (or their parents) that get no rime
        radius = 0                                   // optional: of the tank (m); 0 = measured
        rime = true                                  // optional: false = only the vapour, no ice
    }
}
```

The rime reaches as high as each resource stands in its tank, grows on the ground in moist air, half of it falls off in plates when the engines light, and the rest goes in
flight. The vapour shows while the rocket stands on the ground with its engines off; once the tanks are more than half full a cloud also pools
under the engines that stand below them.
KerbalFrost draws its own ice on every cold tank: list your parts in its `excludedParts`, as `cryo.cfg` does, or give them the vapour alone (`rime = false`).

## `RPT_ENGINE`: one engine, or a kind of engines

Every engine is classified automatically from its propellants (solid, kerolox, hydrolox, methalox, hypergolic, nuclear, or none for jets and ion engines).
A node adjusts that.

```
RPT_ENGINE
{
    // WHICH ENGINES: one of the first two
    part = restock-engine-torch      // a part name; may be repeated
    engineID = Default               //   optional: only this ModuleEngines of the part (multi-mode engines)
    forKind = hydrolox               // or EVERY engine the automatic classification calls hydrolox

    // WHAT TO CHANGE: only the keys that are present
    plume = kerolox                  // solid | kerolox | hydrolox | methalox | hypergolic | nuclear | none   (not with forKind)
    sizeScale = 1.2                  // x plume size
    densityScale = 1.3               // x plume density
    trailScale = 0                   // x the density of its trail; 0 = no trail (the plume and the flame light stay)
    visibility = 1                   // extra x on the kind's visibility
    waterFrac = 0.28                 // H2O mass fraction of the exhaust (0..1)
    dilution = 45                    // how far the plume is diluted by air and still seen
    chamberPressure = 20             // MPa
    expansionRatio = 69              // nozzle exit area / throat area
    exitDiameter = 2.4               // m
    nozzle = bell                    // bell | conical | aerospike
    exitAngle = 12                   // nozzle exit half-angle, degrees
    bellRadius = 0.6                 // m, radius of the bell in the model before scaling: the engine burns with a real flame; 0 = never
}
```

Nodes that select the same engine are **merged**, not replaced. A key present in several of them takes the value of the most specific one:
`forKind`, then `part`, then `part` + `engineID`. Between nodes of the same specificity the one loaded last wins.

`plume = none` turns the engine off completely (no plume, no trail, no flame light). `trailScale = 0` removes only its trail.

## Examples

Plain config, no ModuleManager:

```
// no wind, and leave trails behind liquid engines too
RPT_SETTINGS
{
    NewTrailWind = 0
    TrailOnlySolid = False
}

// no smoke at all from this engine
RPT_ENGINE
{
    part = myEngineMod_ion_drive
    plume = none
}
```

With ModuleManager:

```
// thinner trails for every hydrogen engine (a node that already sets trailScale for them is changed, the others are left alone)
@RPT_ENGINE[*]:HAS[#forKind[hydrolox],#trailScale[*]]:AFTER[RaymarchedPlumeTrails]
{
    @trailScale = 0.6
}

// a pack that gives every engine a trail, and keeps it that way, only where the mod is installed
RPT_SETTINGS:NEEDS[RaymarchedPlumeTrails]
{
    TrailOnlySolid = False
    lock = TrailOnlySolid
}
```

Our own `Engines/engines.cfg` is a plain config too; patch it by name or add a node of your own after it (`:AFTER[RaymarchedPlumeTrails]`).
