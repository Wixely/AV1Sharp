param(
    [string]$DataRoot = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts'),
    [string]$FfmpegPath = 'ffmpeg',
    [switch]$NativeAot,
    [switch]$MutationChecks
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($DataRoot)
$project = Join-Path $repoRoot 'tests\AV1Sharp.Checks\AV1Sharp.Checks.csproj'
$decoder = (Get-Command $FfmpegPath -ErrorAction Stop).Source
if ($NativeAot) {
    $publish = Join-Path $output 'native'
    & dotnet publish $project -c Release -r win-x64 -p:PublishAot=true -o $publish --nologo
    if ($LASTEXITCODE -ne 0) { throw 'NativeAOT publish failed.' }
    & (Join-Path $publish 'AV1Sharp.Checks.exe') (Join-Path $output 'generated-native') $decoder
    if ($LASTEXITCODE -ne 0) { throw 'NativeAOT palette checks failed.' }
    & (Join-Path $publish 'AV1Sharp.Checks.exe') (Join-Path $output 'transforms-native') $decoder --transforms
} else {
    & dotnet run --project $project -c Release -- (Join-Path $output 'generated') $decoder
    if ($LASTEXITCODE -ne 0) { throw 'Palette checks failed.' }
    & dotnet run --project $project -c Release --no-build -- (Join-Path $output 'transforms') $decoder --transforms
}
if ($LASTEXITCODE -ne 0) { throw 'Managed AVIF checks failed.' }
if ($NativeAot) {
    & (Join-Path $publish 'AV1Sharp.Checks.exe') --video-checks (Join-Path $output 'video-native') $decoder
} else {
    & dotnet run --project $project -c Release --no-build -- --video-checks (Join-Path $output 'video-checks') $decoder
}
if ($LASTEXITCODE -ne 0) { throw 'Managed AV1 video checks failed.' }
if ($MutationChecks) {
    $transforms = Join-Path $output $(if ($NativeAot) { 'transforms-native' } else { 'transforms' })
    $videos = Join-Path $output $(if ($NativeAot) { 'video-native' } else { 'video-checks' })
    $checks = if ($NativeAot) { Join-Path $publish 'AV1Sharp.Checks.exe' }
        else { Join-Path (Split-Path -Parent $project) 'bin\Release\net10.0\AV1Sharp.Checks.exe' }
    $seeds = @(
        'oriented-alpha.avif', 'public-grid.avif', 'lossless-collection.avif',
        'lossless-sequence.avif', 'lossless-yuv444p12le.avif', 'item-relative-extents-True.avif', 'lossless-stereo.avif',
        'compact-sample-sizes-16.avif', 'lossy-native-sequence.avif', 'lossless-overlay.avif' |
            ForEach-Object { Join-Path $transforms $_ }
    )
    $seeds += @(
        'distance-weighted-compound.ivf', 'difference-weighted-compound.ivf', 'aom-delta-loop-filter.ivf', 'mixed-lossless-segments.ivf',
        'delta-loop-filter-components.ivf', 'temporal-segment-map.ivf', 'mixed-lossless-inter-prediction.ivf',
        'short-reference-signalling.ivf', 'managed-lossy-inter-yuv422p12le.ivf' |
            ForEach-Object { Join-Path $videos $_ }
    )
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $checks
    $start.Arguments = '--check-decoder-mutations ' + (($seeds | ForEach-Object { '"' + $_ + '"' }) -join ' ')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.EnvironmentVariables['DOTNET_GCHeapHardLimit'] = '0x10000000'
    $process = [Diagnostics.Process]::Start($start)
    try {
        $mutationOutput = $process.StandardOutput.ReadToEndAsync()
        $mutationErrors = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(120000)) {
            $process.Kill()
            throw 'Decoder mutation checks exceeded two minutes.'
        }
        Write-Output $mutationOutput.GetAwaiter().GetResult().TrimEnd()
        if ($process.ExitCode -ne 0) {
            $details = $mutationErrors.GetAwaiter().GetResult().TrimEnd()
            throw "Decoder mutation checks failed with code $($process.ExitCode). $details"
        }
    } finally { $process.Dispose() }
}
