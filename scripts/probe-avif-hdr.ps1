param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Avifenc,
    [Parameter(Mandatory)][string]$AvifGainMapUtil,
    [Parameter(Mandatory)][string]$Output,
    [string]$FfmpegPath = 'ffmpeg',
    [ValidateSet(9,12)][int]$AlternatePrimaries = 9
)

$ErrorActionPreference = 'Stop'
$directory = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$avifencPath = (Get-Command $Avifenc -ErrorAction Stop).Source
$gainTool = (Get-Command $AvifGainMapUtil -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$commands = [ordered]@{}

function Invoke-Checked([string]$Name, [string]$Tool, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    $commands[$Name] = @{ Tool = Split-Path $Tool -Leaf; Arguments = $Arguments }
    $log = Join-Path $directory "$Name.log"
    $result = & $Tool @Arguments 2>$log
    if ($LASTEXITCODE) { throw "$Name failed with code $LASTEXITCODE. See $log." }
    return $result
}

function Get-PqCode12([double]$RelativeLinear) {
    $power = [Math]::Pow([Math]::Max(0.0, $RelativeLinear) * 203.0 / 10000.0, 2610.0 / 16384.0)
    4095 * [Math]::Pow((3424.0 / 4096.0 + 2413.0 / 128.0 * $power) / (1 + 2392.0 / 128.0 * $power), 2523.0 / 32.0)
}

$size = 32
$pixels = $size * $size
$source = Join-Path $directory 'ramp.y4m'
$pq = Join-Path $directory 'pq.avif'
$sdr = Join-Path $directory 'sdr.avif'
$managedLinear = Join-Path $directory 'managed.rgbf32'
$referenceLinear = Join-Path $directory 'reference.gbrpf32'
Invoke-Checked source $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i',
    'nullsrc=s=32x32,format=yuv444p10le,geq=lum=33*X:cb=512:cr=512,setparams=range=full',
    '-frames:v','1','-pix_fmt','yuv444p10le','-strict','-1','-f','yuv4mpegpipe',$source) | Out-Null
$encode = @('--codec','aom','--jobs','1','--speed','8','--qcolor','100','--range','full')
Invoke-Checked pq $avifencPath ($encode + @('--cicp','9/16/9','--clli','1000,400',$source,$pq)) | Out-Null
Invoke-Checked sdr $avifencPath ($encode + @('--cicp','9/13/9',$source,$sdr)) | Out-Null
$info = Invoke-Checked managed-pq $managed @('--export-avif-linear-rgb',$pq,$managedLinear)
if ($info -notmatch '32x32, primaries 9, CandelasPerSquareMetre' -or
    $info -notmatch 'MaximumContentLightLevel = 1000.*MaximumFrameAverageLightLevel = 400') {
    throw "Unexpected managed PQ metadata. $info"
}
Invoke-Checked reference-pq $ffmpeg @('-nostdin','-v','error','-i',$pq,'-frames:v','1','-vf',
    'zscale=matrixin=2020_ncl:transferin=smpte2084:rangein=full:transfer=linear:npl=10000:matrix=gbr,format=gbrpf32le',
    '-pix_fmt','gbrpf32le','-f','rawvideo',$referenceLinear) | Out-Null
$actual = [IO.File]::ReadAllBytes($managedLinear)
$expected = [IO.File]::ReadAllBytes($referenceLinear)
if ($actual.Length -ne 12 * $pixels -or $expected.Length -ne $actual.Length) { throw 'Unexpected linear ramp dimensions.' }
$maximumAbsolute = 0.0
$maximumRelative = 0.0
for ($i = 0; $i -lt $pixels; $i++) {
    for ($component = 0; $component -lt 3; $component++) {
        $referenceComponent = ($component + 2) % 3
        $target = [BitConverter]::ToSingle($expected, 4 * ($referenceComponent * $pixels + $i)) * 10000.0
        $value = [BitConverter]::ToSingle($actual, 4 * (3 * $i + $component))
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw 'Non-finite managed PQ sample.' }
        $difference = [Math]::Abs($value - $target)
        $maximumAbsolute = [Math]::Max($maximumAbsolute, $difference)
        $maximumRelative = [Math]::Max($maximumRelative, $difference / [Math]::Max(1, $target))
    }
}
if ($maximumRelative -gt 0.00015) { throw "PQ sample difference exceeds 0.015% relative error. $maximumRelative" }

$gain = Join-Path $directory 'original-gain.avif'
$reencoded = Join-Path $directory 'managed-gain.avif'
Invoke-Checked combine $gainTool @('combine',$sdr,$pq,$gain,'--downscaling','2','--speed','8','--jobs','1','--qgain-map','100') | Out-Null
Invoke-Checked roundtrip $managed @('--roundtrip-avif-gain-map',$gain,$reencoded) | Out-Null
$originalMetadata = @(Invoke-Checked original-metadata $gainTool @('printmetadata',$gain)) -join "`n"
$managedMetadata = @(Invoke-Checked managed-metadata $gainTool @('printmetadata',$reencoded)) -join "`n"
if (!$originalMetadata -or $originalMetadata -ne $managedMetadata) { throw 'Gain map metadata changed during encoding.' }
$gainHashes = [ordered]@{}
foreach ($name in 'original','managed') {
    $gainInput = if ($name -eq 'original') { $gain } else { $reencoded }
    $extracted = Join-Path $directory "$name-extracted.avif"
    Invoke-Checked "$name-extract" $gainTool @('extractgainmap',$gainInput,$extracted,'--qcolor','100','--speed','8','--jobs','1') | Out-Null
    foreach ($codec in 'libaom-av1','libdav1d') {
        $gainHashes["$name-$codec"] = Invoke-Checked "$name-$codec" $ffmpeg @('-nostdin','-v','error','-c:v',$codec,'-i',$extracted,
            '-frames:v','1','-f','hash','-hash','sha256','-')
    }
}
if (@($gainHashes.Values | Select-Object -Unique).Count -ne 1) { throw 'Independent decodes disagree on the gain samples.' }
$inspection = @(Invoke-Checked managed-gain-inspect $managed @('--inspect-avif-gain-map',$reencoded))
if ($inspection[0] -notlike "*$($gainHashes.Values | Select-Object -First 1)") { throw 'Managed gain samples differ from libavif.' }

$color = Join-Path $directory 'color.y4m'
$baseColor = Join-Path $directory 'base-bt709.avif'
$alternateColor = Join-Path $directory "alternate-primaries-$AlternatePrimaries.avif"
$mixed = Join-Path $directory 'mixed-primaries.avif'
$swapped = Join-Path $directory 'mixed-primaries-swapped.avif'
Invoke-Checked source-color $ffmpeg @('-nostdin','-v','error','-f','lavfi','-i',
    'nullsrc=s=32x32,format=yuv444p10le,geq=lum=261+6*X+5*Y:cb=409+5*Y:cr=560-3*X',
    '-frames:v','1','-strict','-1','-f','yuv4mpegpipe',$color) | Out-Null
Invoke-Checked base-color $avifencPath ($encode + @('--cicp','1/13/1',$color,$baseColor)) | Out-Null
$alternateMatrix = if ($AlternatePrimaries -eq 9) { 9 } else { 1 }
Invoke-Checked alternate-color $avifencPath ($encode + @('--cicp',"$AlternatePrimaries/16/$alternateMatrix",$color,$alternateColor)) | Out-Null
Invoke-Checked combine-color $gainTool @('combine',$baseColor,$alternateColor,$mixed,
    '--qgain-map','100','--qcolor','100','--depth-gain-map','12','--jobs','1','--speed','8') | Out-Null
Invoke-Checked swap-color $gainTool @('swapbase',$mixed,$swapped,'--qcolor','100','--jobs','1','--speed','8') | Out-Null
$mixedResults = foreach ($case in @(
    @{Name='alternate-space'; Image=$mixed; UseBase=$false},
    @{Name='base-space'; Image=$swapped; UseBase=$true}
)) {
    $name = $case.Name
    $result = Join-Path $directory "$name.rgbf32"
    $tonemapped = Join-Path $directory "$name-reference.avif"
    $linear = Join-Path $directory "$name-reference.gbrpf32"
    $metadata = @(Invoke-Checked "$name-metadata" $managed @('--inspect-avif-gain-map',$case.Image))
    $baseSetting = if ($case.UseBase) { 'True' } else { 'False' }
    if ($metadata[1] -notmatch "use base colour $baseSetting") { throw "Unexpected application space for $name." }
    $colorInfo = Invoke-Checked "$name-managed" $managed @('--export-avif-gain-linear',$case.Image,'1',$result)
    if ($colorInfo -notmatch "32x32, primaries $AlternatePrimaries, Relative") { throw "Unexpected output colour space for $name." }
    Invoke-Checked "$name-tonemap" $gainTool @('tonemap',$case.Image,$tonemapped,'--headroom','1',
        '--cicp-output',"$AlternatePrimaries/16/0",'--depth','12','--yuv','444','--qcolor','100','--jobs','1','--speed','8') | Out-Null
    Invoke-Checked "$name-linear" $ffmpeg @('-nostdin','-v','error','-i',$tonemapped,'-frames:v','1','-vf',
        'zscale=matrixin=gbr:transferin=smpte2084:rangein=full:transfer=linear:npl=10000:matrix=gbr,format=gbrpf32le',
        '-pix_fmt','gbrpf32le','-f','rawvideo',$linear) | Out-Null
    $candidate = [IO.File]::ReadAllBytes($result)
    $reference = [IO.File]::ReadAllBytes($linear)
    if ($candidate.Length -ne 12 * $pixels -or $reference.Length -ne $candidate.Length) {
        throw "Unexpected native output dimensions for $name."
    }
    $peakError = 0.0
    $peakCodeError = 0.0
    $squaredError = 0.0
    for ($i = 0; $i -lt $pixels; $i++) {
        for ($component = 0; $component -lt 3; $component++) {
            $referenceComponent = ($component + 2) % 3
            $expected = [BitConverter]::ToSingle($reference, 4 * ($referenceComponent * $pixels + $i)) * (10000.0 / 203)
            $sample = [BitConverter]::ToSingle($candidate, 4 * (3 * $i + $component))
            if ([double]::IsNaN($sample) -or [double]::IsInfinity($sample)) { throw "Non-finite sample for $name." }
            $error = [Math]::Abs($sample - $expected)
            $peakError = [Math]::Max($peakError, $error)
            $codeError = [Math]::Abs((Get-PqCode12 $sample) - (Get-PqCode12 $expected))
            $peakCodeError = [Math]::Max($peakCodeError, $codeError)
            $squaredError += $error * $error
        }
    }
    $rmse = [Math]::Sqrt($squaredError / (3 * $pixels))
    if ($peakCodeError -gt 3 -or $rmse -gt 0.001 -or ($AlternatePrimaries -eq 9 -and $peakError -gt 0.005)) {
        throw "Gain map error exceeds tolerance for $name. Peak linear: $peakError. RMS: $rmse. Peak 12-bit PQ codes: $peakCodeError."
    }
    [ordered]@{
        ApplicationSpace = $name
        OutputPrimaries = $AlternatePrimaries
        SourceSHA256 = (Get-FileHash -LiteralPath $case.Image).Hash
        ReferenceSHA256 = (Get-FileHash -LiteralPath $tonemapped).Hash
        MaximumAbsoluteError = $peakError
        MaximumPqCodeError12 = $peakCodeError
        Rmse = $rmse
    }
}

[ordered]@{
    Source = 'Generated full-range 10-bit 4:4:4 grey ramp'
    SourceSHA256 = (Get-FileHash -LiteralPath $source).Hash
    Avifenc = (& $avifencPath --version | Select-Object -First 1)
    AvifencSHA256 = (Get-FileHash -LiteralPath $avifencPath).Hash
    GainToolSHA256 = (Get-FileHash -LiteralPath $gainTool).Hash
    FFmpeg = (& $ffmpeg -version | Select-Object -First 1)
    FFmpegSHA256 = (Get-FileHash -LiteralPath $ffmpeg).Hash
    ManagedSHA256 = (Get-FileHash -LiteralPath $managed).Hash
    PqSHA256 = (Get-FileHash -LiteralPath $pq).Hash
    OriginalGainMapSHA256 = (Get-FileHash -LiteralPath $gain).Hash
    ManagedGainMapSHA256 = (Get-FileHash -LiteralPath $reencoded).Hash
    PqMetadata = $info
    MaxAbsolutePqError = $maximumAbsolute
    MaxRelativePqError = $maximumRelative
    GainMetadata = $managedMetadata
    GainHashes = $gainHashes
    MixedPrimaries = $mixedResults
    Commands = $commands
} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $directory 'fixtures.json') -Encoding UTF8
"PQ maximum absolute error is $maximumAbsolute cd/m2 and maximum relative error is $maximumRelative."
'All gain samples and gain metadata match.'
'Both gain-map application spaces pass the mixed-primaries rendering check.'
