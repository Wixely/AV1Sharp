param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Avifenc,
    [Parameter(Mandatory)][string]$Avifdec,
    [Parameter(Mandatory)][string]$Output,
    [switch]$IncludeLarge,
    [switch]$IncludeProfileBoundary,
    [string]$Aomenc = 'aomenc',
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$avifencPath = (Get-Command $Avifenc -ErrorAction Stop).Source
$avifdecPath = (Get-Command $Avifdec -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$root = (New-Item -ItemType Directory -Path $Output).FullName
$commands = New-Object 'System.Collections.Generic.List[object]'

function Invoke-Checked([string]$Tool, [string[]]$Arguments) {
    $commands.Add([ordered]@{ Tool = (Split-Path $Tool -Leaf); Arguments = $Arguments })
    $result = & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $Tool -Leaf) exited with code $LASTEXITCODE." }
    return $result
}

function Get-PlaneHash([string]$Path, [string]$Format, [string]$Codec = '', [int]$Track = 0) {
    $args = @('-nostdin','-v','error')
    if ($Codec) { $args += @('-c:v',$Codec) }
    Invoke-Checked $ffmpeg ($args + @('-i',$Path,'-map',"0:v:$Track",'-fps_mode','passthrough',
        '-pix_fmt',$Format,'-f','hash','-hash','sha256','-'))
}

$pattern = Join-Path $root 'sixteen-bit.png'
$transform = Join-Path $root 'sample-transform.avif'
$decoded = Join-Path $root 'sixteen-bit-decoded.png'
$filter = 'nullsrc=s=32x24,format=gbrap16le,geq=r=2000+700*X+55*Y:g=9000+90*X+400*Y:b=30000-400*X+100*Y:a=14000+510*X+818*Y'
Invoke-Checked $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i',$filter,'-frames:v','1','-pix_fmt','rgba64be','-update','1',$pattern)
Invoke-Checked $avifencPath @('--codec','aom','--jobs','1','--speed','8','--lossless','--depth','8,8',$pattern,$transform) |
    Set-Content -LiteralPath (Join-Path $root 'sample-transform-encode.log') -Encoding UTF8
Invoke-Checked $avifdecPath @('--sato','--depth','16',$transform,$decoded) |
    Set-Content -LiteralPath (Join-Path $root 'sample-transform-decode.log') -Encoding UTF8
$sourceHash = Get-PlaneHash $pattern 'gbrap16le'
$referenceHash = Get-PlaneHash $decoded 'gbrap16le'
$transformResult = Invoke-Checked $managed @('--hash-avif-native-with-alpha',$transform)
if ($sourceHash -ne $referenceHash -or $transformResult -ne "16 bits $sourceHash") {
    throw 'The 16-bit sample transform changed the source colour or alpha planes.'
}

$animation = Join-Path $root 'animated-alpha.avif'
$args = @('--codec','aom','--jobs','1','--speed','8','--lossless','--timescale','120','--repetition-count','2')
$durations = 6, 11, 17
for ($i = 0; $i -lt $durations.Length; $i++) {
    $frame = Join-Path $root "frame-$i.png"
    $filter = "nullsrc=s=64x48,format=gbrap,geq=r=120+14*${i}+X:g=55+Y+5*${i}:b=80+X+Y:a=32+2*X+Y+8*${i}"
    Invoke-Checked $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i',$filter,'-frames:v','1','-pix_fmt','rgba','-update','1',$frame)
    $args += @('--duration',"$($durations[$i])",$frame)
}
$args += $animation
Invoke-Checked $avifencPath $args |
    Set-Content -LiteralPath (Join-Path $root 'animation-encode.log') -Encoding UTF8
$animationInfo = Invoke-Checked $avifdecPath @('--info',$animation)
$animationInfo | Set-Content -LiteralPath (Join-Path $root 'animation-reference-timing.log') -Encoding UTF8
$referenceTiming = foreach ($line in $animationInfo) {
    if ($line -match 'Decoded frame \[\d+\].*\((\d+) timescales\)\].*\((\d+) timescales\)\]') { "$($Matches[1])/$($Matches[2])" }
}
# The current FFmpeg MOV demuxer exposes the two still items before the animation tracks.
$colorHash = Get-PlaneHash $animation 'gbrp' 'libaom-av1' 2
$alphaHash = Get-PlaneHash $animation 'gray' 'libaom-av1' 3
$otherColor = Get-PlaneHash $animation 'gbrp' 'libdav1d' 2
$otherAlpha = Get-PlaneHash $animation 'gray' 'libdav1d' 3
$animationResult = Invoke-Checked $managed @('--hash-avif-sequence',$animation)
if ($colorHash -ne $otherColor -or $alphaHash -ne $otherAlpha -or
    $animationResult[0] -ne "3 frames at 120 ticks/s, repetitions=2, $colorHash" -or
    $animationResult[1] -ne "Alpha $alphaHash" -or
    $animationResult[2] -ne 'Timing: 0/6/1,6/11/0,17/17/0' -or
    ($referenceTiming -join ',') -ne '0/6,6/11,17/17') {
    throw 'Independent AVIF animation changed samples, durations, repetitions or sync positions.'
}

$progressive = Join-Path $root 'progressive-alpha.avif'
$progressiveYuv = Join-Path $root 'progressive-color.y4m'
$progressivePng = Join-Path $root 'progressive-alpha.png'
Invoke-Checked $avifencPath @('--codec','aom','--jobs','1','--speed','8','--progressive','--qcolor','70',
    (Join-Path $root 'frame-0.png'),$progressive) |
    Set-Content -LiteralPath (Join-Path $root 'progressive-encode.log') -Encoding UTF8
Invoke-Checked $avifdecPath @('--progressive','--index','1',$progressive,$progressiveYuv) | Out-Null
Invoke-Checked $avifdecPath @('--progressive','--index','1',$progressive,$progressivePng) | Out-Null
$progressiveColor = Get-PlaneHash $progressiveYuv 'yuv444p'
$progressiveAlpha = Invoke-Checked $ffmpeg @('-nostdin','-v','error','-i',$progressivePng,'-vf','alphaextract',
    '-pix_fmt','gray','-f','hash','-hash','sha256','-')
$highestLayer = Invoke-Checked $managed @('--hash-avif-layer',$progressive,'1')
$defaultLayer = Invoke-Checked $managed @('--hash-avif-layer',$progressive,'default')
$baseLayer = Invoke-Checked $managed @('--hash-avif-layer',$progressive,'0')
if ($highestLayer[0] -ne "64x48 $progressiveColor" -or $highestLayer[1] -ne "Alpha $progressiveAlpha" -or
    ($highestLayer -join ',') -ne ($defaultLayer -join ',') -or $baseLayer[0] -notlike '32x24 SHA256=*' -or
    $baseLayer[1] -notlike 'Alpha SHA256=*') {
    throw 'Progressive AVIF layer selection changed the coded dimensions, colour or alpha.'
}

$largeCase = if ($IncludeLarge) {
    $largeSource = Join-Path $root 'large-source.y4m'
    $largeAnimation = Join-Path $root 'large-main10-animation.avif'
    Invoke-Checked $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i','testsrc2=s=960x544:r=30',
        '-frames:v','6','-pix_fmt','yuv420p10le','-strict','-1','-f','yuv4mpegpipe',$largeSource)
    Invoke-Checked $avifencPath @('--codec','aom','--jobs','1','--speed','8','--qcolor','60','--keyframe','3',
        '--tilerowslog2','1','--tilecolslog2','1','--repetition-count','2',$largeSource,$largeAnimation) |
        Set-Content -LiteralPath (Join-Path $root 'large-animation-encode.log') -Encoding UTF8
    $aomHash = Get-PlaneHash $largeAnimation 'yuv420p10le' 'libaom-av1' 1
    $dav1dHash = Get-PlaneHash $largeAnimation 'yuv420p10le' 'libdav1d' 1
    $largeResult = Invoke-Checked $managed @('--hash-avif-sequence-large',$largeAnimation,'960','544')
    if ($aomHash -ne $dav1dHash -or $largeResult[0] -ne "6 frames at 30 ticks/s, repetitions=2, $aomHash" -or
        $largeResult[1] -ne 'Timing: 0/1/1,1/1/0,2/1/0,3/1/1,4/1/0,5/1/0') {
        throw 'The larger AVIF animation changed samples or timing.'
    }
    $budgetSource = Join-Path $root 'budget-source.y4m'
    $budgetAnimation = Join-Path $root 'budget-main10-animation.avif'
    Invoke-Checked $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i','color=gray:s=960x544:r=30',
        '-frames:v','86','-pix_fmt','yuv420p10le','-strict','-1','-f','yuv4mpegpipe',$budgetSource)
    Invoke-Checked $avifencPath @('--codec','aom','--jobs','1','--speed','9','--qcolor','60',$budgetSource,$budgetAnimation) |
        Set-Content -LiteralPath (Join-Path $root 'budget-animation-encode.log') -Encoding UTF8
    foreach ($attempt in @(
        @{ Name='default'; Arguments=@('--hash-avif-sequence',$largeAnimation); Error='exceeds the\s+configured dimensions' },
        @{ Name='width'; Arguments=@('--hash-avif-sequence-large',$largeAnimation,'959','544'); Error='exceeds the\s+configured dimensions' },
        @{ Name='budget'; Arguments=@('--hash-avif-sequence-large',$budgetAnimation,'960','544'); Error='decoded-byte\s+budget' }
    )) {
        $rejectionLog = Join-Path $root "large-limit-$($attempt.Name).log"
        $attemptArguments = $attempt.Arguments
        $ErrorActionPreference = 'Continue'
        try {
            $null = & $managed @attemptArguments 2>$rejectionLog
            if (!$LASTEXITCODE -or (Get-Content -LiteralPath $rejectionLog -Raw) -notmatch $attempt.Error) {
                throw "The larger AVIF animation did not reject its $($attempt.Name) limit."
            }
        } finally { $ErrorActionPreference = 'Stop' }
    }
    $streamed = Invoke-Checked $managed @('--hash-avif-sequence-stream',$budgetAnimation,'960','544')
    $budgetHash = Get-PlaneHash $budgetAnimation 'yuv420p10le' 'libdav1d' 1
    if ($streamed[0] -notlike "86 frames at 30 ticks/s,*$budgetHash" -or
        $budgetHash -ne (Get-PlaneHash $budgetAnimation 'yuv420p10le' 'libaom-av1' 1)) {
        throw 'Streaming the larger AVIF animation changed samples or picture count.'
    }
    [ordered]@{
        Name = '960x544 Main 10 animation with four tiles'
        SHA256 = (Get-FileHash -LiteralPath $largeAnimation).Hash
        Color = $aomHash
        Timing = $largeResult[1]
        Repetitions = 2
        DimensionRejections = @('Default','959x544')
        BudgetFixtureSHA256 = (Get-FileHash -LiteralPath $budgetAnimation).Hash
        BudgetFixtureDecodedBytes = 960 * 544 * 3 * 86
        BudgetFixtureStreamedColor = $budgetHash
    }
}

$boundaryCase = if ($IncludeProfileBoundary) {
    $aomencPath = (Get-Command $Aomenc -ErrorAction Stop).Source
    $wideSource = Join-Path $root 'wide-high10-level51.y4m'
    $wideIvf = Join-Path $root 'wide-high10-level51.ivf'
    $wideAnimation = Join-Path $root 'wide-high10-level51.avif'
    Invoke-Checked $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i','testsrc2=size=8192x1088:rate=60',
        '-frames:v','2','-pix_fmt','yuv444p10le','-strict','-1','-f','yuv4mpegpipe',$wideSource)
    $encode = @('--profile=1','--i444','--input-bit-depth=10','--bit-depth=10','--fps=60/1',
        '--timing-info=constant','--tile-columns=1','--limit=2','--lag-in-frames=0','--cq-level=35','--end-usage=q',
        '--cpu-used=8','--target-seq-level-idx=13','--strict-level-conformance=1','--passes=1','--threads=3',
        '--ivf',"--output=$wideIvf",$wideSource)
    $commands.Add([ordered]@{ Tool = (Split-Path $aomencPath -Leaf); Arguments = $encode })
    $ErrorActionPreference = 'Continue'
    try {
        & $aomencPath @encode *> (Join-Path $root 'wide-high10-level51-encode.log')
        if ($LASTEXITCODE) { throw 'Strict High level 5.1 encoding failed.' }
    } finally { $ErrorActionPreference = 'Stop' }
    Invoke-Checked $ffmpeg @('-nostdin','-v','error','-n','-i',$wideIvf,'-c','copy','-movie_timescale','60',$wideAnimation)
    $reference = Get-PlaneHash $wideAnimation 'yuv444p10le' 'libdav1d' 1
    $seek = @(Invoke-Checked $managed @('--hash-avif-sequence-large',$wideAnimation,'8192','1088'))
    $streamed = @(Invoke-Checked $managed @('--hash-avif-sequence-stream',$wideAnimation,'8192','1088'))
    if ($seek[0] -notmatch '^2 frames at (\d+) ticks/s, repetitions=infinite, SHA256=[0-9a-f]{64}$') {
        throw 'The profile-boundary AVIF sequence changed its time base or repetition.'
    }
    $step = [int]$Matches[1] / 60
    if ($reference -ne (Get-PlaneHash $wideAnimation 'yuv444p10le' 'libaom-av1' 1) -or
        $seek[0] -notlike "*$reference" -or $seek[1] -ne "Timing: 0/$step/1,$step/$step/0" -or
        ($seek -join ',') -ne ($streamed -join ',')) {
        throw 'The profile-boundary AVIF sequence changed samples or timing.'
    }
    [ordered]@{
        Name = '8192x1088 High 10 animation at 60 fps'
        SHA256 = (Get-FileHash -LiteralPath $wideAnimation).Hash
        AomencSHA256 = (Get-FileHash -LiteralPath $aomencPath).Hash
        Color = $reference
        Timing = $seek[1]
    }
}

[ordered]@{
    SourceRights = 'Generated FFmpeg patterns'
    Tools = @(foreach ($tool in $managed,$avifencPath,$avifdecPath,$ffmpeg) {
        [ordered]@{ Name = (Split-Path $tool -Leaf); SHA256 = (Get-FileHash -LiteralPath $tool).Hash }
    })
    Commands = $commands.ToArray()
    Cases = @(
        [ordered]@{ Name = '16-bit RGBA sample transform'; SHA256 = (Get-FileHash -LiteralPath $transform).Hash; Planes = $sourceHash }
        [ordered]@{ Name = 'Variable-duration animation with alpha'; SHA256 = (Get-FileHash -LiteralPath $animation).Hash
            Color = $colorHash; Alpha = $alphaHash; Timing = $animationResult[2]; Repetitions = 2 }
        [ordered]@{ Name = 'Progressive AVIF with alpha'; SHA256 = (Get-FileHash -LiteralPath $progressive).Hash
            Base = $baseLayer; Highest = $highestLayer }
        if ($largeCase) { $largeCase }
        if ($boundaryCase) { $boundaryCase }
    )
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $root 'fixtures.json') -Encoding UTF8
$transformResult
$animationResult
$highestLayer
$baseLayer
