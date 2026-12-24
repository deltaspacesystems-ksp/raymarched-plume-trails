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
$prev = 2.0
# a node of the trail (a private struct) of kerolox smoke
$nodeType = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetNestedType('Node', [Reflection.BindingFlags]'NonPublic')
$kero = [Activator]::CreateInstance($nodeType); $nodeType.GetField('kind').SetValue($kero, [Enum]::Parse($kindType, 'Kerolox'))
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

# 6. the altitude mist: its character (the shape is checked further down)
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
Check ((Effect "fireball") -and -not (Effect "mainPlume") -and (Effect "smoke")) "the orange fireball of Waterfall is hidden by default, the flame is not"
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

# the nodes of the trail stay in the order of their chain and time, also when the array has to grow
$trailType = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail'); $nodeType = $trailType.GetNestedType('Node', [Reflection.BindingFlags]'NonPublic')
$trail = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($trailType)
$trailType.GetField('nodes', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($trail, [Array]::CreateInstance($nodeType, 2))
foreach ($p in @(2, 5), @(1, 9), @(2, 1), @(1, 3), @(2, 5), @(0, 7)) { $node = [Activator]::CreateInstance($nodeType); $nodeType.GetField('chain').SetValue($node, [int]$p[0]); $nodeType.GetField('t').SetValue($node, [single]$p[1]); $null = $trailType.GetMethod('Insert', [Reflection.BindingFlags]'NonPublic,Instance').Invoke($trail, [object[]]@($node)) }
$order = ($trailType.GetField('nodes', [Reflection.BindingFlags]'NonPublic,Instance').GetValue($trail) | Select-Object -First 6 | ForEach-Object { "$($nodeType.GetField('chain').GetValue($_)):$($nodeType.GetField('t').GetValue($_))" }) -join ','
Check ($order -eq '0:7,1:3,1:9,2:1,2:5,2:5') "trail nodes are not kept in order ($order)"

$far = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('FarEnough', [Reflection.BindingFlags]'NonPublic,Static')
Check (-not $far.Invoke($null, [object[]]@([Vector3d]::new(0, 0, 0), [Vector3d]::new(3, 0, 0), [single]4)) -and $far.Invoke($null, [object[]]@([Vector3d]::new(0, 0, 0), [Vector3d]::new(5, 0, 0), [single]4))) "thinning keeps a node only when it is far enough from the last one"

# nodes born on one spot with the nozzle turned between them are not on one spot: merging them would straighten the bend
$jet = [Activator]::CreateInstance($mod.GetType('RaymarchedPlumeTrails.TrailJet', $true)); $jet.stopRadius = 10
$thrownAt = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('Thrown', [Reflection.BindingFlags]'NonPublic,Static')
$ends = foreach ($side in 1, -1) { $node = [Activator]::CreateInstance($nodeType); $nodeType.GetField('jetDir').SetValue($node, [Vector3d]::new($side, 0, 0)); $nodeType.GetField('jetPush').SetValue($node, [single]1); $nodeType.GetField('jet').SetValue($node, $jet); $thrownAt.Invoke($null, [object[]]@($node)) }
Check ([Math]::Abs($ends[0].x - 50) -lt 0.01 -and [Math]::Abs($ends[1].x + 50) -lt 0.01) "thrown smoke is compared where it lands ($($ends[0].x), $($ends[1].x))"

# a node is left out only where nobody sees it: not at the turning point of smoke thrown down and back up (its neighbours lie close together there), not where the density changes
$skip = $trailType.GetMethod('CanSkipNode', [Reflection.BindingFlags]'NonPublic,Static')
function LeavesOut($heights, $densities) {
    $three = foreach ($k in 0..2) { $node = [Activator]::CreateInstance($nodeType); $nodeType.GetField('rel').SetValue($node, [Vector3d]::new(0, 600000 + $heights[$k], 0)); $nodeType.GetField('dens').SetValue($node, [single]$densities[$k]); $nodeType.GetField('radius').SetValue($node, [single]60); $nodeType.GetField('t').SetValue($node, [single](0.1 * $k)); $node }
    $skip.Invoke($null, [object[]]@($three[0], $three[1], $three[2], [single]10, [single]1))
}
Check ((LeavesOut 0, 10, 20 1, 1, 1) -and -not (LeavesOut 0, -50, 10 1, 1, 1) -and -not (LeavesOut 0, 10, 20 0.3, 1, 1)) "nodes of the trail are left out where it can be seen"

$cap = $mod.GetType('RaymarchedPlumeTrails.TrailGpuGeometry').GetMethod('SegmentDistance', [Reflection.BindingFlags]'NonPublic,Static')
$off = $cap.Invoke($null, [object[]]@([UnityEngine.Vector3]::new(50, 30, 0), [UnityEngine.Vector4]::new(0, 0, 0, 10), [UnityEngine.Vector4]::new(100, 0, 0, 10)))
Check ($off -gt 12 -and $off -lt 20) "distance from the camera to a capsule of smoke ($off)"

$wid = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('Widen', [Reflection.BindingFlags]'NonPublic,Static')
$w0 = $wid.Invoke($null, [object[]]@([single]20, [single]300, [single]0)); $w60 = $wid.Invoke($null, [object[]]@([single]40, [single]300, [single]60)); $w999 = $wid.Invoke($null, [object[]]@([single]45, [single]300, [single]999))
Check ($w0 -eq 20 -and $w60 -gt 150 -and $w60 -lt 160 -and $w999 -eq 300) "old smoke widens to its limit over two minutes ($w0, $w60, $w999)"

# a chain handed to a new key starts at the old one's tip (burnout and separation left a gap); an ended chain hands nothing over
$ct = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail'); $priv = [Reflection.BindingFlags]'NonPublic,Instance'
$fitHead = $ct.GetMethod('FitHeadToNozzle', [Reflection.BindingFlags]'NonPublic,Static')
$rotationType = $fitHead.GetParameters()[4].ParameterType
$sampled = [Vector3d[]]@(0..6 | ForEach-Object { [Vector3d]::new((6000000 + 2 * $_), (120 - 0.1 * $_ * $_), 0) })
$fitted = [Vector3d[]]::new(7)
foreach ($hz in 30, 60, 120, 240) {
    foreach ($tick in 0.02, 0.08, 0.32) {
        for ($frame = 0; $frame -lt 9; $frame++) {
            # Use a fractional tick and body-fixed coordinates large enough to expose a float conversion before subtracting.
            $age = ($frame / $hz) % $tick
            $angle = 5 * $age
            $target = [Vector3d]::new((6000000 + 350 * $age), (120 - 35 * $age), 7)
            $turn = [Activator]::CreateInstance($rotationType, [object[]]@([double]0, [double]0, [Math]::Sin($angle / 2), [Math]::Cos($angle / 2)))
            $null = $fitHead.Invoke($null, [object[]]@($sampled, $fitted, [int]7, $target, $turn))
            $dx = 2 * [Math]::Cos($angle) + 0.1 * [Math]::Sin($angle)
            $dy = 2 * [Math]::Sin($angle) - 0.1 * [Math]::Cos($angle)
            Check (Near $fitted[0].x $target.x) "root loses the rendered nozzle at $hz Hz / $tick s"
            Check ((Near ($fitted[1].x - $fitted[0].x) $dx) -and (Near ($fitted[1].y - $fitted[0].y) $dy)) "root tangent lags the nozzle at $hz Hz / $tick s"
            Check ((Near $fitted[6].x $sampled[6].x) -and (Near $fitted[6].z $sampled[6].z)) "the wake moved with the nozzle"
        }
    }
}

$stampType = $ct.GetNestedType('EmissionStamp', [Reflection.BindingFlags]'NonPublic')
$expired = $stampType.GetMethod('Expired')
$normal = [Activator]::CreateInstance($stampType, [object[]]@([single]10, [single]0.02))
$warp = [Activator]::CreateInstance($stampType, [object[]]@([single]10, [single]0.32))
Check (-not $expired.Invoke($normal, [object[]]@([single]10.40, [single]0.32, [single]0.3))) 'entering physics warp must preserve the emission chain'
Check (-not $expired.Invoke($warp, [object[]]@([single]10.40, [single]0.02, [single]0.3))) 'leaving physics warp must preserve the emission chain'
Check ($expired.Invoke($normal, [object[]]@([single]10.40, [single]0.02, [single]0.3))) 'a normal emission gap still closes the chain'
Check ($expired.Invoke($warp, [object[]]@([single]10.7, [single]0.32, [single]0.3))) 'a stopped chain still closes during warp'

$emission = $mod.GetType('RaymarchedPlumeTrails.LaunchSmokeController').GetMethod('EmissionForAtmosphere', [Reflection.BindingFlags]'NonPublic,Static')
function AtmosphericEmission([bool]$atmosphere, [single]$density) { $emission.Invoke($null, [object[]]@($atmosphere, $density)) }
Check ((AtmosphericEmission $true 0) -eq 0 -and (AtmosphericEmission $true 1) -eq 1) 'atmospheric emission limits'
$thinLayer = AtmosphericEmission $true 0.01
Check ($thinLayer -gt 0 -and $thinLayer -lt (AtmosphericEmission $true 0.05)) 'thin air must reduce emission'
$airless = $tuning.GetField('AirlessBodyPlume')
$airless.SetValue($null, $false)
Check ((AtmosphericEmission $false 0) -eq 0) 'no atmospheric smoke in vacuum by default'
$airless.SetValue($null, $true)
Check ((AtmosphericEmission $false 0) -eq 1) 'the airless smoke option still emits'
$airless.SetValue($null, $false)

$trail = [Runtime.Serialization.FormatterServices]::GetUninitializedObject($ct)
foreach ($n in 'chainOf', 'liveTipOf', 'latestNode', 'lastPush') { $f = $ct.GetField($n, $priv); $f.SetValue($trail, [Activator]::CreateInstance($f.FieldType)) }
$ct.GetField('nodes', $priv).SetValue($trail, [Array]::CreateInstance($ct.GetNestedType('Node', [Reflection.BindingFlags]'NonPublic'), 4))
function Of([string]$n) { , $ct.GetField($n, $priv).GetValue($trail) }
(Of 'chainOf')[7] = 3; (Of 'liveTipOf')[3] = [Activator]::CreateInstance($ct.GetNestedType('Node', [Reflection.BindingFlags]'NonPublic'))
foreach ($pair in @(@(7, 8), @(9, 10))) { $null = $ct.GetMethod('Continue', $priv).Invoke($trail, [object[]]$pair) }
Check ((Of 'chainOf').ContainsKey(8) -and (Of 'nodeCount') -eq 1 -and -not (Of 'chainOf').ContainsKey(10)) 'a chain handed to a new key does not start at the old tip'

$mist = $mod.GetType('RaymarchedPlumeTrails.AltitudeMist')
function HeightOf($alt, $from) { $mist.GetMethod('Height').Invoke($null, [object[]]@([double]$alt, [double]$from, [double]150000)) }
Check ((HeightOf 100000 0) -eq 1 -and (HeightOf 0 0) -eq 1 -and (HeightOf 160000 0) -eq 0 -and (HeightOf 5000 10000) -eq 0 -and (HeightOf 20000 10000) -eq 1) "mist in vacuum up to the ceiling, from the altitude set"
# the mist's shape: 200 kN, a 1 m nozzle, a 45 degree lip angle
function MistShape($pa, $q) { $o = [object[]]@([single]0.5, [single]200000, [single]$pa, [single]$q, [single]0.785, [single]5, [single]0, [single]0, [UnityEngine.Vector4]::zero, [single]0, [single]0); $null = $mist.GetMethod('Shape').Invoke($null, $o); $o }
function MistRadius($s, $x) { $mist.GetMethod('Radius').Invoke($null, [object[]]@([single]$x, $s[6], $s[7], $s[8])) }
$low = MistShape 5000 20000; $mid = MistShape 100 2000; $thin = MistShape 1 80
Check ([math]::Abs((MistRadius $mid 0) - 0.5) -lt 0.01) "the mist starts at the nozzle ($(MistRadius $mid 0))"
Check ([math]::Abs((MistRadius $mid 100000) - [math]::Sqrt(200000 / 400)) -lt 0.1) "it stops widening where the pressures are equal ($(MistRadius $mid 100000))"
$r100 = MistRadius $thin ($thin[7] + 100); $r400 = MistRadius $thin ($thin[7] + 400)
$ratio = ($r400 * $r400 - $thin[8].x * $thin[8].x) / ($r100 * $r100 - $thin[8].x * $thin[8].x)
Check ($ratio -gt 3.7 -and $ratio -le 4.01) "in thin air it widens as a blast wave, with the square root of the distance ($ratio)"
Check ((MistRadius $low 100) -lt (MistRadius $mid 100) -and (MistRadius $mid 100) -lt (MistRadius $thin 100)) "it is wider higher up"
function BendOf($velocity, $q) { $mist.GetMethod('Bend').Invoke($null, [object[]]@([UnityEngine.Vector3]::down, $velocity, [single]$q)) }
$up = BendOf ([UnityEngine.Vector3]::new(0, 500, 0)) 20000; $side = BendOf ([UnityEngine.Vector3]::new(500, 500, 0)) 20000; $void = BendOf ([UnityEngine.Vector3]::new(500, 500, 0)) 0
Check ($up.magnitude -lt 0.001 -and $side.x -lt -0.4 -and [math]::Abs($side.y) -lt 0.001 -and $void.magnitude -eq 0) "the airflow bends the mist downwind, not in vacuum ($($side.x))"
$phys = $mod.GetType('RaymarchedPlumeTrails.PlumePhysics')
$spec = [Activator]::CreateInstance($mod.GetType('RaymarchedPlumeTrails.EngineSpec'))
$spec.thrust = 200000; $spec.mdot = 65; $spec.throttle = 1; $spec.ispVac = 320; $spec.ispSL = 280
$state = $phys.GetMethod('Compute').Invoke($null, [object[]]@($spec, [double]100))
function Angle($q) { $phys.GetMethod('BoundaryAngle').Invoke($null, [object[]]@($state, [double]$q)) }
Check ([math]::Abs((Angle 0) - $state.lipAngle) -lt 0.001 -and (Angle 2000) -lt (Angle 0) -and (Angle 20000) -lt (Angle 2000) -and (Angle 20000) -gt 0) "the airflow presses the jet boundary in ($(Angle 0), $(Angle 2000), $(Angle 20000) rad)"

function WeatherOf($wet, $t, $amount) { $o = [object[]]@([single]$wet, [single]$t, [single]$amount, [single]0, [single]0, [single]0); $null = $mod.GetType('RaymarchedPlumeTrails.CapsuleTrail').GetMethod('Weather').Invoke($null, $o); $o }
$dry = WeatherOf 0 288 1; $icy = WeatherOf 1 220 1; $off = WeatherOf 1 220 0
Check ($dry[5] -lt 1 -and $icy[5] -gt 2 -and $icy[3] -gt $dry[3]) "weather layers: dry $($dry[3..5] -join '/'), icy $($icy[3..5] -join '/')"
Check ($off[3] -eq 1 -and $off[4] -eq 1 -and $off[5] -eq 1) "weather at 0 changes the trail"

# what an engine burns decides its smoke: stock, and the propellant names of RealFuels
$kindOf = $profiles.GetMethod('KindOf', [Reflection.BindingFlags]'NonPublic,Static')
foreach ($c in 'LiquidFuel,Oxidizer=Kerolox', 'Kerosene,LqdOxygen=Kerolox', 'RP-1,LqdOxygen=Kerolox', 'Ethanol75,LqdOxygen=Kerolox', 'LqdHydrogen,LqdOxygen=Hydrolox', 'LqdHydrogen=Nuclear',
                'LqdMethane,LqdOxygen=Methalox', 'LiquidFuel=Nuclear', 'MonoPropellant=Hypergolic', 'MMH,NTO=Hypergolic', 'Aerozine50,NTO=Hypergolic', 'UDMH,IRFNA-III=Hypergolic', 'MMH,MON3=Hypergolic',
                'XenonGas,ElectricCharge=None', 'ElectricCharge=None', 'LiquidFuel,IntakeAir=None', 'Kerosene,IntakeAir=None') {
    $names, $want = $c -split '='
    $list = New-Object 'System.Collections.Generic.List[string]'; $names -split ',' | ForEach-Object { $list.Add($_) }
    $got = $kindOf.Invoke($null, [object[]]@(, $list.psobject.BaseObject))
    Check ("$got" -eq $want) "$names is taken for $got, should be $want"
}

if ($fail.Count) { $fail | ForEach-Object { "FAIL: $_" }; throw "config check failed ($($fail.Count))" }
"config check ok: $($kinds.Count) kinds, $($docKeys.Count) RPT_ENGINE keys, $($named.Count) settings in the window, docs and code agree"
