# Checks Source/TrailJet.cs by compiling that one file (it has no Unity types). Run:  powershell -File Tools\test_trail_jet.ps1
$ErrorActionPreference = 'Stop'
$source = Get-Content (Join-Path $PSScriptRoot '..\Source\TrailJet.cs') -Raw
$source = $source.Replace('internal struct TrailJet', 'public struct TrailJet')
Add-Type -TypeDefinition $source -Language CSharp
$J = [RaymarchedPlumeTrails.TrailJet]
$script:failed = 0
function Check($ok, $what) { if (-not $ok) { $script:failed++; "FAIL: $what" } }

foreach ($case in @(@(0.6, 2500, 0), @(0.6, 2500, 12), @(1.8, 2600, 30), @(0.2, 900, 3))) {
    $j = $J::Make($case[0], $case[1], $case[2]); $name = $case -join ' / '
    Check ($j.Travel(0) -eq 0 -and $j.Growth(0) -eq 0) "$name starts at rest at the start point"
    $last = 0.0
    foreach ($age in 0.02, 0.1, 0.3, 1, 3, 10, 30, 300) {
        $x = $j.Travel($age); $g = $j.Growth($age)
        Check ($x -ge $last - 1e-4) "$name never goes back (age $age)"
        Check ([math]::Abs($x - 5 * $g) -lt 1e-3) "$name moves 5 m for each metre of widening (age $age)"
        Check ($x -le $j.MaxTravel + 1e-3) "$name stops (age $age)"
        $last = $x
    }
    # the law itself: the speed falls like (r0 / r)^2
    $age = 0.2; $h = 0.001
    if ($j.Travel($age + $h) -lt $j.MaxTravel - 0.01) {
        $v = ($j.Travel($age + $h) - $j.Travel($age - $h)) / (2 * $h)
        $r = $j.startRadius + $j.Growth($age)
        $want = $j.speed * [math]::Pow($j.nozzleRadius / $r, 2)
        Check ([math]::Abs($v - $want) / $want -lt 0.01) "$name speed $v, momentum law says $want"
        Check ([math]::Abs($j.SpeedAt($age) - $want) / $want -lt 0.01) "$name SpeedAt is the speed of Travel"
    }
    $half = 0.5 * $j.MaxTravel
    Check ([math]::Abs($j.Travel($j.AgeAt($half)) - $half) -lt 0.05) "$name AgeAt is the inverse of Travel"
    Check ([float]::IsPositiveInfinity($j.AgeAt($j.MaxTravel + 1))) "$name never gets beyond its reach"
    $previous = 0.0
    foreach ($spacing in 0.5, 3, 8, 40) {
        $h0 = $j.HandoffAge($spacing, 1.2)
        Check ($h0 -ge $previous - 1e-5) "$name nozzles farther apart do not merge sooner ($spacing)"
        $previous = $h0
        Check ($h0 -ge 0.3 -and $h0 -le 3 -and $J::MemberEndAge($h0) -ge $h0 + 0.2 - 1e-5) "$name handoff for spacing $spacing"
    }
}
Check ($J::Make(0.6, 0, 5).Travel(10) -eq 0) 'no exhaust speed, no push'

# A thinner birth layer slows the entrainment law without changing its inverse.
$randomJet = New-Object Random 17
for ($n = 0; $n -lt 600; $n++) {
    $r = 0.2 + 5.0 * $randomJet.NextDouble()
    $u = 100.0 + 3000.0 * $randomJet.NextDouble()
    $x = 40.0 * $randomJet.NextDouble()
    $air = $randomJet.NextDouble()
    $age = 0.01 + 5.0 * $randomJet.NextDouble()
    $sea = $J::Make($r, $u, $x)
    $full = $J::Make($r, $u, $x, 1)
    $thin = $J::Make($r, $u, $x, $air)
    $thinTravel = $thin.Travel($age)
    $rate = 0.2 * (1 - 0.35 * (1 - [Math]::Sqrt($air)))
    $probe = 0.7 * $thin.MaxTravel
    Check ($sea.Travel($age) -eq $full.Travel($age)) "explicit sea level changes the reference jet ($n)"
    Check ($thinTravel -ge $sea.Travel($age) - 0.001) "thin air shortens the jet ($n)"
    Check ([Math]::Abs($thin.Growth($age) - $rate * $thinTravel) -lt 0.001) "mixing and travel diverge ($n)"
    Check ([Math]::Abs($thin.Travel($thin.AgeAt($probe)) - $probe) -lt 0.05) "thin-air inverse diverges ($n)"
    Check ($thinTravel -le $thin.MaxTravel + 0.001) "thin-air jet goes beyond its cap ($n)"
    if ($script:failed -gt 10) { break }
}

# the age window: sampled against brute force along the segment
$random = New-Object Random 7
for ($n = 0; $n -lt 3000; $n++) {
    $older = 4 * $random.NextDouble(); $newer = $older * $random.NextDouble()
    $la = 0.3 + 2 * $random.NextDouble(); $lb = $la + 0.2 * ($random.NextDouble() - 0.5)
    foreach ($fromAge in $false, $true) {
        $u0 = [single]0; $u1 = [single]0
        $shown = $J::AgeWindow($older, $newer, $la, $lb, $fromAge, [ref]$u0, [ref]$u1)
        foreach ($u in 0.001, 0.25, 0.5, 0.75, 0.999) {
            $value = ($older + ($newer - $older) * $u) - ($la + ($lb - $la) * $u)
            if ([math]::Abs($value) -lt 0.003) { continue }
            $want = if ($fromAge) { $value -ge 0 } else { $value -lt 0 }
            $got = $shown -and $u -ge $u0 - 1e-4 -and $u -le $u1 + 1e-4
            Check ($want -eq $got) "window older=$older newer=$newer limits=$la/$lb fromAge=$fromAge u=$u"
        }
    }
    if ($script:failed -gt 10) { break }
}

# the strands and the column together leave no age uncovered
foreach ($handoff in 0.3, 0.9, 3) {
    $end = $J::MemberEndAge($handoff)
    for ($age = 0.0; $age -lt 5; $age += 0.01) { Check (($age -lt $end) -or ($age -ge $handoff)) "age $age uncovered at handoff $handoff" }
}

if ($script:failed) { "trail jet: $($script:failed) checks FAILED"; exit 1 }
$j = $J::Make(0.6, 2500, 5)
"trail jet OK. Example (SRB nozzle r 0.6 m, 2500 m/s, smoke starts 5 m behind it): " + (( 0.3, 1, 3, 10 | ForEach-Object { "{0}s: +{1:F0} m, +{2:F1} m wider" -f $_, $j.Travel($_), $j.Growth($_) }) -join ' | ')
