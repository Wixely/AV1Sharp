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
$commandProject = Join-Path $repoRoot 'src\AV1Sharp.Cli\AV1Sharp.Cli.csproj'
$decoder = (Get-Command $FfmpegPath -ErrorAction Stop).Source
if ($NativeAot) {
    $publish = Join-Path $output 'native'
    $originalPath = $env:Path
    try {
        $env:Path = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$originalPath"
        foreach ($target in @($commandProject, $project)) {
            & dotnet publish $target -c Release -r win-x64 -p:PublishAot=true -p:NuGetLockFilePath=obj/native.lock.json -o $publish --nologo
            if ($LASTEXITCODE -ne 0) { throw "NativeAOT publish failed for $target." }
        }
    } finally {
        $env:Path = $originalPath
    }
    $command = Join-Path $publish 'av1sharp.exe'
    & (Join-Path $publish 'AV1Sharp.Checks.exe') (Join-Path $output 'generated-native') $decoder
    if ($LASTEXITCODE -ne 0) { throw 'NativeAOT palette checks failed.' }
    & (Join-Path $publish 'AV1Sharp.Checks.exe') (Join-Path $output 'transforms-native') $decoder --transforms
} else {
    & dotnet build $commandProject -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'CLI build failed.' }
    $command = Join-Path (Split-Path -Parent $commandProject) 'bin\Release\net10.0\AV1Sharp.Cli.exe'
    & dotnet run --project $project -c Release -- (Join-Path $output 'generated') $decoder
    if ($LASTEXITCODE -ne 0) { throw 'Palette checks failed.' }
    & dotnet run --project $project -c Release --no-build -- (Join-Path $output 'transforms') $decoder --transforms
}
if ($LASTEXITCODE -ne 0) { throw 'Managed AVIF checks failed.' }
$checks = if ($NativeAot) { Join-Path $publish 'AV1Sharp.Checks.exe' }
    else { Join-Path (Split-Path -Parent $project) 'bin\Release\net10.0\AV1Sharp.Checks.exe' }
& $checks --cli-checks $command $decoder
if ($LASTEXITCODE -ne 0) { throw 'CLI checks failed.' }
$cliRoot = Join-Path $output ('cli-' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $cliRoot | Out-Null
Push-Location -LiteralPath $cliRoot
try {
    foreach ($arguments in @(@('--unknown', $decoder), @('--hash-av1-elementary', $decoder),
                             @('fixtures', $decoder, '--verify-directory'))) {
        $ErrorActionPreference = 'Continue'
        & $checks @arguments 2>$null
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE -ne 2 -or (Get-ChildItem -Force)) {
            throw "Invalid arguments must return 2 without creating files or directories: $arguments"
        }
    }
}
finally {
    Pop-Location
}
if ($NativeAot) {
    & (Join-Path $publish 'AV1Sharp.Checks.exe') --video-checks (Join-Path $output 'video-native') $decoder
} else {
    & dotnet run --project $project -c Release --no-build -- --video-checks (Join-Path $output 'video-checks') $decoder
}
if ($LASTEXITCODE -ne 0) { throw 'Managed AV1 video checks failed.' }
if ($MutationChecks) {
    $transforms = Join-Path $output $(if ($NativeAot) { 'transforms-native' } else { 'transforms' })
    $videos = Join-Path $output $(if ($NativeAot) { 'video-native' } else { 'video-checks' })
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
