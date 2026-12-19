param(
    [Parameter(Mandatory)][string]$Directory,
    [switch]$Decode,
    [string]$Scene
)

$ErrorActionPreference = 'Stop'
$points = Import-Csv -LiteralPath (Join-Path $Directory 'scores.csv')
$decodes = Import-Csv -LiteralPath (Join-Path $Directory 'decode.csv')
if ($Scene) {
    $points = @($points | Where-Object Scene -eq $Scene)
    $decodes = @($decodes | Where-Object Scene -eq $Scene)
}
$targets = @($points | Where-Object Encoder -eq 'AV1Sharp')
if (!$targets.Count -or @($targets.Scene | Sort-Object -Unique).Count -ne $targets.Count) {
    throw 'Expected one AV1Sharp target per scene.'
}

function Get-MatchedBytes($Samples, [string]$Metric, [double]$Target) {
    $sorted = $Samples | Sort-Object { [double]$_.$Metric }
    $low = $sorted | Where-Object { [double]$_.$Metric -le $Target } | Select-Object -Last 1
    $high = $sorted | Where-Object { [double]$_.$Metric -ge $Target } | Select-Object -First 1
    if (!$low -or !$high) { throw "Missing $Metric bracket for $($Samples[0].Encoder) on $($Samples[0].Scene)." }
    $span = [double]$high.$Metric - [double]$low.$Metric
    if ($span -eq 0) { return [double]$low.Bytes }
    $weight = ($Target - [double]$low.$Metric) / $span
    [double]$low.Bytes + $weight * ([double]$high.Bytes - [double]$low.Bytes)
}

function Get-Throughput($Rows) {
    $seconds = 0.0
    $frames = 0
    foreach ($row in $Rows) {
        if ([double]$row.Seconds -le 0 -or [int]$row.Frames -ne 120) { throw 'Invalid throughput sample.' }
        $seconds += [double]$row.Seconds
        $frames += [int]$row.Frames
    }
    [math]::Round($frames / $seconds, 1)
}

if ($Decode) {
    if (!$decodes) { throw 'No decoder measurements.' }
    foreach ($group in $decodes | Group-Object Decoder) {
        if ($group.Count -ne $targets.Count -or (Compare-Object @($targets.Scene) @($group.Group.Scene))) {
            throw "Different scene set for $($group.Name)."
        }
        [pscustomobject]@{ Decoder = $group.Name; FPS = Get-Throughput $group.Group }
    }
    return
}

$total = ($targets | Measure-Object Bytes -Sum).Sum
foreach ($group in $points | Group-Object Encoder) {
    $psnrBytes = 0.0
    $ssimBytes = 0.0
    $timed = foreach ($target in $targets) {
        $samples = @($group.Group | Where-Object Scene -eq $target.Scene)
        if (!$samples.Count -or $samples[0].Runs -ne $target.Runs) { throw "Missing timing for $($group.Name) on $($target.Scene)." }
        if ($group.Name -ne 'H264Sharp') {
            $psnrBytes += Get-MatchedBytes $samples PSNR ([double]$target.PSNR)
            $ssimBytes += Get-MatchedBytes $samples SSIM ([double]$target.SSIM)
        }
        $samples[0]
    }
    if (@($timed.Q | Sort-Object -Unique).Count -ne 1) { throw "Inconsistent timing settings for $($group.Name)." }
    [pscustomobject]@{
        Encoder = $group.Name
        Q = @($timed)[0].Q
        FPS = Get-Throughput $timed
        Bytes = ($timed | Measure-Object Bytes -Sum).Sum
        PSNR = [math]::Round(($timed | ForEach-Object { [double]$_.PSNR } | Measure-Object -Average).Average, 3)
        SSIM = [math]::Round(($timed | ForEach-Object { [double]$_.SSIM } | Measure-Object -Average).Average, 6)
        AtPSNR = $(if ($psnrBytes) { [math]::Round($psnrBytes) })
        AtSSIM = $(if ($ssimBytes) { [math]::Round($ssimBytes) })
        RatioPSNR = $(if ($psnrBytes) { [math]::Round($total / $psnrBytes, 3) })
        RatioSSIM = $(if ($ssimBytes) { [math]::Round($total / $ssimBytes, 3) })
    }
}
