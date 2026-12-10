# Checks the config layer on a BUILT dll (reflection, no game needed):
#   - the per-kind trail values still equal what was hard-coded before they became settings (nobody's smoke changes on update),
#   - the soot of the solid-motor smoke is 0 (the look the trail was tuned on) and thins out with age,
#   - every key of Docs/modding.md exists in the code (the other way round too for RPT_ENGINE), so the docs cannot drift from the nodes.
# usage: powershell -File Tools\config_check.ps1 [-Dll bin\RaymarchedPlumeTrails.dll] [-Managed <KSP_x64_Data\Managed>]
param(
    [string]$Dll = (Join-Path $PSScriptRoot '..\bin\RaymarchedPlumeTrails.dll'),
    [string]$Managed = 'N:\KSPFork-mods\orig\KSP_x64_Data\Managed',
    [string]$Doc = (Join-Path $PSScriptRoot '..\Docs\modding.md')
)
$ErrorActionPreference = 'Stop'
$null = [Reflection.Assembly]::LoadFrom("$Managed\UnityEngine.CoreModule.dll")
$null = [Reflection.Assembly]::LoadFrom("$Managed\Assembly-CSharp.dll")
$mod = [Reflection.Assembly]::LoadFrom((Resolve-Path $Dll))
$tuning = $mod.GetType('RaymarchedPlumeTrails.SmokeTuning')
$kindType = $mod.GetType('RaymarchedPlumeTrails.PlumeKind')
$fail = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) { if (-not $ok) { $script:fail.Add($what) } }
function Field([string]$name) { $f = $tuning.GetField($name); if (-not $f) { $script:fail.Add("SmokeTuning has no field $name"); return $null }; $f.GetValue($null) }
function Near($a, $b) { [Math]::Abs([double]$a - [double]$b) -lt 1e-6 }

# 1. per-kind values: the hard-coded numbers of 1.1.0-beta.2.1 (life: hydrolox 0.12, methalox 0.35; spread: hydrolox 0.65, methalox 0.75, kerolox 0.85; everything else 1)
$kinds = [Enum]::GetNames($kindType)
$life = @{ Hydrolox = 0.12; Methalox = 0.35 }; $spread = @{ Hydrolox = 0.65; Methalox = 0.75; Kerolox = 0.85 }
$persistence = $tuning.GetMethod('TrailPersistence'); $spreadOf = $tuning.GetMethod('TrailSpread'); $soot = $tuning.GetMethod('TrailSoot')
foreach ($k in $kinds) {
    $kind = [Enum]::Parse($kindType, $k)
    $wantLife = if ($life.ContainsKey($k)) { $life[$k] } else { 1.0 }
    $wantSpread = if ($spread.ContainsKey($k)) { $spread[$k] } else { 1.0 }
    Check (Near $persistence.Invoke($null, @($kind)) $wantLife) "TrailPersistence($k) changed from $wantLife"
    Check (Near $spreadOf.Invoke($null, @($kind)) $wantSpread) "TrailSpread($k) changed from $wantSpread"
}

# 2. soot: none for solid motors by default, none for hydrogen, and the thinning with age never goes up
Check (Near $soot.Invoke($null, @([Enum]::Parse($kindType, 'Solid'))) 0) 'solid-motor smoke must have no soot by default (it would change the look the trail was tuned on)'
Check (Near $soot.Invoke($null, @([Enum]::Parse($kindType, 'Hydrolox'))) 0) 'hydrolox must have no soot'
$sootAt = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('SootAt', [Reflection.BindingFlags]'NonPublic,Static')
$kero = [Enum]::Parse($kindType, 'Kerolox'); $prev = 2.0
foreach ($age in 0, 5, 18, 60, 300) {
    $v = $sootAt.Invoke($null, @($kero, [single]$age))
    Check ($v -le $prev + 1e-6 -and $v -ge 0) "soot must thin out with age (age $age -> $v)"
    $prev = $v
}
Check (Near $sootAt.Invoke($null, @($kero, [single]0)) (Field 'TrailSootKerolox')) 'soot at age 0 must be the kind''s value'

# 3. the docs: every setting named in the table exists (the <Kind> rows for every kind), every RPT_ENGINE key is a key the code reads
$text = Get-Content $Doc -Raw
foreach ($m in [regex]::Matches($text, '(?m)^\| `([A-Za-z<>, `]+)` \|')) {
    foreach ($name in ($m.Groups[1].Value -split '`, `')) {
        if ($name -match '<Kind>') { foreach ($k in $kinds | Where-Object { $_ -ne 'None' }) { Check ($null -ne $tuning.GetField($name.Replace('<Kind>', $k))) "docs name $($name.Replace('<Kind>', $k)) but SmokeTuning has no such field" } }
        elseif ($name -cmatch '^[A-Z][A-Za-z]+$') { Check ($null -ne $tuning.GetField($name)) "docs name $name but SmokeTuning has no such field" }
    }
}
$profiles = $mod.GetType('RaymarchedPlumeTrails.EnginePlumeProfiles')
$codeKeys = @(); foreach ($n in 'SelectorKeys', 'ValueKeys') { $codeKeys += $profiles.GetField($n, [Reflection.BindingFlags]'NonPublic,Static').GetValue($null) }
$block = [regex]::Match($text, '(?s)RPT_ENGINE\r?\n\{\r?\n(.*?)\r?\n\}').Groups[1].Value
$docKeys = [regex]::Matches($block, '(?m)^\s*(?://\s*)?([A-Za-z]+) = ') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($k in $docKeys) { Check ($codeKeys -contains $k) "docs name the RPT_ENGINE key '$k' but the code does not read it" }
foreach ($k in $codeKeys) { Check ($docKeys -contains $k) "the code reads the RPT_ENGINE key '$k' but the docs do not name it" }

# 4. the settings window: every setting it names exists (the per-kind rows are built from the kind's name, so those are checked for every kind)
$view = Get-Content (Join-Path $PSScriptRoot '..\Source\SettingsView.cs') -Raw
$named = [regex]::Matches($view, '(?:Slider|Tog|Choice)\("([A-Za-z]+)",') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($n in $named) { Check ($null -ne $tuning.GetField($n)) "the settings window names $n but SmokeTuning has no such field" }
# a Tog on a number (or a Slider on a switch) throws InvalidCastException while the window is drawn, and the tab stays empty
foreach ($m in [regex]::Matches($view, '(Tog|Slider)\("([A-Za-z]+)",')) {
    $kindOfCall = $m.Groups[1].Value; $name = $m.Groups[2].Value; $field = $tuning.GetField($name)
    if ($field -and (($kindOfCall -eq 'Tog') -ne ($field.FieldType -eq [bool]))) { $fail.Add("$kindOfCall(""$name"") is used on a $($field.FieldType.Name) field") }
}
foreach ($prefix in 'TrailDens', 'TrailSize', 'TrailLife', 'TrailSpread', 'TrailSoot') {
    foreach ($k in $kinds | Where-Object { $_ -ne 'None' }) { Check ($null -ne $tuning.GetField($prefix + $k)) "the engine-type card needs $prefix$k" }
}
Check ($named.Count -gt 100) "the settings window names only $($named.Count) settings (the regex lost them?)"

# 5. the updater: when it offers a release, and when it leaves the mod to CKAN
$updater = $mod.GetType('RaymarchedPlumeTrails.UpdateChecker')
$newer = $updater.GetMethod('IsNewer', [Reflection.BindingFlags]'NonPublic,Static')
foreach ($c in @(@('v1.1.0', '1.1.0-beta.3', $true), @('v1.1.0', '1.1.0', $false), @('v1.1.1', '1.1.0', $true), @('v1.1.0', '1.1.1-beta.1', $false),
                 @('v1.1.0-beta.3', '1.1.0-beta.3', $false), @('V1-RC1', '1.1.0', $false))) {
    Check ($newer.Invoke($null, @($c[0], $c[1])) -eq $c[2]) "updater: $($c[0]) offered to $($c[1]) should be $($c[2])"
}
$inCkan = $updater.GetMethod('IsInCkanRegistry', [Reflection.BindingFlags]'NonPublic,Static')
$dll = 'GameData/RaymarchedPlumeTrails/Plugins/RaymarchedPlumeTrails.dll'
Check ($inCkan.Invoke($null, @("{`"installed_files`": {`"$dll`": `"RaymarchedPlumeTrails`"}}"))) 'updater: a CKAN install is not recognised'
Check (-not $inCkan.Invoke($null, @("{`"installed_dlls`": {`"RaymarchedPlumeTrails`": `"$dll`"}}"))) 'updater: a hand-copied mod is taken for a CKAN install'

# 6. the altitude mist: none while the jet is not above the ambient pressure, wider in thinner air, never narrower than the flame it comes out of
$shape = $mod.GetType('RaymarchedPlumeTrails.AltitudeMist').GetMethod('Shape')
$wide = 0.0
foreach ($pr in 1.0, 5.0, 100.0, 1e5) {
    $a = [object[]]@([single]1.2, [single]$pr, [single]0.7, [single]5.0, [single]1.0, [single]0, [single]0, [single]0, [single]0, [single]0, [single]0)
    $null = $shape.Invoke($null, $a)          # r0, rb, x0, lb, length, strength come back in $a[5..10]
    Check ($a[6] -ge $a[5] -and $a[6] -ge $wide -and $a[6] -le 80 -and $a[9] -gt $a[7]) "mist shape at Pe/Pa $pr (r0 $($a[5]), bloom $($a[6]), length $($a[9]))"
    Check (($a[10] -gt 0) -eq ($pr -gt 1.3)) "mist strength at Pe/Pa $pr is $($a[10])"
    $wide = $a[6]
}

$like = $mod.GetType('RaymarchedPlumeTrails.AltitudeMist').GetMethod('Character')
function Mist($pr, $water, $near, $humid, $temp) {
    $a = [object[]]@([single]$pr, [single]$water, [int]$near, [single]$humid, [single]$temp, $false, [single]0, [single]0, [single]0)
    $null = $like.Invoke($null, $a)
    @{ wall = $a[6]; density = $a[7]; ice = $a[8] }
}
$low = Mist 2 0.3 0 0 280; $high = Mist 100 0.3 0 0 210; $cluster = Mist 100 0.3 8 0 210; $lox = Mist 100 0.96 0 0 210
Check ($high.wall -lt $low.wall -and $high.wall -ge 0.08 -and $low.wall -le 1) "mist is hollower at a higher Pe/Pa ($($low.wall) -> $($high.wall))"
Check ($cluster.wall -gt $high.wall) "a cluster fills the mist ($($high.wall) -> $($cluster.wall))"
Check ($low.ice -eq 0 -and $high.ice -gt 0 -and $lox.ice -gt $high.ice) "ice only in cold air, more with more water ($($low.ice), $($high.ice), $($lox.ice))"
Check ($lox.density -gt $high.density) "a hydrogen engine makes more mist than a kerosene one ($($high.density), $($lox.density))"

$hider = $mod.GetType('RaymarchedPlumeTrails.StockSmokeHider')
function Particle($names) { $hider.GetMethod('IsSmokeParticle').Invoke($null, [object[]]@(,[string[]]$names)) }
function Effect($name) { $hider.GetMethod('IsSmokeEffect').Invoke($null, [object[]]@($name)) }
Check ((Particle 'fx_smokeTrail_light(Clone)') -and (Particle 'smokelaunch(Clone)', 'thrustTransform')) 'stock and SmokeScreen smoke is hidden'
Check (-not (Particle 'fx_exhaustSparks_flameout_2(Clone)', 'smokePoint')) 'sparks and flames stay'
Check ((Effect 'smoke') -and (Effect 'exitSmoke') -and -not (Effect 'vaporCone') -and -not (Effect 'plume')) 'only the smoke effects of Waterfall are hidden'

$patch = Get-Content "$PSScriptRoot\..\GameData\RaymarchedPlumeTrails\Patches\engine_switch.cfg" -Raw
Check ($patch -match 'name = ModuleRaymarchedPlumeTrails' -and $mod.GetType('RaymarchedPlumeTrails.ModuleRaymarchedPlumeTrails')) 'the engine switch patch names a module of the DLL'

# two nozzles side by side share a mist; one far away or pointing elsewhere has its own
$v = { param($x, $y, $z) [UnityEngine.Vector3]::new($x, $y, $z) }
$pos = [UnityEngine.Vector3[]]@((& $v 0 0 0), (& $v 1.5 0 0), (& $v 20 0 0), (& $v 0 0 1))
$axis = [UnityEngine.Vector3[]]@((& $v 0 -1 0), (& $v 0 -1 0), (& $v 0 -1 0), (& $v 1 0 0))
$label = $mod.GetType('RaymarchedPlumeTrails.AltitudeMist').GetMethod('Group').Invoke($null, [object[]]@($pos, $axis, [single[]]@(1, 1, 1, 1), [int]4))
Check (($label -join ',') -eq '0,0,2,3') "nozzle groups of the mist ($($label -join ','))"

$insert = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('InsertSorted', [Reflection.BindingFlags]'NonPublic,Static').MakeGenericMethod([int])
$sorted = New-Object 'System.Collections.Generic.List[int]'
foreach ($v in 5, 1, 9, 5, 0, 7) { $null = $insert.Invoke($null, [object[]]@($sorted.psobject.BaseObject, [int]$v, [Comparison[int]] { param($a, $b) $a.CompareTo($b) })) }
Check (($sorted -join ',') -eq '0,1,5,5,7,9') "trail nodes are not kept in order ($($sorted -join ','))"

$mist = $mod.GetType('RaymarchedPlumeTrails.AltitudeMist')
$out = [object[]]@([double]80000, [double]70000, [double]0, [single]0, [single]0); $null = $mist.GetMethod('Air').Invoke($null, $out)
Check ($out[3] -eq 0 -and $out[4] -eq 0) "no mist in vacuum (air $($out[3]), fan $($out[4]))"
function FanAt($depth, $pa) { $o = [object[]]@([double]30000, [double]$depth, [double]$pa, [single]0, [single]0); $null = $mist.GetMethod('Air').Invoke($null, $o); $o[4] }
Check ((FanAt 70000 2100) -eq 0 -and (FanAt 70000 400) -gt 0.99) "the fan on Kerbin opens from 2 kPa to 0.4 kPa"
Check ((FanAt 140000 110) -eq 0 -and (FanAt 140000 20) -gt 0.99) "the fan on the Earth opens from 0.1 kPa to 0.02 kPa"
$out = [object[]]@([single]0, [single]1, [single]5, [single]10, [single]30, [single]200, [single]0); $null = $mist.GetMethod('Fan').Invoke($null, $out)
Check ($out[3] -eq 10 -and $out[5] -eq 200) "a closed fan changes the mist"
function WeatherOf($wet, $t, $amount) { $o = [object[]]@([single]$wet, [single]$t, [single]$amount, [single]0, [single]0, [single]0); $null = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('Weather').Invoke($null, $o); $o }
$dry = WeatherOf 0 288 1; $icy = WeatherOf 1 220 1; $off = WeatherOf 1 220 0
Check ($dry[5] -lt 1 -and $icy[5] -gt 2 -and $icy[3] -gt $dry[3]) "weather layers: dry $($dry[3..5] -join '/'), icy $($icy[3..5] -join '/')"
Check ($off[3] -eq 1 -and $off[4] -eq 1 -and $off[5] -eq 1) "weather at 0 changes the trail"

if ($fail.Count) { $fail | ForEach-Object { "FAIL: $_" }; throw "config check failed ($($fail.Count))" }
"config check ok: $($kinds.Count) kinds, $($docKeys.Count) RPT_ENGINE keys, $($named.Count) settings in the window, docs and code agree"
