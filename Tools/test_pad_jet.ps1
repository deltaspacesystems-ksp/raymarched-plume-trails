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
$side = 0.0; $up = 0.0; $k = 0.0; $moved = 0.0; $before = $null
for ($t = 0.0; $t -lt 60; $t += 0.1) {
    $P::Sway($t, 1, [ref]$side, [ref]$up, [ref]$k)
    Check ([math]::Abs($side) -le 0.47 -and $up -ge 0 -and $up -le 0.23 -and $k -ge 0.64 -and $k -le 1.36) "sway in its limits at $t"
    if ($null -ne $before) { $step = [math]::Abs($side - $before); Check ($step -lt 0.2) "no jump of the jet at $t"; $moved += $step }
    $before = $side
}
Check ($moved -gt 2) 'the jet of a standing pad moves'
if ($script:failed) { "$($script:failed) FAILED"; exit 1 } else { 'pad jet: all OK' }
