# Checks Source/DustLaw.cs by compiling it with the laws it uses (no Unity types in any). Run:  powershell -File Tools\test_dust.ps1
$ErrorActionPreference = 'Stop'
$code = "using System; using System.Collections.Generic;`n"
foreach ($n in 'DustLaw', 'CryoLaw', 'PadJet', 'TrailJet') {
    $code += (Get-Content (Join-Path $PSScriptRoot "..\Source\$n.cs") -Raw) -replace '(?m)^using .*;\s*$', '' -replace "internal static class $n", "public static class $n" -replace "internal struct $n", "public struct $n"
}
Add-Type -TypeDefinition $code -Language CSharp
$L = [RaymarchedPlumeTrails.DustLaw]
$script:failed = 0
function Check($ok, $what) { if (-not $ok) { $script:failed++; "FAIL: $what" } }
function Raised($thrust, $nozzle, $height, $air) { $L::Raised($L::Pressure($thrust, $L::JetRadius($nozzle, $height, $air)), $air) }

# Apollo 11: the descent engine gave some 12 kN near the ground, the crew saw the first dust between 20 and 30 m
Check ((Raised 12 0.75 40 0) -eq 0) 'nothing moves on the Moon at 40 m'
Check ((Raised 12 0.75 20 0) -gt 0.1) "dust on the Moon at 20 m ($(Raised 12 0.75 20 0))"
Check ((Raised 12 0.75 3 0) -eq 1) 'all of it just above the ground'
Check ((Raised 200 0.6 100 1) -eq 0 -and (Raised 200 0.6 10 1) -gt 0.5) 'a 200 kN engine on Kerbin: none at 100 m, a lot at 10 m'
Check ((Raised 1 0.1 5 1) -eq 0) 'a small thruster raises nothing in thick air'
$last = 2; foreach ($h in 0, 5, 10, 20, 40, 80) { $r = Raised 200 0.6 $h 1; Check ($r -le $last) "less dust from higher up ($h m)"; $last = $r }

foreach ($air in 0, 0.01, 0.3, 1) {
    $p = $L::Puff(2, 1, $air, 0.5, 0.5)
    Check ($L::PerSecond($air) * $p.life -le 121) "the puffs of one ship leave room for the vapour (air $air)"
    Check ($p.DepthAt($p.life) -eq 0 -and $p.DepthAt(0.1) -gt 0.3) "a puff is seen, and gone at the end (air $air)"
    Check ($p.RadiusAt(1) -ge $p.radius) "a puff never shrinks (air $air)"
}
$moon = $L::Puff(2, 1, 0, 0.5, 0.5); $kerbin = $L::Puff(2, 1, 1, 0.5, 0.5)
Check ($moon.fall -eq 0 -and $kerbin.fall -lt 0) 'dust billows up in air only'
Check ($moon.Way(1.5) -gt 1.5 * $kerbin.Way(1.5)) "nothing stops it in a vacuum ($($moon.Way(1.5)) and $($kerbin.Way(1.5)) m)"
Check ($L::Size(6900, 3) -gt 5 * $L::Size(200, 1)) 'a big rocket raises a big cloud'
$r = [single]0.34; $g = [single]0.40; $b = [single]0.20; $L::Colour([ref]$r, [ref]$g, [ref]$b); Check ($r -ge $g -and $b -lt $g) "no green dust off grass ($r $g $b)"
$r = [single]0.42; $g = [single]0.41; $b = [single]0.40; $L::Colour([ref]$r, [ref]$g, [ref]$b); Check ([math]::Abs($r - $b) -lt 0.04) "grey ground, grey dust ($r $g $b)"
# the cloud in thick air: a Falcon 9 that lands (850 kN) raises it from some 90 m on, a lunar lander on Kerbin does not from 20 m
Check ($L::CloudDensity(850, 0.55, 400, 1) -eq 0 -and $L::CloudDensity(850, 0.55, 80, 1) -gt 0.1 -and $L::CloudDensity(850, 0.55, 5, 1) -gt 0.8) "the cloud of a landing ($($L::CloudDensity(850, 0.55, 80, 1)) at 80 m)"
Check ($L::CloudDensity(12, 0.75, 20, 1) -lt 0.05) 'a weak engine in thick air raises no cloud from 20 m'
# what lands: a kerbal stepping down nothing, a 5 t lander at 2 m/s a small ring, a stage that falls from the sky a cloud
Check ($L::Burst(0.1 * 1) -lt $L::LeastBurst -and $L::Burst(0.25 * 2.5 * 4) -gt $L::LeastBurst -and $L::Burst(1e9) -le 12) "size of a touchdown ($($L::Burst(2.5)) m)"
# height of a puff thrown up at 45 degrees, as ColdVapour.Drift has it (it stops at the surface)
function Height($p, $t) { 0.707 * $p.Way($t) - $p.Falls($t) }
function Top($p) { $h = [double]0; for ($t = 0.05; $t -lt $p.life; $t += 0.05) { $h = [math]::Max($h, (Height $p $t)) }; $h }
$sea = $L::BurstPuff(2, 7, $true, 1, 9.81, 0.5, 0.5)
Check ((Top $sea) -gt 1 -and (Height $sea $sea.life) -lt 0) "a splash goes up and comes down ($(Top $sea) m)"
$onMoon = $L::BurstPuff(0.6, 2, $false, 0, 1.63, 0.5, 0.5)
Check ((Top $onMoon) -gt 0.3 -and (Height $onMoon $onMoon.life) -lt 0) "dust on the Moon falls back ($(Top $onMoon) m)"
Check ($L::BurstPuff(2, 7, $false, 1, 9.81, 0.5, 0.5).fall -le 0) 'dust hangs in the air'
Check ($L::Rolled(0.5, 0) -eq 0 -and $L::Rolled(2, 1) -eq 0 -and $L::Rolled(3, 0) -gt 0.1 -and $L::Rolled(20, 1) -eq 1) 'wheels raise dust only once they roll'
$rover = $L::WheelPuff(0.4, 3.5, 0, 1.63, 0.5, 1); $car = $L::WheelPuff(0.4, 20, 1, 9.81, 0.5, 0.5)
Check ((Top $rover) -gt 0.2 -and (Top $rover) -lt 2 -and (Height $rover $rover.life) -lt 0) "the fan behind the rover of Apollo ($(Top $rover) m)"
Check ($car.RadiusAt(3) -gt 3 * $car.radius -and $L::WheelPuffs * $car.life -le 121) "the dust of a car widens ($($car.RadiusAt(3)) m)"
if ($failed) { "$failed checks failed"; exit 1 }
"dust OK: Moon at 20 m $([math]::Round((Raised 12 0.75 20 0), 2)); after 1.5 s $([math]::Round($moon.Way(1.5))) m in a vacuum, $([math]::Round($kerbin.Way(1.5))) m in air"
