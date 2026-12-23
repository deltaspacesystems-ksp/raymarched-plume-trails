# Checks Source/PadFlow.cs (where the exhaust goes on a launch site) on small sites made of boxes, with a few lines of Vector3 instead of Unity.
# Run:  powershell -File Tools\test_pad_flow.ps1
$ErrorActionPreference = 'Stop'
$source = (Get-Content (Join-Path $PSScriptRoot '..\Source\PadFlow.cs') -Raw).Replace('internal sealed class', 'public sealed class') + @'

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float a, float b, float c) { x = a; y = b; z = c; }
        public static readonly Vector3 up = new Vector3(0f, 1f, 0f), down = new Vector3(0f, -1f, 0f), forward = new Vector3(0f, 0f, 1f), zero = new Vector3();
        public float this[int i] { get { return i == 0 ? x : i == 1 ? y : z; } set { if (i == 0) x = value; else if (i == 1) y = value; else z = value; } }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 operator -(Vector3 a) { return zero - a; }
        public static Vector3 operator *(Vector3 a, float k) { return new Vector3(a.x * k, a.y * k, a.z * k); }
        public static float Dot(Vector3 a, Vector3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
        public static Vector3 Cross(Vector3 a, Vector3 b) { return new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x); }
        public static Vector3 ProjectOnPlane(Vector3 v, Vector3 n) { return v - n * (Dot(v, n) / Dot(n, n)); }
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) { return a + (b - a) * t; }
        public static float Distance(Vector3 a, Vector3 b) { return (a - b).magnitude; }
        public float magnitude { get { return (float)System.Math.Sqrt(Dot(this, this)); } }
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? this * (1f / m) : zero; } }
        public override string ToString() { return string.Format("({0:F1}, {1:F1}, {2:F1})", x, y, z); }
    }
    public static class Mathf
    {
        public const float PI = 3.14159265f;
        public static float Sin(float a) { return (float)System.Math.Sin(a); }
        public static float Cos(float a) { return (float)System.Math.Cos(a); }
        public static float Abs(float a) { return System.Math.Abs(a); }
        public static float Min(float a, float b) { return System.Math.Min(a, b); }
        public static float Max(float a, float b) { return System.Math.Max(a, b); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    }
}
public class Site
{
    public System.Collections.Generic.List<Vector3[]> boxes = new System.Collections.Generic.List<Vector3[]>();
    public int rays;
    public Site Box(float x0, float x1, float y0, float y1, float z0, float z1) { boxes.Add(new[] { new Vector3(x0, y0, z0), new Vector3(x1, y1, z1) }); return this; }
    public bool Hit(Vector3 o, Vector3 d, float length, out float distance, out Vector3 normal)
    {
        rays++; distance = length; normal = Vector3.up; bool hit = false;
        foreach (var b in boxes)
        {
            float near = -1e9f, far = 1e9f; int face = 0;
            for (int a = 0; a < 3; a++)
            {
                if (System.Math.Abs(d[a]) < 1e-7f) { if (o[a] < b[0][a] || o[a] > b[1][a]) far = -1e9f; continue; }
                float t0 = (b[0][a] - o[a]) / d[a], t1 = (b[1][a] - o[a]) / d[a]; if (t0 > t1) { float s = t0; t0 = t1; t1 = s; }
                if (t0 > near) { near = t0; face = a; }
                if (t1 < far) far = t1;
            }
            if (near > far || near <= 0f || near > distance) continue;
            distance = near; hit = true; normal = Vector3.zero; normal[face] = d[face] > 0f ? -1f : 1f;
        }
        return hit;
    }
    // the exhaust from 'height' over the ground straight down, 'beside' m from the origin
    public void Look(RaymarchedPlumeTrails.PadFlow flow, float beside, float height, float jetRadius)
    {
        float d; Vector3 n, from = new Vector3(beside, height, 0f);
        Hit(from, Vector3.down, 500f, out d, out n);
        flow.Update(Hit, from, Vector3.down, Vector3.up, d, jetRadius);
    }
    public RaymarchedPlumeTrails.PadFlow Run(float height, float jetRadius) { var flow = new RaymarchedPlumeTrails.PadFlow(); Look(flow, 0f, height, jetRadius); return flow; }
}
'@
Add-Type -TypeDefinition $source -Language CSharp
$script:failed = 0
function Check($ok, $what) { if (-not $ok) { $script:failed++; "FAIL: $what" } }
function Show($name, $flow) { foreach ($w in $flow.Ways) { "  {0,-16} at {1}  runs {2}  after {3:F0} m {4}  share {5:F2}  half width {6:F1}" -f $name, $w.at, $w.direction, $w.turnAt, $w.turned, $w.share, $w.halfWidth } }
function Sum($flow) { ($flow.Ways | ForEach-Object share | Measure-Object -Sum).Sum }

# flat ground: the same six jets to all sides from any height
foreach ($h in 5, 60) {
    $site = (New-Object Site).Box(-500, 500, -10, 0, -500, 500); $f = $site.Run($h, 1 + 0.12 * $h)
    Check ($f.Ways.Count -eq 6 -and [math]::Abs((Sum $f) - 1) -lt 1e-3) "six ways over flat ground from $h m ($($f.Ways.Count))"
    foreach ($w in $f.Ways) { Check ($w.turnAt -eq 0 -and [math]::Abs($w.direction.y) -lt 0.01 -and $w.halfWidth -eq 30 -and [math]::Abs($w.share - 1 / 6) -lt 1e-3) 'level, straight and in the open' }
}
Check ($site.rays -lt 1000) "not too many rays ($($site.rays))"

# a pit 13 x 60 m, 6 m deep: along it both ways, then up its ends
$pit = (New-Object Site).Box(-90, 90, -10, 0, -90, 90).Box(-90, -6.5, 0, 6, -90, 90).Box(6.5, 90, 0, 6, -90, 90).Box(-90, 90, 0, 6, -90, -30).Box(-90, 90, 0, 6, 30, 90)
$f = $pit.Run(10, 3); Show 'pit' $f
Check ($f.Ways.Count -eq 2 -and [math]::Abs($f.Ways[0].share - 0.5) -lt 0.01) "two ways in the pit ($($f.Ways.Count))"
foreach ($w in $f.Ways) { Check ([math]::Abs($w.direction.normalized.z) -gt 0.95 -and $w.turned.normalized.y -gt 0.9 -and $w.turnAt -gt 20 -and $w.turnAt -lt 32 -and [math]::Abs($w.halfWidth - 6.5) -lt 0.6) 'along the pit and up its end' }

# a trench 8 m wide, shut behind, under a deck that reaches 20 m out: most comes out beyond the deck, the rest up the wall behind the rocket
$trench = (New-Object Site).Box(-90, 90, -10, 0, -90, 90).Box(-90, -4, 0, 5, -90, 60).Box(4, 90, 0, 5, -90, 60).Box(-90, 90, 0, 5, -90, -6).Box(-90, 90, 4.5, 5, 6, 20)
$f = $trench.Run(8, 2); Show 'trench' $f
$out = @($f.Ways | Where-Object { $_.at.z -gt 20 -and $_.direction.normalized.z -gt 0.95 -and $_.turnAt -eq 0 })
Check ($out.Count -eq 1 -and $out[0].share -gt 0.6 -and -not ($f.Ways | Where-Object { $_.at.z -gt 5 -and $_.at.z -lt 20 })) 'one opening, beyond the deck, and nothing through it'
# the hole shut: it runs out over the deck instead
$f = $trench.Box(-90, 90, 5, 5.3, -90, 60).Run(8, 2)
Check ($f.Ways.Count -eq 6 -and $f.Ways[0].at.y -gt 5) "over the closed deck to all sides ($($f.Ways.Count))"
# posts and a low railing are no walls, a flame wall 10 m wide is
$yard = (New-Object Site).Box(-500, 500, -10, 0, -500, 500).Box(-500, 500, 0.7, 0.9, 12, 12.1)
foreach ($x in -20, -10, 0, 10, 20) { foreach ($z in -9, 9) { $yard = $yard.Box($x - 0.1, $x + 0.1, 0, 9, $z - 0.1, $z + 0.1) } }
$f = $yard.Run(5, 2); Check ($f.Ways.Count -eq 6 -and -not ($f.Ways | Where-Object { $_.turnAt -ne 0 })) "over a yard with posts to all sides ($($f.Ways.Count))"
$f = $yard.Box(12, 14, 0, 6, -40, 40).Run(5, 2); Check (@($f.Ways | Where-Object { $_.turnAt -ne 0 }).Count -gt 0 -and $f.Ways.Count -le 6) "but not through a wall ($($f.Ways.Count))"
# the ways keep their identity from one look to the next
$site = (New-Object Site).Box(-500, 500, -10, 0, -500, 500); $f = $site.Run(5, 2); $k = 0; foreach ($w in $f.Ways) { $w.key = $k++ }
for ($i = 0; $i -lt 24; $i++) { $site.Look($f, 0.5, 6, 2) }
Check ((@($f.Ways | ForEach-Object key | Sort-Object) -join ',') -eq '0,1,2,3,4,5') 'the same six ways after the rocket has moved a little'
if ($script:failed) { exit 1 } else { 'pad flow OK' }
