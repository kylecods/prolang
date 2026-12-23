<#
.SYNOPSIS
    Generates std/gui/lucide.prl (Lucide icon geometry for the ProLang GUI) from the pinned
    Lucide SVG files listed in tools/lucide/icons.txt.

.DESCRIPTION
    Every element Lucide uses (path with all commands including arcs and relative forms,
    circle, ellipse, rect with rx/ry, line, polyline, polygon) is converted into absolute
    move / line / cubic / close commands in the 24-unit viewBox. Arcs, circles and ellipses
    become cubic Bezier curves (at most 90 degrees per curve), quadratic curves become cubic
    curves, and coordinates are written in hundredths of a unit. The ProLang rasteriser
    (std/gfx/vector.prl) therefore needs no trigonometry at run time.

    -Fetch downloads the SVG files and the repository LICENSE of the pinned release into
    tools/lucide/svg/ and std/gui/LUCIDE-LICENSE.txt first. Without -Fetch the script works
    offline from tools/lucide/svg/.

    The output is deterministic: rerunning the script on the same inputs reproduces
    std/gui/lucide.prl byte for byte (CRLF line endings, invariant number formatting).

.EXAMPLE
    pwsh -NoProfile -File tools/lucide/generate.ps1 -Fetch
    pwsh -NoProfile -File tools/lucide/generate.ps1 -Check
#>
[CmdletBinding()]
param(
    [switch]$Fetch,
    [switch]$Check
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$listPath = Join-Path $PSScriptRoot 'icons.txt'
$svgDir = Join-Path $PSScriptRoot 'svg'
$outPath = Join-Path $root 'std\gui\lucide.prl'
$licensePath = Join-Path $root 'std\gui\LUCIDE-LICENSE.txt'
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# ── icon list ─────────────────────────────────────────────────────────────────

$version = $null
$entries = [System.Collections.Generic.List[object]]::new()
foreach ($raw in [System.IO.File]::ReadAllLines($listPath))
{
    $line = $raw.Trim()
    if ($line.Length -eq 0 -or $line.StartsWith('#'))
    {
        continue
    }
    $parts = $line -split '\s+'
    if ($parts[0] -eq 'version')
    {
        $version = $parts[1]
        continue
    }
    if ($parts.Count -ne 3)
    {
        throw "icons.txt: malformed line '$line'"
    }
    $entries.Add([pscustomobject]@{ Enum = $parts[0]; Value = [int]$parts[1]; Name = $parts[2] })
}
if ($null -eq $version)
{
    throw 'icons.txt: missing version line'
}

$names = $entries | Where-Object { $_.Name -ne '-' } | ForEach-Object { $_.Name } | Sort-Object -Unique

if ($Fetch)
{
    $headers = @{ 'User-Agent' = 'icon-geometry-generator' }
    $base = "https://raw.githubusercontent.com/lucide-icons/lucide/$version"
    New-Item -ItemType Directory -Force $svgDir | Out-Null
    foreach ($n in $names)
    {
        $resp = Invoke-WebRequest -Uri "$base/icons/$n.svg" -Headers $headers
        [System.IO.File]::WriteAllText((Join-Path $svgDir "$n.svg"), $resp.Content)
    }
    $lic = Invoke-WebRequest -Uri "$base/LICENSE" -Headers $headers
    if (-not $lic.Content.StartsWith('ISC License'))
    {
        throw 'Lucide LICENSE is not the expected ISC licence; stop and review it'
    }
    [System.IO.File]::WriteAllText($licensePath, ($lic.Content -replace "`r?`n", "`r`n"))
}

# ── geometry helpers ──────────────────────────────────────────────────────────

class PathOut
{
    [System.Collections.Generic.List[string]]$Tokens = [System.Collections.Generic.List[string]]::new()
    [double]$X = 0
    [double]$Y = 0
    [double]$StartX = 0
    [double]$StartY = 0
    [double]$LastCx = 0
    [double]$LastCy = 0
    [bool]$HasCtrl = $false
    [double]$LastQx = 0
    [double]$LastQy = 0
    [bool]$HasQuad = $false
}

function Format-Coord([double]$v)
{
    $n = [long][Math]::Round($v * 100.0, [MidpointRounding]::AwayFromZero)
    return $n.ToString($inv)
}

function Add-Move([PathOut]$p, [double]$x, [double]$y)
{
    $p.Tokens.Add('M' + (Format-Coord $x) + ' ' + (Format-Coord $y))
    $p.X = $x; $p.Y = $y; $p.StartX = $x; $p.StartY = $y
    $p.HasCtrl = $false; $p.HasQuad = $false
}

function Add-Line([PathOut]$p, [double]$x, [double]$y)
{
    $p.Tokens.Add('L' + (Format-Coord $x) + ' ' + (Format-Coord $y))
    $p.X = $x; $p.Y = $y
    $p.HasCtrl = $false; $p.HasQuad = $false
}

function Add-Cubic([PathOut]$p, [double]$x1, [double]$y1, [double]$x2, [double]$y2, [double]$x, [double]$y)
{
    $p.Tokens.Add('C' + (Format-Coord $x1) + ' ' + (Format-Coord $y1) + ' ' + (Format-Coord $x2) + ' ' + (Format-Coord $y2) + ' ' + (Format-Coord $x) + ' ' + (Format-Coord $y))
    $p.X = $x; $p.Y = $y
    $p.LastCx = $x2; $p.LastCy = $y2; $p.HasCtrl = $true; $p.HasQuad = $false
}

function Add-Close([PathOut]$p)
{
    $p.Tokens.Add('Z')
    $p.X = $p.StartX; $p.Y = $p.StartY
    $p.HasCtrl = $false; $p.HasQuad = $false
}

# SVG 1.1 implementation notes F.6.5: endpoint to centre parameterisation, then one cubic
# per (at most) 90 degree piece.
function Add-Arc([PathOut]$p, [double]$rx, [double]$ry, [double]$phiDeg, [int]$largeArc, [int]$sweep, [double]$x, [double]$y)
{
    $x0 = $p.X; $y0 = $p.Y
    if ($x0 -eq $x -and $y0 -eq $y)
    {
        return
    }
    $rx = [Math]::Abs($rx); $ry = [Math]::Abs($ry)
    if ($rx -eq 0 -or $ry -eq 0)
    {
        Add-Line $p $x $y
        return
    }
    $phi = $phiDeg * [Math]::PI / 180.0
    $cosP = [Math]::Cos($phi); $sinP = [Math]::Sin($phi)
    $dx2 = ($x0 - $x) / 2.0; $dy2 = ($y0 - $y) / 2.0
    $x1p = $cosP * $dx2 + $sinP * $dy2
    $y1p = -$sinP * $dx2 + $cosP * $dy2
    $lambda = ($x1p * $x1p) / ($rx * $rx) + ($y1p * $y1p) / ($ry * $ry)
    if ($lambda -gt 1.0)
    {
        $s = [Math]::Sqrt($lambda)
        $rx = $rx * $s; $ry = $ry * $s
    }
    $num = $rx * $rx * $ry * $ry - $rx * $rx * $y1p * $y1p - $ry * $ry * $x1p * $x1p
    $den = $rx * $rx * $y1p * $y1p + $ry * $ry * $x1p * $x1p
    $coef = 0.0
    if ($num -gt 0 -and $den -gt 0)
    {
        $coef = [Math]::Sqrt($num / $den)
    }
    if ($largeArc -eq $sweep)
    {
        $coef = -$coef
    }
    $cxp = $coef * ($rx * $y1p / $ry)
    $cyp = $coef * (-($ry * $x1p / $rx))
    $cx = $cosP * $cxp - $sinP * $cyp + ($x0 + $x) / 2.0
    $cy = $sinP * $cxp + $cosP * $cyp + ($y0 + $y) / 2.0

    $ux = ($x1p - $cxp) / $rx; $uy = ($y1p - $cyp) / $ry
    $vx = (-$x1p - $cxp) / $rx; $vy = (-$y1p - $cyp) / $ry
    $theta1 = [Math]::Atan2($uy, $ux)
    $dtheta = [Math]::Atan2($ux * $vy - $uy * $vx, $ux * $vx + $uy * $vy)
    if ($sweep -eq 0 -and $dtheta -gt 0)
    {
        $dtheta = $dtheta - 2.0 * [Math]::PI
    }
    elseif ($sweep -eq 1 -and $dtheta -lt 0)
    {
        $dtheta = $dtheta + 2.0 * [Math]::PI
    }

    $segs = [int][Math]::Ceiling([Math]::Abs($dtheta) / ([Math]::PI / 2.0) - 1e-9)
    if ($segs -lt 1)
    {
        $segs = 1
    }
    $delta = $dtheta / $segs
    $t = 4.0 / 3.0 * [Math]::Tan($delta / 4.0)
    $a = $theta1
    for ($i = 0; $i -lt $segs; $i++)
    {
        $cosA = [Math]::Cos($a); $sinA = [Math]::Sin($a)
        $b = $a + $delta
        $cosB = [Math]::Cos($b); $sinB = [Math]::Sin($b)
        # Unit-circle control points, then scale, rotate and translate.
        $e1x = $cosA - $t * $sinA; $e1y = $sinA + $t * $cosA
        $e2x = $cosB + $t * $sinB; $e2y = $sinB - $t * $cosB
        $c1x = $cx + $rx * $e1x * $cosP - $ry * $e1y * $sinP
        $c1y = $cy + $rx * $e1x * $sinP + $ry * $e1y * $cosP
        $c2x = $cx + $rx * $e2x * $cosP - $ry * $e2y * $sinP
        $c2y = $cy + $rx * $e2x * $sinP + $ry * $e2y * $cosP
        $ex = $cx + $rx * $cosB * $cosP - $ry * $sinB * $sinP
        $ey = $cy + $rx * $cosB * $sinP + $ry * $sinB * $cosP
        if ($i -eq $segs - 1)
        {
            $ex = $x; $ey = $y
        }
        Add-Cubic $p $c1x $c1y $c2x $c2y $ex $ey
        $a = $b
    }
}

function Add-Quad([PathOut]$p, [double]$qx, [double]$qy, [double]$x, [double]$y)
{
    $x0 = $p.X; $y0 = $p.Y
    Add-Cubic $p ($x0 + 2.0 / 3.0 * ($qx - $x0)) ($y0 + 2.0 / 3.0 * ($qy - $y0)) ($x + 2.0 / 3.0 * ($qx - $x)) ($y + 2.0 / 3.0 * ($qy - $y)) $x $y
    $p.LastQx = $qx; $p.LastQy = $qy; $p.HasQuad = $true
}

# ── SVG path data parser ──────────────────────────────────────────────────────

class Scanner
{
    [string]$S
    [int]$I = 0
    Scanner([string]$s) { $this.S = $s }

    [void] SkipSep()
    {
        while ($this.I -lt $this.S.Length -and ($this.S[$this.I] -match '[\s,]'))
        {
            $this.I++
        }
    }

    [bool] AtNumber()
    {
        $this.SkipSep()
        if ($this.I -ge $this.S.Length)
        {
            return $false
        }
        return $this.S[$this.I] -match '[-+.0-9]'
    }

    [double] Number()
    {
        $this.SkipSep()
        $m = [regex]::Match($this.S.Substring($this.I), '^[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?')
        if (-not $m.Success)
        {
            throw "path data: number expected at offset $($this.I) in '$($this.S)'"
        }
        $this.I += $m.Length
        return [double]::Parse($m.Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }

    [int] Flag()
    {
        $this.SkipSep()
        $c = $this.S[$this.I]
        if ($c -ne '0' -and $c -ne '1')
        {
            throw "path data: arc flag expected at offset $($this.I) in '$($this.S)'"
        }
        $this.I++
        return [int]([string]$c)
    }
}

function Convert-PathData([PathOut]$p, [string]$d)
{
    $sc = [Scanner]::new($d)
    $cmd = $null
    # Each <path> element starts at the origin: a leading relative `m` is absolute.
    $p.X = 0.0; $p.Y = 0.0
    $p.HasCtrl = $false; $p.HasQuad = $false
    while ($true)
    {
        $sc.SkipSep()
        if ($sc.I -ge $d.Length)
        {
            break
        }
        $ch = $d[$sc.I]
        if ($ch -match '[MmLlHhVvCcSsQqTtAaZz]')
        {
            $cmd = [string]$ch
            $sc.I++
        }
        elseif ($null -eq $cmd)
        {
            throw "path data must start with a command: '$d'"
        }
        $rel = $cmd -ceq $cmd.ToLowerInvariant()
        $ox = 0.0; $oy = 0.0
        if ($rel)
        {
            $ox = $p.X; $oy = $p.Y
        }
        switch -CaseSensitive ($cmd.ToUpperInvariant())
        {
            'M'
            {
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Move $p $x $y
                # Further coordinate pairs after a move are implicit line-tos.
                if ($rel) { $cmd = 'l' } else { $cmd = 'L' }
            }
            'L'
            {
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Line $p $x $y
            }
            'H'
            {
                $x = $sc.Number() + $ox
                Add-Line $p $x $p.Y
            }
            'V'
            {
                $y = $sc.Number() + $oy
                Add-Line $p $p.X $y
            }
            'C'
            {
                $x1 = $sc.Number() + $ox; $y1 = $sc.Number() + $oy
                $x2 = $sc.Number() + $ox; $y2 = $sc.Number() + $oy
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Cubic $p $x1 $y1 $x2 $y2 $x $y
            }
            'S'
            {
                $x1 = $p.X; $y1 = $p.Y
                if ($p.HasCtrl)
                {
                    $x1 = 2.0 * $p.X - $p.LastCx; $y1 = 2.0 * $p.Y - $p.LastCy
                }
                $x2 = $sc.Number() + $ox; $y2 = $sc.Number() + $oy
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Cubic $p $x1 $y1 $x2 $y2 $x $y
            }
            'Q'
            {
                $qx = $sc.Number() + $ox; $qy = $sc.Number() + $oy
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Quad $p $qx $qy $x $y
            }
            'T'
            {
                $qx = $p.X; $qy = $p.Y
                if ($p.HasQuad)
                {
                    $qx = 2.0 * $p.X - $p.LastQx; $qy = 2.0 * $p.Y - $p.LastQy
                }
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Quad $p $qx $qy $x $y
            }
            'A'
            {
                $rx = $sc.Number(); $ry = $sc.Number(); $rot = $sc.Number()
                $la = $sc.Flag(); $sw = $sc.Flag()
                $x = $sc.Number() + $ox; $y = $sc.Number() + $oy
                Add-Arc $p $rx $ry $rot $la $sw $x $y
            }
            'Z'
            {
                Add-Close $p
                $cmd = $null
            }
        }
        if ($null -ne $cmd -and -not $sc.AtNumber())
        {
            $cmd = $null
        }
    }
}

function Get-Attr($el, [string]$name, [double]$default)
{
    $v = $el.GetAttribute($name)
    if ([string]::IsNullOrWhiteSpace($v))
    {
        return $default
    }
    return [double]::Parse($v, $inv)
}

function Add-Ellipse([PathOut]$p, [double]$cx, [double]$cy, [double]$rx, [double]$ry)
{
    Add-Move $p ($cx + $rx) $cy
    Add-Arc $p $rx $ry 0 0 1 $cx ($cy + $ry)
    Add-Arc $p $rx $ry 0 0 1 ($cx - $rx) $cy
    Add-Arc $p $rx $ry 0 0 1 $cx ($cy - $ry)
    Add-Arc $p $rx $ry 0 0 1 ($cx + $rx) $cy
    Add-Close $p
}

function Convert-Points([PathOut]$p, [string]$pts, [bool]$close)
{
    $sc = [Scanner]::new($pts)
    $first = $true
    while ($sc.AtNumber())
    {
        $x = $sc.Number(); $y = $sc.Number()
        if ($first) { Add-Move $p $x $y; $first = $false } else { Add-Line $p $x $y }
    }
    if ($close)
    {
        Add-Close $p
    }
}

function Convert-Svg([string]$file)
{
    [xml]$doc = [System.IO.File]::ReadAllText($file)
    $svg = $doc.DocumentElement
    if ($svg.GetAttribute('viewBox') -ne '0 0 24 24' -or $svg.GetAttribute('stroke-width') -ne '2' -or $svg.GetAttribute('fill') -ne 'none')
    {
        throw "$file : unexpected root attributes (viewBox/stroke-width/fill)"
    }
    $p = [PathOut]::new()
    foreach ($el in $svg.ChildNodes)
    {
        if ($el.NodeType -ne [System.Xml.XmlNodeType]::Element)
        {
            continue
        }
        # A filled circle whose radius is at most the stroke half-width (1) lies entirely inside
        # its own round stroke, so the fill adds no coverage (palette's paint dots).
        $fill = $el.GetAttribute('fill')
        if (-not [string]::IsNullOrWhiteSpace($fill))
        {
            if ($el.LocalName -ne 'circle' -or $fill -ne 'currentColor' -or (Get-Attr $el 'r' 0) -gt 1.0)
            {
                throw "$file : <$($el.LocalName)> has an unsupported fill '$fill'"
            }
        }
        foreach ($attr in @('transform', 'stroke-width', 'opacity'))
        {
            if (-not [string]::IsNullOrWhiteSpace($el.GetAttribute($attr)))
            {
                throw "$file : <$($el.LocalName)> has unsupported attribute '$attr'"
            }
        }
        switch ($el.LocalName)
        {
            'path' { Convert-PathData $p $el.GetAttribute('d') }
            'circle'
            {
                $r = Get-Attr $el 'r' 0
                Add-Ellipse $p (Get-Attr $el 'cx' 0) (Get-Attr $el 'cy' 0) $r $r
            }
            'ellipse' { Add-Ellipse $p (Get-Attr $el 'cx' 0) (Get-Attr $el 'cy' 0) (Get-Attr $el 'rx' 0) (Get-Attr $el 'ry' 0) }
            'line'
            {
                Add-Move $p (Get-Attr $el 'x1' 0) (Get-Attr $el 'y1' 0)
                Add-Line $p (Get-Attr $el 'x2' 0) (Get-Attr $el 'y2' 0)
            }
            'polyline' { Convert-Points $p $el.GetAttribute('points') $false }
            'polygon' { Convert-Points $p $el.GetAttribute('points') $true }
            'rect'
            {
                $x = Get-Attr $el 'x' 0; $y = Get-Attr $el 'y' 0
                $w = Get-Attr $el 'width' 0; $h = Get-Attr $el 'height' 0
                $rxs = $el.GetAttribute('rx'); $rys = $el.GetAttribute('ry')
                $rx = 0.0; $ry = 0.0
                if (-not [string]::IsNullOrWhiteSpace($rxs)) { $rx = [double]::Parse($rxs, $inv) }
                if (-not [string]::IsNullOrWhiteSpace($rys)) { $ry = [double]::Parse($rys, $inv) } else { $ry = $rx }
                if ([string]::IsNullOrWhiteSpace($rxs)) { $rx = $ry }
                if ($rx -gt $w / 2.0) { $rx = $w / 2.0 }
                if ($ry -gt $h / 2.0) { $ry = $h / 2.0 }
                if ($rx -le 0 -or $ry -le 0)
                {
                    Add-Move $p $x $y
                    Add-Line $p ($x + $w) $y
                    Add-Line $p ($x + $w) ($y + $h)
                    Add-Line $p $x ($y + $h)
                    Add-Close $p
                }
                else
                {
                    Add-Move $p ($x + $rx) $y
                    Add-Line $p ($x + $w - $rx) $y
                    Add-Arc $p $rx $ry 0 0 1 ($x + $w) ($y + $ry)
                    Add-Line $p ($x + $w) ($y + $h - $ry)
                    Add-Arc $p $rx $ry 0 0 1 ($x + $w - $rx) ($y + $h)
                    Add-Line $p ($x + $rx) ($y + $h)
                    Add-Arc $p $rx $ry 0 0 1 $x ($y + $h - $ry)
                    Add-Line $p $x ($y + $ry)
                    Add-Arc $p $rx $ry 0 0 1 ($x + $rx) $y
                    Add-Close $p
                }
            }
            default { throw "$file : unsupported element <$($el.LocalName)>" }
        }
    }
    return ($p.Tokens -join '')
}

# ── emit std/gui/lucide.prl ───────────────────────────────────────────────────

$sb = [System.Text.StringBuilder]::new()
function Emit([string]$s) { [void]$sb.Append($s).Append("`r`n") }

Emit '/*'
Emit ' * Lucide icon geometry (`gui/lucide`)'
Emit ' *'
Emit " * GENERATED by tools/lucide/generate.ps1 from Lucide $version (https://lucide.dev,"
Emit ' * github.com/lucide-icons/lucide); do not edit by hand. Icons are ISC licensed, parts derived'
Emit ' * from Feather are MIT licensed: see std/gui/LUCIDE-LICENSE.txt.'
Emit ' *'
Emit ' * `gui::lucide_path(icon)` returns the icon outline as absolute commands in the 24x24 Lucide'
Emit ' * viewBox, coordinates in hundredths of a unit: `M x y` (move), `L x y` (line),'
Emit ' * `C x1 y1 x2 y2 x y` (cubic Bezier), `Z` (close). Arcs, circles and ellipses are already'
Emit ' * cubic curves. Lucide strokes every icon with width 2, round caps and round joins, no fill.'
Emit ' */'
Emit ''
Emit 'namespace gui'
Emit ''
Emit 'enum Icon'
Emit '{'
for ($i = 0; $i -lt $entries.Count; $i++)
{
    $sep = ','
    if ($i -eq $entries.Count - 1) { $sep = '' }
    Emit ("    " + $entries[$i].Enum + " = " + $entries[$i].Value + $sep)
}
Emit '}'
Emit ''
Emit '// The pinned Lucide release the geometry was generated from.'
Emit 'func lucide_version() : string'
Emit '{'
Emit "    return `"$version`""
Emit '}'
Emit ''
Emit '// One past the largest `Icon` value.'
Emit 'func icon_count() : int'
Emit '{'
$maxVal = ($entries | Measure-Object -Property Value -Maximum).Maximum
Emit ("    return " + ($maxVal + 1))
Emit '}'
Emit ''
Emit '// The Lucide icon name of `icon`, or "" for `NONE`, `LOGO` and unknown values.'
Emit 'func lucide_name(icon: int) : string'
Emit '{'
Emit '    return switch (icon)'
Emit '    {'
foreach ($e in $entries)
{
    if ($e.Name -ne '-')
    {
        Emit ("        Icon." + $e.Enum + " => `"" + $e.Name + "`"")
    }
}
Emit '        _ => ""'
Emit '    }'
Emit '}'
Emit ''
Emit '// The outline of `icon` (see the header for the format), or "" for non-Lucide icons.'
Emit 'func lucide_path(icon: int) : string'
Emit '{'
Emit '    return switch (icon)'
Emit '    {'
$cache = @{}
foreach ($e in $entries)
{
    if ($e.Name -eq '-')
    {
        continue
    }
    if (-not $cache.ContainsKey($e.Name))
    {
        $file = Join-Path $svgDir ($e.Name + '.svg')
        if (-not (Test-Path $file))
        {
            throw "missing $file (run with -Fetch)"
        }
        $cache[$e.Name] = Convert-Svg $file
    }
    Emit ("        Icon." + $e.Enum + " =>")
    Emit ("            `"" + $cache[$e.Name] + "`"")
}
Emit '        _ => ""'
Emit '    }'
Emit '}'

$text = $sb.ToString()
if ($Check)
{
    $existing = [System.IO.File]::ReadAllText($outPath)
    if ($existing -cne $text)
    {
        Write-Output "lucide.prl differs from the generator output"
        exit 1
    }
    Write-Output "lucide.prl matches the generator output byte for byte ($($text.Length) chars, $($cache.Count) icons, Lucide $version)"
    exit 0
}
[System.IO.File]::WriteAllText($outPath, $text, [System.Text.UTF8Encoding]::new($false))
Write-Output "wrote $outPath ($($text.Length) chars, $($cache.Count) icons, Lucide $version)"
