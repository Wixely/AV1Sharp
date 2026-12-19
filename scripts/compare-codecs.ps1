param(
    [Parameter(Mandatory)][string]$Av1Sharp,
    [Parameter(Mandatory)][string]$CameraDirectory,
    [Parameter(Mandatory)][string]$Output,
    [string]$H264Sharp,
    [ValidateSet('flood120','lava120','river120','summit120')]
    [string[]]$Scenes = @('flood120','lava120','river120','summit120'),
    [ValidateRange(1,9)][int]$Runs = 3
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$encoder = (Resolve-Path -LiteralPath $Av1Sharp).Path
if ($H264Sharp) { $sibling = (Resolve-Path -LiteralPath $H264Sharp).Path }
$ffmpeg = (Get-Command ffmpeg -CommandType Application).Source
$ffprobe = (Get-Command ffprobe -CommandType Application).Source
$hashes = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'camera-hashes.psd1')
$camera = (Resolve-Path -LiteralPath $CameraDirectory).Path
if (!$Scenes.Count -or @($Scenes | Sort-Object -Unique).Count -ne $Scenes.Count) {
    throw 'Select each scene once.'
}
foreach ($scene in $Scenes) {
    if ((Get-FileHash -LiteralPath (Join-Path $camera "$scene.yuv")).Hash -ne $hashes[$scene]) {
        throw "Unexpected source for $scene."
    }
}
$dir = (New-Item -ItemType Directory -Path $Output).FullName
$raw = @('-f','rawvideo','-s','416x256','-pix_fmt','yuv420p','-framerate','30','-i')
$frameBytes = 416 * 256 * 3 / 2
$settings = @(
    @{ Name='AV1Sharp'; Extension='ivf'; Q=70 }
    @{ Name='libaom-av1'; Extension='ivf'; Q=32; Step=6; Max=63; Options=@('-cpu-used','8','-b:v','0') }
    @{ Name='libsvtav1'; Extension='ivf'; Q=34; Step=6; Max=63; Options=@('-preset','8','-svtav1-params','lp=1') }
    @{ Name='librav1e'; Extension='ivf'; Q=80; Step=20; Max=255; Options=@('-speed','8') }
    @{ Name='libx264'; Extension='h264'; Q=23; Step=4; Max=51; Options=@('-preset','medium','-sc_threshold','0') }
    @{ Name='libx265'; Extension='hevc'; Q=25; Step=4; Max=51; Options=@('-preset','medium','-x265-params','pools=none:frame-threads=1:scenecut=0') }
)
if ($H264Sharp) { $settings += @{ Name='H264Sharp'; Extension='h264'; Q=24 } }

function Invoke-VideoTool([string]$Tool, [string[]]$Arguments) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $Tool
    $start.WorkingDirectory = $dir
    $start.Arguments = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardError = $true
    $start.RedirectStandardOutput = $true
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $errors = $process.StandardError.ReadToEndAsync()
        $stdout = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        $timer.Stop()
        $log = $errors.GetAwaiter().GetResult()
        if ($process.ExitCode) { throw "$Tool failed with code $($process.ExitCode). $log" }
        @{ Seconds=$timer.Elapsed.TotalSeconds; Log=$log; Text=$stdout }
    } finally { $process.Dispose() }
}

function Measure-CommandRuns([string]$Tool, [string[]]$Options, [string]$File, [int]$Count) {
    $times = for ($i=0; $i -lt $Count; $i++) {
        $path = if ($i -eq 0) { $File } else { "$File.run$i$([IO.Path]::GetExtension($File))" }
        $position = $Options.IndexOf($File)
        if ($position -lt 0) { throw "Missing destination for $File." }
        $Options[$position] = $path
        $result = Invoke-VideoTool $Tool $Options
        $Options[$position] = $File
        $digest = (Get-FileHash -LiteralPath $path).Hash
        if ($i -eq 0) { $expected = $digest }
        elseif ($expected -ne $digest) { throw "Non-repeatable output for $File." }
        $result.Seconds
    }
    $sorted = @($times | Sort-Object)
    $median = ($sorted[[int][math]::Floor(($Count-1)/2)] + $sorted[[int][math]::Floor($Count/2)]) / 2
    $median.ToString('F6', $culture)
}

function Measure-Point($Config, [int]$Q, [int]$Count) {
    $name = $Config.Name
    $stem = "$scene-$name-$Q"
    $file = "$stem.$($Config.Extension)"
    $options = @('encode',$source,$file,'--size','416x256','--frames',120,'--qp',$Q)
    if ($name -eq 'AV1Sharp') {
        $tool = $encoder
        $options += @('--fps',30,'--keyint',120)
    } elseif ($name -eq 'H264Sharp') {
        $tool = $sibling
    } else {
        $tool = $ffmpeg
        $quality = if ($name -eq 'librav1e') { '-qp' } else { '-crf' }
        $options = @('-nostdin','-v','error','-n') + $raw + @($source,'-frames:v',120,'-c:v',$name,'-threads',1,'-g',120) +
            $Config.Options + @($quality,$Q,$file)
    }
    $median = Measure-CommandRuns $tool $options $file $Count
    $packets = (Invoke-VideoTool $ffprobe @('-v','error','-show_packets','-show_entries','packet=size,flags','-of','json',$file)).Text | ConvertFrom-Json
    $keys = @($packets.packets | Where-Object { $_.flags -match 'K' }).Count
    $bytes = ($packets.packets | Measure-Object size -Sum).Sum
    if (!$keys -or !$bytes) { throw "Missing video packets or keyframes in $file." }
    $decoded = "$stem.yuv"
    $decoders = switch ($Config.Extension) {
        'ivf' { 'libdav1d' }
        'h264' { 'h264' }
        'hevc' { 'hevc' }
    }
    if ($name -eq 'AV1Sharp') { $decoders = @('libdav1d','libaom-av1','AV1Sharp') }
    foreach ($decoder in $decoders) {
        $destination = if ($decoder -eq 'libdav1d' -or $name -ne 'AV1Sharp') { $decoded } else { "$stem-$decoder.yuv" }
        $decodeTool = $ffmpeg
        $decodeArgs = @('-v','error','-nostdin','-n','-threads',1,'-c:v',$decoder,'-i',$file,'-fps_mode','passthrough','-pix_fmt','yuv420p','-f','rawvideo')
        if ($decoder -eq 'AV1Sharp') { $decodeTool = $encoder; $decodeArgs = @('decode',$file) }
        $decodeRuns = if ($name -eq 'AV1Sharp') { $Runs } else { 1 }
        $seconds = Measure-CommandRuns $decodeTool ($decodeArgs + $destination) $destination $decodeRuns
        if ((Get-Item $destination).Length -ne $frameBytes * 120) { throw "Wrong picture count for $file." }
        if ($name -eq 'AV1Sharp') {
            if ((Get-FileHash $destination).Hash -ne (Get-FileHash $decoded).Hash) { throw "Decode mismatch for $file." }
            [pscustomobject]@{Scene=$scene;Decoder=$decoder;Frames=120;Runs=$Runs;Seconds=$seconds} |
                Export-Csv decode.csv -Append -NoTypeInformation -Encoding ASCII
        }
    }
    $filters = "[0:v][1:v]psnr=stats_file=$stem-psnr.log;[0:v][1:v]ssim=stats_file=$stem-ssim.log"
    $log = (Invoke-VideoTool $ffmpeg (@('-nostdin','-hide_banner') + $raw + $source + $raw + $decoded +
        @('-filter_complex',$filters,'-f','null','-'))).Log
    $psnr = [regex]::Match($log,'average:([\d.]+)').Groups[1].Value
    $ssim = [regex]::Match($log,'SSIM Y:([\d.]+)').Groups[1].Value
    if (!$psnr -or !$ssim -or @(Get-Content "$stem-psnr.log").Count -ne 120 -or @(Get-Content "$stem-ssim.log").Count -ne 120) {
        throw "Failed to measure all pictures for $file."
    }
    $row = [pscustomobject]@{Scene=$scene;Encoder=$name;Q=$Q;Frames=120;Keyframes=$keys;Bytes=$bytes;PSNR=$psnr;SSIM=$ssim;Runs=$Count;Seconds=$median}
    $row | Export-Csv scores.csv -Append -NoTypeInformation -Encoding ASCII
    Write-Host "$stem $bytes bytes $psnr dB $ssim SSIM"
    $row
}

Push-Location -LiteralPath $dir
try {
    foreach ($scene in $Scenes) {
        $source = Join-Path $camera "$scene.yuv"
        foreach ($config in $settings) {
            $center = Measure-Point $config $config.Q $Runs
            if ($config.Name -eq 'AV1Sharp') { $target = $center; continue }
            # H264Sharp's flood scores fell at lower QPs. Only report its measured point.
            if ($config.Name -eq 'H264Sharp') { continue }
            foreach ($direction in -1,1) {
                $point = $center
                while (([double]$point.PSNR - [double]$target.PSNR) * $direction -gt 0 -or
                       ([double]$point.SSIM - [double]$target.SSIM) * $direction -gt 0) {
                    $next = [math]::Max(1,[math]::Min([int]$config.Max, $point.Q + $direction * $config.Step))
                    if ($next -eq $point.Q) { throw "No quality bracket for $scene $($config.Name)." }
                    $point = Measure-Point $config $next 1
                }
            }
        }
    }
} finally { Pop-Location }
