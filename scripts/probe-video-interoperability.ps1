param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Output,
    [string]$FfmpegPath = 'ffmpeg',
    [switch]$IncludeUhd
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$directory = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$width = 96
$height = 80
$frames = 12
$fps = 30
$inputFile = Join-Path $directory 'generated-motion.yuv'
$generate = @('-nostdin','-v','error','-f','lavfi','-i',"testsrc2=size=${width}x${height}:rate=$fps",
    '-frames:v',$frames,'-pix_fmt','yuv420p','-f','rawvideo',$inputFile)
& $ffmpeg @generate
if ($LASTEXITCODE) { throw 'Fixture input generation failed.' }

$sourceHash = (Get-FileHash -LiteralPath $inputFile).Hash
$ffmpegVersion = (& $ffmpeg -version | Select-Object -First 1)
$ffmpegHash = (Get-FileHash -LiteralPath $ffmpeg).Hash
$managedHash = (Get-FileHash -LiteralPath $managed).Hash
$managedLibrary = Join-Path (Split-Path $managed) 'AV1Sharp.dll'
$managedLibraryHash = if (Test-Path -LiteralPath $managedLibrary) { (Get-FileHash -LiteralPath $managedLibrary).Hash }
$encoders = [ordered]@{
    'libaom-av1' = @('-cpu-used','8','-crf','30','-b:v','0')
    'libsvtav1' = @('-preset','11','-crf','35')
    'librav1e' = @('-speed','9','-qp','100')
}

$results = foreach ($encoder in $encoders.Keys) {
    $stream = Join-Path $directory "$encoder.ivf"
    $encode = @('-nostdin','-v','error','-f','rawvideo','-video_size',"${width}x$height",'-pixel_format','yuv420p',
        '-framerate',$fps,'-i',$inputFile,'-frames:v',$frames,'-c:v',$encoder,'-threads','1','-g','6') +
        $encoders[$encoder] + @('-f','ivf',$stream)
    & $ffmpeg @encode
    if ($LASTEXITCODE) { throw "Fixture generation failed with $encoder." }

    $planeHash = $null
    $firstKeyframeHash = $null
    $decodeCommands = [ordered]@{}
    foreach ($reference in 'libdav1d','libaom-av1') {
        $decode = @('-nostdin','-v','error','-c:v',$reference,'-threads','1','-i',$stream,
            '-map','0:v:0','-threads','1','-f','rawvideo','-pix_fmt','yuv420p')
        $referencePlanes = Join-Path $directory "$encoder-$reference.yuv"
        & $ffmpeg @decode $referencePlanes
        if ($LASTEXITCODE -or (Get-Item -LiteralPath $referencePlanes).Length -ne $width * $height * 3 / 2 * $frames) {
            throw "Reference decode failed for $encoder with $reference."
        }
        $hash = (Get-FileHash -LiteralPath $referencePlanes).Hash
        if ($planeHash -and $hash -ne $planeHash) { throw "Reference decoders disagreed for $encoder." }
        $planeHash = $hash
        $frameSize = [int]($width * $height * 3 / 2)
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            $firstKeyframeHash = [BitConverter]::ToString($sha.ComputeHash(
                [IO.File]::ReadAllBytes($referencePlanes), 0, $frameSize)).Replace('-', '')
        } finally {
            $sha.Dispose()
        }
        $decodeCommands[$reference] = $decode + @($referencePlanes)
    }

    $log = Join-Path $directory "$encoder-managed.log"
    $keyLog = Join-Path $directory "$encoder-keyframe-managed.log"
    $savedPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $managedPlanes = & $managed --hash-decode $stream 2>$log
        $exitCode = $LASTEXITCODE
        $managedKeyframe = & $managed --hash-first-keyframe $stream 2>$keyLog
        $keyExitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $savedPreference
    }
    $expected = "$frames SHA256=$planeHash"
    $expectedKeyframe = "SHA256=$firstKeyframeHash"
    $keyOutcome = if ($keyExitCode) { 'Rejected' }
        elseif ($managedKeyframe -eq $expectedKeyframe) { 'Pass' }
        else { 'Mismatch' }
    $outcome = if ($exitCode) {
        if (Select-String -LiteralPath $log -Pattern 'System.IO.InvalidDataException:' -Quiet) { 'Rejected' }
        else { 'Decoder failed' }
    } elseif ($managedPlanes -eq $expected) { 'Pass' }
      else { 'Mismatch' }
    [pscustomobject]@{
        Requirement = 'Read independent Main profile 8-bit 4:2:0 IVF'
        Profile = 'Main'
        BitDepth = 8
        Sampling = '4:2:0'
        Width = $width
        Height = $height
        Frames = $frames
        FramesPerSecond = $fps
        Encoder = $encoder
        ToolVersion = $ffmpegVersion
        ToolSHA256 = $ffmpegHash
        Source = 'FFmpeg testsrc2 generated for this fixture'
        SourceRights = 'Generated test pattern'
        SourceSHA256 = $sourceHash
        GenerateSource = $generate
        Encode = $encode
        ReferenceDecode = $decodeCommands
        FixtureSHA256 = (Get-FileHash -LiteralPath $stream).Hash
        Expected = $expected
        ManagedSHA256 = $managedHash
        ManagedLibrarySHA256 = $managedLibraryHash
        ManagedDecode = @('--hash-decode',$stream)
        Actual = $managedPlanes
        DecoderLog = Split-Path $log -Leaf
        ExitCode = $exitCode
        Outcome = $outcome
        ExpectedKeyframe = $expectedKeyframe
        ManagedKeyframeDecode = @('--hash-first-keyframe',$stream)
        ActualKeyframe = $managedKeyframe
        KeyframeLog = Split-Path $keyLog -Leaf
        KeyframeExitCode = $keyExitCode
        KeyframeOutcome = $keyOutcome
    }
}
$results | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $directory 'fixtures.json') -Encoding UTF8
$results | Format-Table Encoder,KeyframeOutcome,Outcome,ExitCode -AutoSize
if (@($results | Where-Object { $_.KeyframeOutcome -ne 'Pass' -or $_.Outcome -ne 'Pass' }).Count -ne 0) {
    throw 'An independent video fixture failed its current expectation.'
}

if ($IncludeUhd) {
    $stream = Join-Path $directory 'aom-uhd-main10.ivf'
    $encode = @('-nostdin','-v','error','-f','lavfi','-i','testsrc2=size=3840x2160:rate=30,format=yuv420p10le',
        '-frames:v','4','-c:v','libaom-av1','-cpu-used','8','-crf','38','-b:v','0','-threads','1',
        '-g','4','-lag-in-frames','0','-tiles','2x2','-f','ivf',$stream)
    & $ffmpeg @encode
    if ($LASTEXITCODE) { throw 'UHD fixture generation failed.' }
    $reference = [ordered]@{}
    $commands = [ordered]@{}
    foreach ($codec in 'libdav1d','libaom-av1') {
        $commands[$codec] = @('-nostdin','-v','error','-threads','1','-c:v',$codec,'-i',$stream,
            '-map','0:v:0','-threads','1','-pix_fmt','yuv420p10le','-f','hash','-hash','sha256','-')
        $reference[$codec] = & $ffmpeg @($commands[$codec])
        if ($LASTEXITCODE -or !$reference[$codec]) { throw "UHD reference decode failed with $codec." }
    }
    if ($reference['libdav1d'] -ne $reference['libaom-av1']) { throw 'UHD reference planes differ.' }
    $expected = "4 $($reference['libaom-av1'])"
    $actual = [ordered]@{}
    foreach ($mode in '--hash-native-video-large','--hash-scalable-video-large') {
        $actual[$mode] = @(& $managed $mode $stream 3840 2160)
        if ($LASTEXITCODE -or $actual[$mode][0] -ne $expected) { throw "UHD decode failed with $mode." }
    }
    $savedPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $null = & $managed --hash-native-video $stream 2>(Join-Path $directory 'aom-uhd-default-limit.log')
        if (!$LASTEXITCODE) { throw 'The default IVF size limit accepted the UHD stream.' }
        $null = & $managed --hash-native-video-large $stream 3839 2160 2>(Join-Path $directory 'aom-uhd-tight-limit.log')
        if (!$LASTEXITCODE) { throw 'The explicit IVF size limit accepted an over-width stream.' }
    } finally { $ErrorActionPreference = $savedPreference }
    [ordered]@{
        Requirement = 'Read UHD Main 10 tiled inter pictures with explicit size limits'
        Width = 3840; Height = 2160; BitDepth = 10; Frames = 4; Sampling = '4:2:0'; Profile = 'Main'
        Source = 'FFmpeg testsrc2 generated for this fixture'
        SourceRights = 'Generated test pattern'
        Encoder = $ffmpegVersion
        EncoderSHA256 = $ffmpegHash
        ManagedSHA256 = $managedHash
        ManagedLibrarySHA256 = $managedLibraryHash
        FixtureSHA256 = (Get-FileHash -LiteralPath $stream).Hash
        Encode = $encode
        ReferenceDecode = $commands
        Expected = $expected
        ManagedDecode = $actual
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $directory 'uhd-fixture.json') -Encoding UTF8
    "UHD Main 10 tiled stream matched both references. $expected"
}
