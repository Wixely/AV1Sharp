param(
    [Parameter(Mandatory)][string]$Encoder,
    [Parameter(Mandatory, ParameterSetName='Camera')][string]$CameraDirectory,
    [Parameter(Mandatory, ParameterSetName='Photo')][string]$PhotoDirectory,
    [Parameter(Mandatory)][string]$Output,
    [ValidateRange(0,63)][int]$TimeCrf,
    [ValidateRange(1,255)][int[]]$ExtraFastQuantizers = @(),
    [ValidateRange(0,63)][int[]]$Crfs = @(4,8,10,12,14,16,18,20,24,30)
)
$ErrorActionPreference = 'Stop'
$measureSpeed = $PSBoundParameters.ContainsKey('TimeCrf')
if ($measureSpeed -and $TimeCrf -notin $Crfs) { throw 'Include the timing CRF in -Crfs.' }
$cli = (Resolve-Path -LiteralPath $Encoder).Path
$dir = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$managed = (New-Item -ItemType Directory -Path (Join-Path $dir 'managed')).FullName
$photo = $PSCmdlet.ParameterSetName -eq 'Photo'
if ($photo) {
    $hashes = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'photo-hashes.psd1')
    $scenes = $hashes.Keys | Sort-Object
} else {
    $hashes = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'camera-hashes.psd1')
    $scenes = 'lava','summit','flood','river','geyser'
}
$csv = Join-Path $dir 'scores.csv'
function Measure-ThumbnailEncode([string]$Name, [string]$Tool, [string[]]$Options, [string]$Reference) {
    $expected = (Get-FileHash -LiteralPath $Reference).Hash
    $times = foreach ($run in 1..3) {
        $destination = Join-Path $dir "$scene-$Name-run$run.avif"
        $arguments = $Options.Clone()
        $arguments[$arguments.IndexOf('OUTPUT')] = $destination
        $watch = [Diagnostics.Stopwatch]::StartNew()
        & $Tool @arguments | Out-Null
        $watch.Stop()
        if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $destination).Hash -ne $expected) {
            throw "Timed output differs from the scored file for $scene $Name."
        }
        $watch.Elapsed.TotalSeconds
    }
    [pscustomobject]@{
        Scene = $scene
        Encoder = $Name
        Runs = 3
        Seconds = ($times | Sort-Object)[1].ToString('F6', [Globalization.CultureInfo]::InvariantCulture)
    } | Export-Csv -LiteralPath (Join-Path $dir 'timings.csv') -NoTypeInformation -Append -Encoding ASCII
}
'Scene,Encoder,Bytes,RGB_PSNR,Luma_SSIM,TexturePixels,DetailMSE,DetailEnergyRatio' | Set-Content -Encoding ASCII $csv

foreach ($scene in $scenes) {
    $source = if ($photo) { Join-Path $PhotoDirectory "$scene.jpg" } else { Join-Path $CameraDirectory "$scene.yuv" }
    if ((Get-FileHash -LiteralPath $source).Hash -ne $hashes[$scene]) { throw "Unexpected source for $scene" }
    $ppm = Join-Path $dir "$scene.ppm"
    if ($photo) {
        ffmpeg -v error -n -i $source -vf 'scale=400:400:force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos' -frames:v 1 -update 1 $ppm
    } else {
        ffmpeg -v error -n -f rawvideo -s 416x256 -pix_fmt yuv420p -i $source -frames:v 1 -vf 'scale=400:-2:flags=lanczos:in_color_matrix=bt709:in_range=tv' -update 1 $ppm
    }
    if ($LASTEXITCODE) { throw 'Thumbnail preparation failed.' }
    & $cli --thumbnail-pair $ppm (Join-Path $managed $scene)
    if ($LASTEXITCODE) { throw 'Managed AVIF encode failed.' }
    $modes = @('fast','default')
    foreach ($q in $ExtraFastQuantizers) {
        & $cli --thumbnail-fast $ppm (Join-Path $managed "$scene-fast-$q.avif") $q
        if ($LASTEXITCODE) { throw "Fast encode failed at Q$q." }
        $modes += "fast-$q"
    }
    foreach ($crf in $Crfs) {
        $control = Join-Path $dir "$scene-libaom-$crf.avif"
        $options = @('-v','error','-n','-i',$ppm,'-vf','scale=out_range=full:out_color_matrix=bt601,format=yuv420p',
            '-color_range','pc','-colorspace','bt470bg','-c:v','libaom-av1','-still-picture',1,'-threads',1,
            '-cpu-used',6,'-crf',$crf,'-b:v',0)
        ffmpeg @options $control
        if ($LASTEXITCODE) { throw 'libaom encode failed.' }
        if ($measureSpeed -and $crf -eq $TimeCrf) {
            Measure-ThumbnailEncode 'fast' $cli @('--thumbnail-fast',$ppm,'OUTPUT',60) (Join-Path $managed "$scene-fast.avif")
            Measure-ThumbnailEncode "libaom-$crf" (Get-Command ffmpeg).Source ($options + 'OUTPUT') $control
        }
        $modes += "libaom-$crf"
    }
    foreach ($mode in $modes) {
        $folder = if ($mode -like 'libaom-*') { $dir } else { $managed }
        $file = Join-Path $folder "$scene-$mode.avif"
        $decoded = Join-Path $dir "$scene-$mode.ppm"
        ffmpeg -v error -n -c:v libdav1d -i $file -frames:v 1 -vf 'scale=in_range=full:in_color_matrix=bt601' -update 1 $decoded
        if ($LASTEXITCODE) { throw 'dav1d decode failed.' }
        $metrics = & $cli --texture $ppm $decoded
        if ($LASTEXITCODE) { throw 'Thumbnail scoring failed.' }
        "$scene,$mode,$((Get-Item -LiteralPath $file).Length),$metrics" | Add-Content -Encoding ASCII $csv
    }
}
& $cli (Join-Path $dir 'verification') (Get-Command ffmpeg).Source --verify-directory $managed
if ($LASTEXITCODE) { throw 'Managed thumbnail verification failed.' }
$rows = Import-Csv -LiteralPath $csv
foreach ($key in 'Luma_SSIM','RGB_PSNR') {
    $report = if ($key -eq 'Luma_SSIM') { 'matched.csv' } else { 'matched-psnr.csv' }
    foreach ($fast in $rows | Where-Object { $_.Encoder -eq 'fast' }) {
        $controls = $rows | Where-Object { $_.Scene -eq $fast.Scene -and $_.Encoder -like 'libaom-*' } | Sort-Object { [double]$_.$key }
        $lower = $controls | Where-Object { [double]$_.$key -le [double]$fast.$key } | Select-Object -Last 1
        $upper = $controls | Where-Object { [double]$_.$key -ge [double]$fast.$key } | Select-Object -First 1
        if (!$lower -or !$upper) { Write-Warning "No $key bracket for $($fast.Scene)"; continue }
        $span = [double]$upper.$key - [double]$lower.$key
        $weight = if ($span -eq 0) { 0 } else { ([double]$fast.$key - [double]$lower.$key) / $span }
        $result = [ordered]@{Scene=$fast.Scene; Lower=$lower.Encoder; Upper=$upper.Encoder}
        foreach ($metric in 'Bytes','Luma_SSIM','RGB_PSNR','DetailMSE','DetailEnergyRatio') {
            $result["Fast$metric"] = [double]$fast.$metric
            $result["EstimatedLibaom$metric"] = [math]::Round([double]$lower.$metric + $weight * ([double]$upper.$metric - [double]$lower.$metric), 5)
        }
        [pscustomobject]$result | Export-Csv -NoTypeInformation -Append -LiteralPath (Join-Path $dir $report)
    }
}
Get-Content $csv
