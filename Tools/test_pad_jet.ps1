# Checks Source/PadJet.cs by compiling that one file (it has no Unity types). Run:  powershell -File Tools\test_pad_jet.ps1
$ErrorActionPreference = 'Stop'
$source = Get-Content (Join-Path $PSScriptRoot '..\Source\PadJet.cs') -Raw
Add-Type -TypeDefinition $source.Replace('internal static class PadJet', 'public static class PadJet') -Language CSharp
$P = [RaymarchedPlumeTrails.PadJet]
$script:failed = 0
function Check($ok, $what) { if (-not $ok) { $script:failed++; "FAIL: $what" } }

Check ($P::Share(0, 0, 1, 5) -eq 0) 'a flat pad has no trench'
$last = 1.01
foreach ($h in 0, 20, 60, 200, 1000) { $s = $P::Share(5, 0, 1, $h); Check ($s -ge 0 -and $s -le 1 -and $s -lt $last) "less falls into the trench from higher up ($h m: $s)"; $last = $s }
$last = 1.01
foreach ($m in 5.5, 7, 10, 30) { $s = $P::Share(5, $m, 1, 20); Check ($s -lt $last) "less falls in from beside the trench ($m m: $s)"; $last = $s }
Check ($P::Share(5, 3, 1, 5) -eq $P::Share(5, 0, 1, 5)) 'anywhere above the opening counts as above it'

foreach ($n in 1, 2, 5) {
    $r = 2.4; $v = $P::ExitSpeed(2500, $n, $r)
    $force = $n * $P::HotDensity * [math]::PI * $r * $r * $v * $v
    Check ([math]::Abs($force - 2500000 * $P::Kept) / $force -lt 1e-3) "the openings carry the momentum that is left ($n)"
}
Check ($P::ExitSpeed(0, 2, 2) -eq 0 -and $P::ExitSpeed(100, 0, 2) -eq 0 -and $P::ExitSpeed(100, 2, 0) -eq 0) 'no thrust or no opening, no jet'

$last = 1.01
foreach ($h in 0, 100, 200, 500, 1000) {
    $s = $P::Share(5, 0, 1.2, $h); $d = $P::Density($P::ExitSpeed(2500 * $s, 2, 2.4), $s, $true)
    Check ($d -le $last) "the smoke of the trench fades as the rocket climbs ($h m: $d)"; $last = $d
    if ($h -eq 100) { Check ($d -gt 0.9) "still full at 100 m ($d)" }
    if ($h -eq 500) { Check ($d -lt 0.1) "next to nothing at 500 m ($d)" }
}
Check ($P::Miss(20, 0, 30, 9) -eq 0 -and $P::Miss(30, 0, 30, 9) -eq 9 -and $P::Miss(-3, 4, 5, 5) -eq 5 -and $P::Miss(0, -7, 30, 9) -eq 7) "a long hole catches along its whole length"
# the nodes that go: while one slides away, both its neighbours still stand in their own places; few are left of a long hold
$every = 0.2; $left = 0
for ($o = 1; $o -lt 512; $o++) {
    $s = $P::Stride($o); $gone = $P::GoneAge($o, $every)
    Check ($P::Slide($o, $every, 0.59 * $gone) -eq 0 -and $P::Slide($o, $every, $gone) -eq 1) "node $o slides from 0 to 1"
    foreach ($x in 0.61, 0.99) {
        $age = $x * $gone; $older = $age + $s * $every
        Check ($P::Slide($o - $s, $every, $older) -eq 0 -and $older -lt $P::GoneAge($o - $s, $every)) "the older neighbour of node $o stands"
        Check ($age -lt $P::GoneAge($o + $s, $every) -and $P::Slide($o + $s, $every, $age - $s * $every) -eq 0) "the newer neighbour of node $o stands"
        if ($s -gt 1) { Check (($age - 0.5 * $s * $every) -ge $P::GoneAge($o + $s / 2, $every)) "nothing is left between node $o and its neighbour" }
    }
    if ((500 - $o) * $every -lt $gone -and $o -le 500) { $left++ }
}
Check ($left -lt 50) "100 s of smoke are $left nodes"
# both thin out down to nothing, the steam sooner; the fire burns only in front of the opening
foreach ($solid in $true, $false) {
    $e = $P::Evaporation($solid); $life = $P::Life($solid); $last = 1.01
    foreach ($x in 0, 0.1, 0.3, 0.6, 0.9, 1) { $d = $P::Thin($e, $x * $life, $life); Check ($d -lt $last) "the smoke of a pad only gets thinner ($x of its life: $d)"; $last = $d }
    Check ($P::Thin($e, 0, $life) -eq 1 -and $last -eq 0 -and 40 * $P::Thin($e, 0.9 * $life, $life) -lt 0.3) 'whole at first, seen through long before its nodes go, nothing when they do'
}
$last = 1.01
foreach ($r in 2.4, 3.5, 5, 7, 9) { $h = $P::Heat($P::Fire(100, 1, $true), 2.4, $r, 0); Check ($h -lt $last -or $h -eq 0) "the fire dies as the jet widens ($r m: $h)"; $last = $h }
Check ($last -eq 0 -and $P::Heat(1, 2.4, 2.4, 0) -eq 1) 'full at the opening, out before the jet is four times as wide'
Check ($P::Heat(1, 2.4, 2.4, $P::FireTime) -eq 0) 'no fire stays in smoke that stands still'
Check ($P::Fire(100, 1, $false) -lt $P::Fire(100, 1, $true) -and $P::Fire(100, 0.1, $true) -lt 0.2) 'less fire in steam, and from high up'
# one way of a site (Pathfinder's Wayfinder pad: 4500 kN, the jet 1.3 m wide where it hits, walls 3.4 m to each side)
$w = 0.0; $v = 0.0; $d = 0.0; $main = 0.0; $back = 0.0; $open = 0.0
Check ($P::WayJet(4500, 0.83, 1, 3.4, 1.3, $true, [ref]$w, [ref]$v, [ref]$d, [ref]$main) -and $main -gt 0.9 -and $w -le 3.4) "a small rocket over a wide trench: fire in it ($main, jet $w m)"
Check ($P::WayJet(4500, 0.08, 1, 3.4, 1.3, $true, [ref]$w, [ref]$v, [ref]$d, [ref]$back) -and $back -lt 0.4 * $main) "little fire where little of the exhaust goes ($back)"
Check (-not $P::WayJet(4500, 0.17, 0, 21, 1.3, $true, [ref]$w, [ref]$v, [ref]$d, [ref]$open) -and $open -eq 0) 'no fire over an open deck'
Check (-not $P::Trench(30, 25)) 'an open field is no trench from any height'
# the smoke along the ground: one cloud, not a star, and nothing of it from high up
$half = [math]::Tan([math]::PI / $P::Spokes)
Check (0.2 * (1 - $P::GroundMixing) * 1.6 -gt $half) 'the jets along the ground widen as fast as they part'
$last = 1.01
foreach ($h in 0, 20, 60, 150, 250) { $r = $P::GroundRadius(1.2, $h); $d = $P::GroundDensity($P::GroundSpeed(2500 / $P::Spokes, $r), $true); Check ($d -le $last) "less smoke along the ground from $h m ($d)"; $last = $d }
Check ($last -lt 0.05) "next to none from 250 m ($last)"
Check ($P::GroundDensity($P::GroundSpeed(0, 1), $true) -eq 0) 'all in the trench, none on the ground'
$shown = 0.0; $most = 0.0
for ($t = 0; $t -lt 300; $t++) { $next = $P::GroundEase($shown, $(if ($t -lt 150) { 1 } else { 0.1 }), 0.02); $most = [math]::Max($most, [math]::Abs($next - $shown)); if ($t -eq 149) { Check ($next -gt 0.98) 'the cloud comes in full' }; $shown = $next }
Check ($most -lt 0.03 -and $shown -lt $P::GroundTrace) "it comes and goes without a jump ($most, $shown)"
Check ($P::GroundWidth(0) -gt 0 -and $P::GroundWidth(0) -lt 0.3 -and [math]::Abs($P::GroundWidth(1) - 1) -lt 1e-5) 'the cloud grows out from under the rocket to its full width'
Check ($P::Carried(3, 10) -eq 3 -and [math]::Abs($P::Carried(500, 10) * $P::FlowPeriod - $P::FlowReach * 10) -lt 1e-3) 'the pattern is carried no further than its reach in one cycle'
$side = 0.0; $up = 0.0; $k = 0.0; $moved = 0.0; $before = $null
for ($t = 0.0; $t -lt 60; $t += 0.1) {
    $P::Sway($t, 1, [ref]$side, [ref]$up, [ref]$k)
    Check ([math]::Abs($side) -le 0.47 -and $up -ge 0 -and $up -le 0.23 -and $k -ge 0.64 -and $k -le 1.36) "sway in its limits at $t"
    if ($null -ne $before) { $step = [math]::Abs($side - $before); Check ($step -lt 0.2) "no jump of the jet at $t"; $moved += $step }
    $before = $side
}
Check ($moved -gt 2) 'the jet of a standing pad moves'
Check ($P::LeftBehind(-20, $true) -eq 1 -and $P::LeftBehind(0, $false) -eq 1 -and $P::LeftBehind(0, $true) -lt 0.2 -and $P::LeftBehind(60, $false) -lt 0.2) 'a climb keeps its whole trail, a landing burn hardly any'
if ($script:failed) { "$($script:failed) FAILED"; exit 1 } else { 'pad jet: all OK' }
