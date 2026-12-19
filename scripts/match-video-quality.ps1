param(
    [Parameter(Mandatory)][string]$Scores,
    [string]$TargetScores,
    [string]$ReferenceScores
)

$ErrorActionPreference = 'Stop'
$scorePath = (Resolve-Path -LiteralPath $Scores).Path
$output = Join-Path (Split-Path $scorePath) 'matched.csv'
$rows = Import-Csv -LiteralPath $scorePath
$targets = if ($TargetScores) { Import-Csv -LiteralPath $TargetScores | Where-Object Encoder -eq 'managed' }
$references = if ($ReferenceScores) { Import-Csv -LiteralPath $ReferenceScores | Where-Object Encoder -like 'libaom*' }
$culture = [Globalization.CultureInfo]::InvariantCulture

function Get-Score([string]$Value) {
    if ($Value -eq 'inf') { return [double]::PositiveInfinity }
    [double]::Parse($Value, $culture)
}

function Get-QualityBracket($Samples, [double]$Score) {
    if ([double]::IsInfinity($Score)) {
        $lower = $Samples | Where-Object Score -eq $Score | Sort-Object Bytes | Select-Object -First 1
        $upper = $lower
    } else {
        $finite = @($Samples | Where-Object { ![double]::IsInfinity($_.Score) })
        $lower = $finite | Where-Object Score -le $Score |
            Sort-Object @{Expression='Score';Descending=$true},Bytes | Select-Object -First 1
        $upper = $finite | Where-Object Score -ge $Score | Sort-Object Score,Bytes | Select-Object -First 1
    }
    if (!$lower -or !$upper) { return }
    $bytes = [double]$lower.Bytes
    if ($upper.Score -ne $lower.Score) {
        $bytes += ($upper.Bytes - $lower.Bytes) * ($Score - $lower.Score) / ($upper.Score - $lower.Score)
    }
    [pscustomobject]@{ Lower = $lower.Row; Upper = $upper.Row; Bytes = $bytes }
}

function Get-QualitySamples($Rows, [string]$Metric) {
    foreach ($row in $Rows) {
        [pscustomobject]@{ Row = $row; Score = Get-Score $row.$Metric; Bytes = [long]$row.Bytes }
    }
}

if ($TargetScores -and !$targets) { throw 'Target scores must contain managed measurements.' }
if ($ReferenceScores -and !$references) { throw 'Reference scores must contain libaom measurements.' }
$comparisonScenes = if ($TargetScores) { $targets | Group-Object Scene } else { $rows | Group-Object Scene }
$results = foreach ($scene in $comparisonScenes) {
    $managed = @($rows | Where-Object { $_.Scene -eq $scene.Name -and $_.Encoder -eq 'managed' })
    $sceneTargets = if ($TargetScores) { $scene.Group } else { $managed }
    $controls = if ($ReferenceScores) { $references } else { $rows }
    $controlModes = @($controls | Where-Object { $_.Encoder -like 'libaom*' } | Group-Object Encoder)
    foreach ($controlMode in $controlModes) {
        foreach ($metric in 'PSNR','SSIM') {
            $controlSet = @(Get-QualitySamples @($controlMode.Group | Where-Object Scene -eq $scene.Name) $metric)
            $managedSet = if ($TargetScores) { @(Get-QualitySamples $managed $metric) }
            foreach ($target in $sceneTargets) {
                $score = Get-Score $target.$metric
                $control = Get-QualityBracket $controlSet $score
                $candidate = if ($TargetScores) { Get-QualityBracket $managedSet $score }
                    else { [pscustomobject]@{ Lower = $target; Upper = $target; Bytes = [long]$target.Bytes } }
                $managedBytes = if (!$TargetScores) { $target.Bytes }
                    elseif ($candidate) { $candidate.Bytes.ToString('F3', $culture) }
                $result = [ordered]@{
                    Scene = $scene.Name
                    Metric = $metric
                    Q = $target.Q
                    Score = $target.$metric
                    ManagedBytes = $managedBytes
                    Control = $controlMode.Name
                    LowerCRF = $control.Lower.Q
                    UpperCRF = $control.Upper.Q
                    LibaomBytes = $null
                    Ratio = $null
                    KeyframesAgree = $null
                }
                if ($TargetScores) {
                    $result.LowerQ = $candidate.Lower.Q
                    $result.UpperQ = $candidate.Upper.Q
                }
                if ($candidate -and $control) {
                    $endpoints = @($candidate.Lower, $candidate.Upper, $control.Lower, $control.Upper)
                    if ($TargetScores -or $ReferenceScores) {
                        foreach ($row in $endpoints) {
                            if (!$target.SourceSHA256 -or $target.SourceSHA256 -ne $row.SourceSHA256 -or
                                !$target.Frames -or $target.Frames -ne $row.Frames) {
                                throw "Input hash or frame count differs for $($scene.Name)."
                            }
                        }
                    }
                    $result.LibaomBytes = $control.Bytes.ToString('F3', $culture)
                    $result.Ratio = ($candidate.Bytes / $control.Bytes).ToString('F6', $culture)
                    $result.KeyframesAgree = @($endpoints | Where-Object KeyPositions -ne $target.KeyPositions).Count -eq 0
                }
                [pscustomobject]$result
            }
        }
    }
}
$results | Export-Csv -LiteralPath $output -NoTypeInformation -Encoding UTF8

$summary = foreach ($group in $results | Group-Object Control,Metric,Q) {
    foreach ($alignedOnly in $false,$true) {
        $matches = @($group.Group | Where-Object { $_.Ratio -and (!$alignedOnly -or $_.KeyframesAgree) })
        if ($matches.Count -eq 0) { continue }
        $managedBytes = ($matches | ForEach-Object { Get-Score $_.ManagedBytes } | Measure-Object -Sum).Sum
        $controlBytes = ($matches | ForEach-Object { Get-Score $_.LibaomBytes } | Measure-Object -Sum).Sum
        $ratios = @($matches | ForEach-Object { Get-Score $_.Ratio } | Sort-Object)
        $middle = [int][Math]::Floor($ratios.Count / 2)
        $median = if ($ratios.Count % 2 -eq 1) { $ratios[$middle] } else { ($ratios[$middle - 1] + $ratios[$middle]) / 2 }
        [pscustomobject]@{
            Control = $group.Group[0].Control
            Metric = $group.Group[0].Metric
            Q = $group.Group[0].Q
            EqualKeyframesOnly = $alignedOnly
            SceneCount = $matches.Count
            TotalScenes = $group.Count
            AggregateRatio = ($managedBytes / $controlBytes).ToString('F6', $culture)
            MedianRatio = $median.ToString('F6', $culture)
            LargestRatio = $ratios[-1].ToString('F6', $culture)
        }
    }
}
$summary | Export-Csv -LiteralPath (Join-Path (Split-Path $scorePath) 'matched-summary.csv') -NoTypeInformation -Encoding UTF8
