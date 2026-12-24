# Checks Source/CryoLaw.cs by compiling it with TrailJet.cs (no Unity types in either). Run:  powershell -File Tools\test_cryo.ps1
$ErrorActionPreference = 'Stop'
$law = (Get-Content (Join-Path $PSScriptRoot '..\Source\CryoLaw.cs') -Raw).Replace('internal static class CryoLaw', 'public static class CryoLaw')
$jet = (Get-Content (Join-Path $PSScriptRoot '..\Source\TrailJet.cs') -Raw).Replace('internal struct TrailJet', 'public struct TrailJet').Replace('using System;', '')
Add-Type -TypeDefinition ($law + "`n" + $jet) -Language CSharp
$L = [RaymarchedPlumeTrails.CryoLaw]
$script:failed = 0
function Check($ok, $what) { if (-not $ok) { $script:failed++; "FAIL: $what" } }
function Run($f, $seconds, $fill, $moist = 1, $firing = $false, $q = 0, $hot = 0, $dt = 0.1) { for ($t = 0; $t -lt $seconds; $t += $dt) { $f = $L::Step($f, $fill, $moist, $firing, $q, $hot, $dt) }; $f }
$bare = New-Object RaymarchedPlumeTrails.CryoLaw+Frost

$half = Run $bare 60 0.5; $full = Run $half 60 1
Check ([math]::Abs($half.line - 0.5) -lt 0.01) "the rime stands as high as the propellant ($($half.line))"
Check ($full.line -gt 0.99 -and $full.thick -gt 0.9) "a full tank is white from end to end ($($full.line), $($full.thick))"
Check ((Run $bare 300 1 0).thick -eq 0) 'no rime without moist air'
Check ($L::Moist(0, $true) -eq 0 -and $L::Moist(1, $false) -lt 0.2) 'dry air has little to give'
$lit = Run $full 5 1 1 $true
Check ([math]::Abs($lit.thick - $L::Shaken) -lt 0.03) "half of it falls off when the engines light ($($lit.thick))"
$plates = 4 * $L::Plates($full.thick - $lit.thick); Check ($plates -gt 400 -and $plates -lt 2000) "a Starship drops $plates plates (IceFall holds 2000)"
$maxq = Run $lit 60 0.6 1 $true 30
Check ($maxq.thick -lt 0.2 -and $maxq.line -gt 0.6) "the wind tears the rest off ($($maxq.thick))"
Check ((Run $full 60 1 0 $false 0 800).thick -lt 0.01) 'nothing is left after a reentry'
Check ((Run $full 600 0).thick -lt 0.01) 'an empty tank thaws'
$warp = $L::Step($bare, 1, 1, $false, 0, 0, 600)
Check ($warp.thick -le 1 -and $warp.line -le 1 -and $warp.thick -gt 0.99) 'one long step (time warp) ends at the same place'

foreach ($name in 'Vent', 'Wisp', 'Column', 'Pool') {
    $v = $L::$name(4.5); $last = 1e9; $way = -1; $wide = 0
    Check ($v.DepthAt(0) -eq 0) "$name does not pop up"
    Check ($v.Tail(0.01) -eq 0 -and $v.Tail(2 * $v.every) -eq 0) "$name leaves nothing behind the place it comes out of, and reaches it until the next puff"
    Check ([math]::Abs($v.Tail(2 * $v.every + 2) - 2) -lt 1e-4) "$name ends where the next puff but one starts"
    foreach ($age in 1, 2, 5, 8, 13, 23) {
        $d = $v.DepthAt($age); Check ($d -le $last -and $d -ge 0) "$name dries up ($age s: $d)"; $last = $d
        Check ($v.Way($age) -ge $way -and $v.RadiusAt($age) -gt $wide) "$name runs on and widens"; $way = $v.Way($age); $wide = $v.RadiusAt($age)
    }
    Check ($v.DepthAt($v.life) -eq 0) "$name is gone at the end of its life"
}
# all that a full Starship gives off at once fits into the 512 puffs of ColdVapour (booster and ship, two tanks and four vents each)
$count = 0; foreach ($x in @('Vent', 8), @('Wisp', 4), @('Column', 1), @('Pool', $L::Pools)) { $v = $L::($x[0])(4.5); $count += $x[1] * [math]::Ceiling($v.life / $v.every) }
Check ($count -le 480) "a Starship needs $count puffs"
foreach ($n in 1, 8, 20, 60) {      # single tanks on top of each other and side by side: a vent and a wisp each
    $c = $L::Crowd($n); $sum = 0; foreach ($x in 'Vent', 'Wisp') { $v = $L::Rarer($L::$x(1.25), $c); $sum += $n * [math]::Ceiling($v.life / $v.every) }
    Check ($sum -le 470) "$n tanks need $sum puffs"
}
Check ($L::Crowd(8) -eq 1) 'a Starship vents as finely as ever'
$open = 0; for ($t = 0; $t -lt 600; $t += 0.5) { $o = $L::Open($t, 1); Check ($o -ge 0 -and $o -le 1) 'a vent is between shut and open'; $open += $o / 1200 }
Check ($open -gt 0.4 -and $open -lt 0.95) "a vent is open for most of the time, not always ($open)"
if ($failed) { "$failed checks failed"; exit 1 }
"cryo OK: rime after 120 s $([math]::Round($full.thick, 2)), a Starship gives off $count puffs"
