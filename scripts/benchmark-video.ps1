param(
    [Parameter(Mandatory)][string]$Encoder,
    [Parameter(Mandatory)][string]$Output,
    [string]$CameraDirectory,
    [string]$SourceManifest,
    [int[]]$Quantizers = @(40,55,70,90),
    [string[]]$Scenes = @('motion','still','pan','detail','cut','shapes'),
    [ValidateRange(1,100)][int]$Runs = 1,
    [string]$Size = '320x240',
    [ValidateSet(1,2)][int]$References = 1,
    [ValidateRange(0,10000)][int]$ReferenceRetain = 0,
    [ValidateRange(0,16)][int]$BufferedGroup = 0,
    [ValidateRange(0,16)][int]$AdaptiveLookahead = 0,
    [switch]$TextureLookahead,
    [switch]$CompareLookahead,
    [switch]$CompareMixedLookahead,
    [switch]$TuneLookaheadQuantizer,
    [ValidateRange(1,8)][int]$ParallelGops = 1,
    [switch]$RetainAnchors,
    [switch]$RollingLeafReferences,
    [ValidateRange(-63,63)][int]$BufferedReferenceQuantizerDelta,
    [switch]$HierarchicalAnchors,
    [ValidateRange(-63,63)][int]$AnchorQuantizerDelta = 0,
    [ValidateRange(-63,63)][int]$AlternateAnchorDelta,
    [ValidateRange(0,32)][int]$AnchorNoiseFilter = 0,
    [ValidateRange(0,50)][int]$AnchorDisplayTolerance = 0,
    [ValidateRange(4,16)][int]$LeafReferenceSpan,
    [ValidateRange(-63,63)][int]$KeyQuantizerDelta = 0,
    [ValidateRange(0,32)][int]$KeyAdaptiveQuantization = 0,
    [ValidateRange(0,32)][int]$InterAdaptiveQuantization = 0,
    [ValidateRange(0,32)][int]$AnchorAdaptiveQuantization = 0,
    [switch]$AnchorReuseLookahead,
    [switch]$RefineHiddenAnchors,
    [switch]$ReuseBufferedPictures,
    [ValidateRange(0,45)][int]$BufferedPictureLoss,
    [switch]$AlignBufferedGroups,
    [ValidateRange(0,8)][int]$MotionAnchorFilter = 0,
    [switch]$CompoundSkip,
    [ValidateRange(0,6)][int]$CompoundResidual = 0,
    [switch]$SingleLocal,
    [switch]$WideLocalMotion,
    [switch]$ExtendedLocalMotion,
    [switch]$FarLocalMotion,
    [switch]$RateDistortionSkip,
    [switch]$IntraBlockRefresh,
    [switch]$RefineRegularMotion,
    [switch]$EighthPel,
    [switch]$RefineLargeMotion,
    [switch]$FullResolutionMotionCost,
    [switch]$WiderFineMotionSearch,
    [ValidateRange(50,100)][int]$InterDeadZone = 70,
    [switch]$TemporalSeeds,
    [switch]$LocalWarp,
    [switch]$OverlapMotion,
    [switch]$GlobalWarp,
    [switch]$CompareLocalWarp,
    [switch]$DirectionalKey,
    [switch]$ExtendedKeySearch,
    [switch]$IntraOnlyRefresh,
    [switch]$FastIntraRefresh,
    [switch]$CadenceQuantization,
    [switch]$SearchBothPartitionReferences,
    [ValidateRange(-63,63)][int]$ChromaDelta = 0,
    [switch]$LocalPartitions,
    [switch]$LargeLocalPartitions,
    [switch]$SkipSuperblocks,
    [switch]$RegularFilter,
    [switch]$AdaptiveFilter,
    [switch]$SampledFilter,
    [switch]$SwitchableFilter,
    [switch]$ReuseRepeats,
    [switch]$ReuseSimilarPictures,
    [switch]$ReuseVideoCdfs,
    [switch]$OptimizeInter,
    [switch]$OptimizeInterTails,
    [switch]$OptimizeInterChroma,
    [switch]$AdaptInterCoefficientRates,
    [switch]$DirectionalInter,
    [ValidateRange(-1,63)][int]$DeblockingStrength = 0,
    [ValidateRange(0,63)][int]$ChromaDeblockingStrength = 0,
    [ValidateRange(-2,15)][int]$CdefStrength = 0,
    [ValidateRange(0,15)][int]$ChromaCdefStrength = 0,
    [switch]$WienerRestoration,
    [switch]$SplitTransforms,
    [switch]$SplitMediumTransforms,
    [ValidateRange(1,10000)][int]$Frames = 30,
    [ValidateRange(1,10000)][int]$KeyFrameInterval = 30,
    [switch]$CompareLibaom,
    [ValidateRange(0,63)][int[]]$Crfs = @(12,18,24,30,36,42,48,54),
    [string[]]$LibaomOptions = @(),
    [switch]$LowDelay,
    [switch]$CollectStatistics,
    [switch]$DiscardDecoded,
    [switch]$StreamChecks
)
$ErrorActionPreference = 'Stop'
$cli = (Resolve-Path -LiteralPath $Encoder).Path
$dir = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$width, $height = $Size.Split('x') | ForEach-Object { [int]$_ }
$filters = @{
    motion = "testsrc2=size=$Size`:rate=30"
    still = "testsrc2=size=$Size`:rate=30,loop=loop=-1:size=1:start=0"
    alternating = "testsrc2=size=$Size`:rate=30,loop=loop=-1:size=1:start=0,negate=enable='mod(n,2)'"
    pan = "testsrc2=size=$($width+128)x$height`:rate=30,loop=loop=-1:size=1:start=0,crop=$width`:$height`:x=2*mod(n\,64):y=0"
    detail = "mandelbrot=size=$Size`:rate=30,format=yuv420p"
    slowpan = "mandelbrot=size=$($width+64)x$height`:rate=30,format=yuv444p,loop=loop=-1:size=1:start=0,crop=$width`:$height`:x=mod(n\,64):y=0,format=yuv420p"
    cut = "testsrc2=size=$Size`:rate=30,negate=enable='gte(n,15)'"
    shapes = "testsrc=size=$Size`:rate=30,format=yuv420p"
    rotate = "testsrc=size=$Size`:rate=30,format=yuv420p,rotate=0.01*n"
    bars = "smptebars=size=$Size`:rate=30,scroll=horizontal=0.015"
    grid = "testsrc2=size=$Size`:rate=30,drawgrid=width=36:height=36:color=white:thickness=2"
}
function Invoke-CheckedTool([string]$Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE) { throw "$Tool failed with code $LASTEXITCODE" }
}
if ($LowDelay -and !$CompareLibaom) { throw '-LowDelay requires -CompareLibaom.' }
if ($WiderFineMotionSearch) { $FullResolutionMotionCost = $true }
if ($FullResolutionMotionCost) { $EighthPel = $true }
if ($FastIntraRefresh) { $IntraOnlyRefresh = $true }
if ($CadenceQuantization -and ($BufferedGroup -or $CollectStatistics -or $KeyFrameInterval -lt 2 -or $KeyFrameInterval -gt 120)) {
    throw '-CadenceQuantization requires low-delay prediction, a key interval of 2 to 120 and no tile statistics.'
}
if ($FarLocalMotion) {
    if ($BufferedGroup) { throw '-FarLocalMotion requires low-delay prediction.' }
    $ExtendedLocalMotion = $true
}
if ($ExtendedLocalMotion) { $WideLocalMotion = $true }
if ($BufferedGroup -eq 1) { throw '-BufferedGroup requires at least two pictures.' }
if ($AdaptiveLookahead -and ($BufferedGroup -lt 2 -or $References -ne 2 -or $CompoundSkip -or $CompoundResidual)) {
    throw 'Adaptive lookahead requires a buffered group, two low-delay references and single-reference blocks.'
}
if ($TextureLookahead -and (!$AdaptiveLookahead -or !$HierarchicalAnchors)) {
    throw 'Texture-based lookahead requires adaptive GOP selection and hierarchical anchors.'
}
if ($CompareLookahead -and !$TextureLookahead) {
    throw 'Comparing prediction structures requires -TextureLookahead.'
}
if ($CompareMixedLookahead -and (!$AdaptiveLookahead -or !$HierarchicalAnchors -or $DirectionalInter -or
    $InterAdaptiveQuantization -or $AnchorAdaptiveQuantization)) {
    throw 'Comparing mixed prediction requires adaptive hierarchical encoding with default inter transform and quantizer modes.'
}
if ($TuneLookaheadQuantizer -and !$CompareLookahead) {
    throw 'Tuning the alternate quantizer requires -CompareLookahead.'
}
$bufferedOnly = $BufferedGroup -and !$AdaptiveLookahead
$guardedBuffered = $PSBoundParameters.ContainsKey('BufferedReferenceQuantizerDelta')
if ($RateDistortionSkip -and $BufferedGroup -and !$guardedBuffered) {
    throw '-RateDistortionSkip requires low-delay or guarded buffered prediction.'
}
if ($IntraBlockRefresh -and $BufferedGroup) {
    throw '-IntraBlockRefresh requires low-delay prediction.'
}
$useAlternateAnchor = $PSBoundParameters.ContainsKey('AlternateAnchorDelta')
if ($useAlternateAnchor -and (!$guardedBuffered -or $AlternateAnchorDelta -eq $AnchorQuantizerDelta)) {
    throw '-AlternateAnchorDelta requires guarded buffering and a different offset.'
}
$customPictureLoss = $PSBoundParameters.ContainsKey('BufferedPictureLoss')
if ($customPictureLoss -and !$guardedBuffered) {
    throw '-BufferedPictureLoss requires -BufferedReferenceQuantizerDelta.'
}
if ($AlignBufferedGroups -and !$RollingLeafReferences) {
    throw '-AlignBufferedGroups requires -RollingLeafReferences.'
}
if ($RefineHiddenAnchors -and !$guardedBuffered) {
    throw '-RefineHiddenAnchors requires -BufferedReferenceQuantizerDelta.'
}
if ($ReuseBufferedPictures -and !$guardedBuffered) {
    throw '-ReuseBufferedPictures requires -BufferedReferenceQuantizerDelta.'
}
if ($RollingLeafReferences -and (!$bufferedOnly -or !$RetainAnchors -or $HierarchicalAnchors -or
    $BufferedGroup -lt 2 -or $CompoundResidual -ne 6)) {
    throw '-RollingLeafReferences requires retained, non-hierarchical difference-weighted compound groups.'
}
if ($guardedBuffered) {
    if (!$RollingLeafReferences -or $KeyFrameInterval -lt 2 -or $KeyFrameInterval -gt 120) {
        throw '-BufferedReferenceQuantizerDelta requires rolling leaf references and a key interval of 2 to 120.'
    }
    foreach ($quantizer in $Quantizers) {
        $referenceQ = $quantizer + $BufferedReferenceQuantizerDelta
        $keyQ = [Math]::Max(1,[Math]::Min(255,$quantizer + $KeyQuantizerDelta))
        if ($referenceQ -lt 1 -or $referenceQ -gt 255 -or [Math]::Abs($keyQ - $referenceQ) -gt 63) {
            throw 'The buffered and reference quantizers must share a valid keyframe quantizer.'
        }
    }
}
if ($ParallelGops -gt 1 -and !$AdaptiveLookahead -and !$guardedBuffered) {
    throw 'Parallel GOP encoding requires -AdaptiveLookahead or -BufferedReferenceQuantizerDelta.'
}
if ($SearchBothPartitionReferences -and !$BufferedGroup -and $References -ne 2) {
    throw '-SearchBothPartitionReferences requires -BufferedGroup or -References 2.'
}
if ($ReferenceRetain -gt 1 -and ($bufferedOnly -or $References -ne 2)) {
    throw 'Retaining an older reference interval requires two low-delay references.'
}
if ($LibaomOptions.Count -and !$CompareLibaom) { throw '-LibaomOptions requires -CompareLibaom.' }
if (($CompoundSkip -or $CompoundResidual) -and !$BufferedGroup) {
    throw 'Compound prediction requires -BufferedGroup.'
}
if ($AnchorAdaptiveQuantization -and (!$BufferedGroup -or (($CompoundSkip -or $CompoundResidual) -and
    !$RollingLeafReferences -and !($HierarchicalAnchors -and $CompoundResidual -eq 6)))) {
    throw '-AnchorAdaptiveQuantization requires buffered encoding with single-reference blocks, rolling leaf references or hierarchical difference-weighted prediction.'
}
if ($AnchorReuseLookahead -and (!$RollingLeafReferences -or !$AnchorAdaptiveQuantization)) {
    throw '-AnchorReuseLookahead requires -RollingLeafReferences and a positive -AnchorAdaptiveQuantization.'
}
if ($MotionAnchorFilter -and !$BufferedGroup) {
    throw '-MotionAnchorFilter requires -BufferedGroup.'
}
if ($CompoundResidual -eq 6 -and !$RegularFilter -and !$SwitchableFilter) {
    throw 'Difference-weighted compound prediction requires -RegularFilter or -SwitchableFilter.'
}
if (($CompoundSkip -or $CompoundResidual) -and
    (($GlobalWarp -and !$guardedBuffered) -or $AdaptiveFilter -or $SampledFilter)) {
    throw 'Compound prediction disables global warp and per-picture filter trials.'
}
if (($CompoundSkip -or $CompoundResidual) -and $CompoundResidual -ne 6 -and
    ($LocalWarp -or $OverlapMotion -or $CompareLocalWarp -or $SwitchableFilter -or $SingleLocal -or $WideLocalMotion -or $EighthPel -or $RefineLargeMotion -or $LocalPartitions -or $LargeLocalPartitions -or $SkipSuperblocks -or
        $SearchBothPartitionReferences -or $CdefStrength -or $ChromaCdefStrength)) {
    throw 'Local vectors, warped motion and CDEF require buffered prediction without compound mode.'
}
if (($ReuseRepeats -or $ReuseSimilarPictures) -and $bufferedOnly -and !$guardedBuffered) {
    throw 'Frame reuse requires a low-delay encode.'
}
if ($OptimizeInterChroma -and (($bufferedOnly -and !$guardedBuffered) -or $OptimizeInterTails)) {
    throw 'Chroma coefficient optimization requires the low-delay luma optimizer.'
}
if ($ReuseVideoCdfs -and (($bufferedOnly -and !$guardedBuffered) -or $CompareLocalWarp -or $AdaptiveFilter -or
        $KeyFrameInterval -lt 2 -or (!$LocalWarp -and !$OverlapMotion))) {
    throw 'CDF reuse requires the low-delay local warp mode with a single prediction trial.'
}
if (($DirectionalInter -or ($CompoundResidual -ne 6 -and ($IntraOnlyRefresh -or $SplitTransforms -or $SplitMediumTransforms))) -and
    ($CompoundSkip -or $CompoundResidual)) {
    throw 'Intra-only refresh and alternate transforms require buffered prediction without compound mode.'
}
if ($TemporalSeeds -and $bufferedOnly) {
    throw 'Previous-picture motion seeds require a low-delay encode.'
}
if (($RetainAnchors -or $HierarchicalAnchors -or $AnchorQuantizerDelta -or $AnchorNoiseFilter) -and !$BufferedGroup) {
    throw 'Reference anchors require -BufferedGroup.'
}
if ($AnchorDisplayTolerance -and !$HierarchicalAnchors) {
    throw 'Approximate anchor display requires -HierarchicalAnchors.'
}
if ($LeafReferenceSpan -and (!$HierarchicalAnchors -or $AnchorDisplayTolerance)) {
    throw 'Rolling leaf references require hierarchical anchors and exact picture display.'
}
if (($bufferedOnly -and !$guardedBuffered -and $References -ne 1) -or ($BufferedGroup -and $CollectStatistics)) {
    throw 'Buffered encoding uses its own reference selection and does not report tile statistics.'
}
$library = Join-Path (Split-Path $cli) 'AV1Sharp.dll'
$libraryHash = if (Test-Path -LiteralPath $library) { (Get-FileHash -LiteralPath $library).Hash }
$cpu = if (Get-Command Get-CimInstance -ErrorAction SilentlyContinue) {
    (Get-CimInstance Win32_Processor | Select-Object -ExpandProperty Name) -join ', '
} else {
    [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
}
$metadata = [ordered]@{
    EncoderHash = (Get-FileHash -LiteralPath $cli).Hash
    LibraryHash = $libraryHash
    FFmpeg = (Invoke-CheckedTool ffmpeg @('-version') | Select-Object -First 1)
    FFprobe = (Invoke-CheckedTool ffprobe @('-version') | Select-Object -First 1)
    CPU = $cpu
    Size = $Size
    Frames = $Frames
    KeyframeInterval = $KeyFrameInterval
    ManagedReferences = $References
    ReferenceRetain = $ReferenceRetain
    BufferedGroup = $BufferedGroup
    AdaptiveLookahead = $AdaptiveLookahead
    TextureLookahead = [bool]$TextureLookahead
    CompareLookahead = [bool]$CompareLookahead
    CompareMixedLookahead = [bool]$CompareMixedLookahead
    TuneLookaheadQuantizer = [bool]$TuneLookaheadQuantizer
    ParallelGops = $ParallelGops
    RetainAnchors = [bool]($RetainAnchors -or $HierarchicalAnchors)
    RollingLeafReferences = [bool]$RollingLeafReferences
    BufferedReferenceQuantizerDelta = if ($guardedBuffered) { $BufferedReferenceQuantizerDelta } else { $null }
    HierarchicalAnchors = [bool]$HierarchicalAnchors
    AnchorQuantizerDelta = $AnchorQuantizerDelta
    AlternateAnchorDelta = if ($useAlternateAnchor) { $AlternateAnchorDelta } else { $null }
    AnchorNoiseFilter = $AnchorNoiseFilter
    AnchorDisplayTolerance = $AnchorDisplayTolerance
    LeafReferenceSpan = $LeafReferenceSpan
    KeyQuantizerDelta = $KeyQuantizerDelta
    KeyAdaptiveQuantization = $KeyAdaptiveQuantization
    InterAdaptiveQuantization = $InterAdaptiveQuantization
    AnchorAdaptiveQuantization = $AnchorAdaptiveQuantization
    AnchorReuseLookahead = [bool]$AnchorReuseLookahead
    RefineHiddenAnchors = [bool]$RefineHiddenAnchors
    ReuseBufferedPictures = [bool]$ReuseBufferedPictures
    BufferedPictureLoss = if ($customPictureLoss) { $BufferedPictureLoss } else { $null }
    AlignBufferedGroups = [bool]$AlignBufferedGroups
    MotionAnchorFilter = $MotionAnchorFilter
    CompoundSkip = [bool]$CompoundSkip
    CompoundResidual = $CompoundResidual
    SingleLocal = [bool]($SingleLocal -or $WideLocalMotion -or $EighthPel -or $RefineLargeMotion -or $TemporalSeeds -or $LocalWarp -or $OverlapMotion -or $CompareLocalWarp -or $LocalPartitions -or $LargeLocalPartitions -or $SkipSuperblocks -or $SearchBothPartitionReferences -or $RegularFilter -or $AdaptiveFilter -or $SampledFilter -or $SwitchableFilter)
    WideLocalMotion = [bool]$WideLocalMotion
    ExtendedLocalMotion = [bool]$ExtendedLocalMotion
    FarLocalMotion = [bool]$FarLocalMotion
    RateDistortionSkip = [bool]$RateDistortionSkip
    IntraBlockRefresh = [bool]$IntraBlockRefresh
    RefineRegularMotion = [bool]$RefineRegularMotion
    EighthPel = [bool]($EighthPel -or $RefineLargeMotion)
    RefineLargeMotion = [bool]$RefineLargeMotion
    FullResolutionMotionCost = [bool]$FullResolutionMotionCost
    WiderFineMotionSearch = [bool]$WiderFineMotionSearch
    InterDeadZone = $InterDeadZone
    TemporalSeeds = [bool]$TemporalSeeds
    LocalWarp = [bool]($LocalWarp -or $CompareLocalWarp -or $OverlapMotion)
    OverlapMotion = [bool]$OverlapMotion
    GlobalWarp = [bool]$GlobalWarp
    CompareLocalWarp = [bool]$CompareLocalWarp
    DirectionalKey = [bool]($DirectionalKey -or $ExtendedKeySearch -or $KeyAdaptiveQuantization)
    ExtendedKeySearch = [bool]$ExtendedKeySearch
    IntraOnlyRefresh = [bool]$IntraOnlyRefresh
    FastIntraRefresh = [bool]$FastIntraRefresh
    CadenceQuantization = [bool]$CadenceQuantization
    SearchBothPartitionReferences = [bool]$SearchBothPartitionReferences
    ChromaDelta = $ChromaDelta
    RegularFilter = [bool]($RegularFilter -and !$AdaptiveFilter -and !$SampledFilter -and !$SwitchableFilter)
    AdaptiveFilter = [bool]($AdaptiveFilter -and !$SampledFilter -and !$SwitchableFilter)
    SampledFilter = [bool]$SampledFilter
    SwitchableFilter = [bool]$SwitchableFilter
    ReuseRepeats = [bool]$ReuseRepeats
    ReuseSimilarPictures = [bool]$ReuseSimilarPictures
    ReuseVideoCdfs = [bool]$ReuseVideoCdfs
    OptimizeInter = [bool]($OptimizeInter -or $OptimizeInterTails -or $AdaptInterCoefficientRates -or $OptimizeInterChroma)
    OptimizeInterChroma = [bool]$OptimizeInterChroma
    AdaptInterCoefficientRates = [bool]$AdaptInterCoefficientRates
    OptimizeInterTails = [bool]($OptimizeInterTails -and !$AdaptInterCoefficientRates)
    DirectionalInter = [bool]$DirectionalInter
    DeblockingStrength = $DeblockingStrength
    ChromaDeblockingStrength = $ChromaDeblockingStrength
    CdefStrength = $CdefStrength
    ChromaCdefStrength = $ChromaCdefStrength
    WienerRestoration = [bool]$WienerRestoration
    SplitTransforms = [bool]($SplitTransforms -or $SplitMediumTransforms)
    SplitMediumTransforms = [bool]$SplitMediumTransforms
    StreamChecks = [bool]$StreamChecks
    LocalPartitions = [bool]($LocalPartitions -or $LargeLocalPartitions -or $SkipSuperblocks -or $SearchBothPartitionReferences)
    LargeLocalPartitions = [bool]($LargeLocalPartitions -or $SkipSuperblocks -or $SearchBothPartitionReferences)
    SkipSuperblocks = [bool]$SkipSuperblocks
    CompareLibaom = [bool]$CompareLibaom
    LowDelay = [bool]$LowDelay
    LibaomOptions = $LibaomOptions
}
$metadata | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $dir 'benchmark.json')

function Get-VideoScores([string]$Source, [string]$Decoded, [string]$Prefix) {
    $raw = @('-f','rawvideo','-s',$Size,'-pix_fmt','yuv420p','-framerate',30,'-i')
    $candidate = if ($StreamChecks) { @('-threads',1,'-c:v','libdav1d','-i',$Decoded) } else { $raw + $Decoded }
    $stats = "$Prefix-metrics.log"
    $stem = [IO.Path]::GetFileName($Prefix)
    if ($StreamChecks) {
        # Match the raw-file comparison by assigning both inputs identical colour tags without converting samples.
        $tags = 'setparams=range=limited:colorspace=bt709,settb=expr=1/30,setpts=N'
        $comparison = "[0:v]$tags,split[psnrSrc][ssimSrc];[1:v]$tags,split[psnrRef][ssimRef];" +
            "[psnrSrc][psnrRef]psnr=stats_file='$stem-psnr.log';[ssimSrc][ssimRef]ssim=stats_file='$stem-ssim.log'"
    } else {
        $comparison = "[0:v][1:v]psnr=stats_file='$stem-psnr.log';[0:v][1:v]ssim=stats_file='$stem-ssim.log'"
    }
    $ErrorActionPreference = 'Continue'
    & ffmpeg -hide_banner -nostdin @raw $Source @candidate -filter_complex $comparison -f null - 2> $stats
    if ($LASTEXITCODE) { throw 'Scoring failed.' }
    $log = Get-Content -LiteralPath $stats -Raw
    $psnr = [regex]::Match($log,'average:([\d.]+|inf)').Groups[1].Value
    $ssim = [regex]::Match($log,'Y:([\d.]+)').Groups[1].Value
    if (!$psnr -or !$ssim) { throw 'Missing FFmpeg scores.' }
    if ($StreamChecks -and @(Get-Content -LiteralPath "$Prefix-psnr.log").Count -ne $Frames) {
        throw "Unexpected number of scored pictures in $Decoded"
    }
    @{ PSNR = $psnr; SSIM = $ssim }
}
function Get-VideoPacketStats([string]$File) {
    $packets = (Invoke-CheckedTool ffprobe @('-v','error','-select_streams','v:0','-show_packets',
        '-show_entries','packet=pts,size,flags','-of','json',$File) | Out-String | ConvertFrom-Json).packets
    $keys = @($packets | Where-Object { $_.flags -match 'K' })
    $keyBytes = ($keys | Measure-Object -Property size -Sum).Sum
    $payload = ($packets | Measure-Object -Property size -Sum).Sum
    @{
        KeyPositions = ($keys | ForEach-Object { $_.pts }) -join ';'
        KeyBytes = $keyBytes
        InterBytes = $payload - $keyBytes
        FramingBytes = (Get-Item -LiteralPath $File).Length - $payload
    }
}

$cameraHashes = Import-PowerShellDataFile (Join-Path $PSScriptRoot 'camera-hashes.psd1')
$externalSources = if ($SourceManifest) { Import-PowerShellDataFile -LiteralPath $SourceManifest } else { @{} }
foreach ($scene in $Scenes) {
    if ($scene -notmatch '^[a-zA-Z0-9_-]+$') { throw "Invalid scene name $scene." }
    if ($externalSources.ContainsKey($scene)) {
        $entry = $externalSources[$scene]
        if (!$CameraDirectory -or $Size -ne $entry.Size -or $Frames -ne $entry.Frames) {
            throw "$scene requires -CameraDirectory, -Size $($entry.Size) and $($entry.Frames) frames."
        }
        $source = (Resolve-Path -LiteralPath (Join-Path $CameraDirectory "$scene.yuv")).Path
        if ((Get-FileHash -LiteralPath $source).Hash -ne $entry.SHA256) {
            throw "Unexpected external input for $scene. Check the source and preprocessing."
        }
    } elseif ($cameraHashes.ContainsKey($scene)) {
        $expectedFrames = if ($scene.EndsWith('120')) { 120 } else { 30 }
        if (!$CameraDirectory -or $Size -ne '416x256' -or $Frames -ne $expectedFrames) {
            throw "$scene requires -CameraDirectory, -Size 416x256 and $expectedFrames frames."
        }
        $source = (Resolve-Path -LiteralPath (Join-Path $CameraDirectory "$scene.yuv")).Path
        if ((Get-FileHash -LiteralPath $source).Hash -ne $cameraHashes[$scene]) {
            throw "Unexpected camera input for $scene. Check the source and preprocessing."
        }
    } else {
        if (!$filters.ContainsKey($scene)) { throw "Unknown scene $scene" }
        $source = Join-Path $dir "$scene.yuv"
        Invoke-CheckedTool ffmpeg @('-v','error','-f','lavfi','-i',$filters[$scene],'-frames:v',$Frames,'-pix_fmt','yuv420p',$source)
    }
    $expectedBytes = [long]$width * $height * 3 / 2 * $Frames
    if ((Get-Item -LiteralPath $source).Length -ne $expectedBytes) {
        throw "Unexpected input length for $scene."
    }
    $sourceHash = if ($externalSources.ContainsKey($scene)) { $entry.SHA256 }
        elseif ($cameraHashes.ContainsKey($scene)) { $cameraHashes[$scene] }
        else { (Get-FileHash -LiteralPath $source).Hash }
    $settings = @($Quantizers | ForEach-Object { @{ Encoder = 'managed'; Quality = $_ } })
    if ($CompareLibaom) {
        $mode = if ($LowDelay) { 'libaom-low-delay' } else { 'libaom' }
        $settings += @($Crfs | ForEach-Object { @{ Encoder = $mode; Quality = $_ } })
    }
    foreach ($setting in $settings) {
        $q = $setting.Quality
        $managed = $setting.Encoder -eq 'managed'
        $name = if ($managed) { "$scene-$q" } else { "$scene-$($setting.Encoder)-$q" }
        $prefix = Join-Path $dir $name
        $runsToExecute = if ($Runs -gt 1) { 0..$Runs } else { @(1) }
        $times = foreach ($run in $runsToExecute) {
            $file = "$prefix-$run.ivf"
            if ($managed) {
                $tool = $cli
                $options = @('encode',$source,$file,'--size',$Size,'--qp',$q,'--fps',30,'--keyint',$KeyFrameInterval)
                if ($References -eq 2) { $options += @('--references',2) }
                if ($ReferenceRetain) { $options += @('--reference-retain',$ReferenceRetain) }
                if ($BufferedGroup) { $options += @('--buffered-group',$BufferedGroup) }
                if ($AdaptiveLookahead) { $options += @('--adaptive-lookahead',$AdaptiveLookahead) }
                if ($TextureLookahead) { $options += @('--texture-lookahead',1) }
                if ($CompareLookahead) { $options += @('--compare-lookahead',$(if ($TuneLookaheadQuantizer) { 2 } else { 1 })) }
                if ($CompareMixedLookahead) { $options += @('--compare-mixed-lookahead',1) }
                if ($ParallelGops -gt 1) { $options += @('--parallel-gops',$ParallelGops) }
                if ($RetainAnchors) { $options += @('--retain-anchors',1) }
                if ($RollingLeafReferences) { $options += @('--rolling-leaf-references',1) }
                if ($guardedBuffered) { $options += @('--buffered-reference-qp',($q + $BufferedReferenceQuantizerDelta)) }
                if ($HierarchicalAnchors) { $options += @('--hierarchical-anchors',1) }
                if ($AnchorQuantizerDelta) { $options += @('--anchor-quantizer-delta',$AnchorQuantizerDelta) }
                if ($useAlternateAnchor) { $options += @('--alternate-anchor-delta',$AlternateAnchorDelta) }
                if ($AnchorNoiseFilter) { $options += @('--anchor-noise-filter',$AnchorNoiseFilter) }
                if ($AnchorDisplayTolerance) { $options += @('--anchor-display-tolerance',$AnchorDisplayTolerance) }
                if ($LeafReferenceSpan) { $options += @('--leaf-reference-span',$LeafReferenceSpan) }
                if ($KeyQuantizerDelta) { $options += @('--key-quantizer-delta',$KeyQuantizerDelta) }
                if ($KeyAdaptiveQuantization) { $options += @('--key-adaptive-quantization',$KeyAdaptiveQuantization) }
                if ($InterAdaptiveQuantization) { $options += @('--inter-adaptive-quantization',$InterAdaptiveQuantization) }
                if ($AnchorAdaptiveQuantization) { $options += @('--anchor-adaptive-quantization',$AnchorAdaptiveQuantization) }
                if ($AnchorReuseLookahead) { $options += @('--anchor-reuse-lookahead',1) }
                if ($RefineHiddenAnchors) { $options += @('--refine-hidden-anchors',1) }
                if ($ReuseBufferedPictures) { $options += @('--reuse-buffered-pictures',1) }
                if ($customPictureLoss) { $options += @('--buffered-picture-loss',$BufferedPictureLoss) }
                if ($AlignBufferedGroups) { $options += @('--align-buffered-groups',1) }
                if ($MotionAnchorFilter) { $options += @('--motion-anchor-filter',$MotionAnchorFilter) }
                if ($CompoundSkip) { $options += @('--compound-skip',1) }
                if ($CompoundResidual) { $options += @('--compound-residual',$CompoundResidual) }
                if ($SkipSuperblocks) { $options += @('--single-local',4) }
                elseif ($LargeLocalPartitions) { $options += @('--single-local',3) }
                elseif ($LocalPartitions) { $options += @('--single-local',2) }
                elseif ($SingleLocal) { $options += @('--single-local',1) }
                if ($FarLocalMotion) { $options += @('--wide-local-motion',3) }
                elseif ($ExtendedLocalMotion) { $options += @('--wide-local-motion',2) }
                elseif ($WideLocalMotion) { $options += @('--wide-local-motion',1) }
                if ($RefineRegularMotion) { $options += @('--refine-regular-motion',1) }
                if ($RateDistortionSkip) { $options += @('--rate-distortion-skip',1) }
                if ($IntraBlockRefresh) { $options += @('--intra-block-refresh',1) }
                if ($RefineLargeMotion) { $options += @('--eighth-pel',2) }
                elseif ($EighthPel) { $options += @('--eighth-pel',1) }
                if ($OverlapMotion) { $options += @('--overlap-motion',1) }
                if ($TemporalSeeds) { $options += @('--temporal-seeds',1) }
                if ($CompareLocalWarp) { $options += @('--local-warp',2) }
                elseif ($LocalWarp) { $options += @('--local-warp',1) }
                if ($GlobalWarp) { $options += @('--global-warp',1) }
                if ($ExtendedKeySearch) { $options += @('--directional-key',2) }
                elseif ($DirectionalKey) { $options += @('--directional-key',1) }
                if ($IntraOnlyRefresh) { $options += @('--intra-only-refresh',$(if ($FastIntraRefresh) { 2 } else { 1 })) }
                if ($CadenceQuantization) { $options += @('--cadence-quantization',1) }
                if ($SearchBothPartitionReferences) { $options += @('--both-partition-references',1) }
                if ($WiderFineMotionSearch) { $options += @('--full-resolution-motion-cost',2) }
                elseif ($FullResolutionMotionCost) { $options += @('--full-resolution-motion-cost',1) }
                if ($InterDeadZone -ne 70) { $options += @('--inter-deadzone',$InterDeadZone) }
                if ($ChromaDelta) { $options += @('--video-chroma-delta',$ChromaDelta) }
                if ($SwitchableFilter) { $options += @('--regular-filter',$(if ($SampledFilter) { 5 } else { 4 })) }
                elseif ($SampledFilter) { $options += @('--regular-filter',3) }
                elseif ($AdaptiveFilter) { $options += @('--regular-filter',2) }
                elseif ($RegularFilter) { $options += @('--regular-filter',1) }
                if ($ReuseRepeats) { $options += @('--reuse-repeats',1) }
                if ($ReuseSimilarPictures) { $options += @('--reuse-similar-pictures',1) }
                if ($ReuseVideoCdfs) { $options += @('--reuse-video-cdfs',1) }
                if ($OptimizeInterChroma -and $AdaptInterCoefficientRates) { $options += @('--optimize-inter',5) }
                elseif ($OptimizeInterChroma) { $options += @('--optimize-inter',4) }
                elseif ($AdaptInterCoefficientRates) { $options += @('--optimize-inter',3) }
                elseif ($OptimizeInterTails) { $options += @('--optimize-inter',2) }
                elseif ($OptimizeInter) { $options += @('--optimize-inter',1) }
                if ($DirectionalInter) { $options += @('--directional-inter',1) }
                if ($DeblockingStrength) { $options += @('--deblock',$DeblockingStrength) }
                if ($ChromaDeblockingStrength) { $options += @('--chroma-deblock',$ChromaDeblockingStrength) }
                if ($CdefStrength) { $options += @('--cdef',$CdefStrength) }
                if ($ChromaCdefStrength) { $options += @('--chroma-cdef',$ChromaCdefStrength) }
                if ($WienerRestoration) { $options += @('--wiener-restoration',1) }
                if ($SplitMediumTransforms) { $options += @('--split-transforms',2) }
                elseif ($SplitTransforms) { $options += @('--split-transforms',1) }
            } else {
                $tool = 'ffmpeg'
                $options = @('-v','error','-nostdin','-n','-f','rawvideo','-s',$Size,'-pix_fmt','yuv420p',
                    '-framerate',30,'-i',$source,'-frames:v',$Frames,'-c:v','libaom-av1','-threads',1,
                    '-cpu-used',8,'-crf',$q,'-b:v',0,'-g',$KeyFrameInterval,'-keyint_min',$KeyFrameInterval)
                if ($LowDelay) { $options += @('-lag-in-frames',0,'-auto-alt-ref',0) }
                $options += $LibaomOptions
                $options += $file
            }
            $watch = [Diagnostics.Stopwatch]::StartNew()
            Invoke-CheckedTool $tool $options
            $seconds = $watch.Elapsed.TotalSeconds
            if ($run -eq 0) { continue }
            $currentHash = (Get-FileHash -LiteralPath $file).Hash
            if ($run -eq 1) { $hash = $currentHash }
            elseif ($hash -ne $currentHash) { throw 'Encoder output changed between runs.' }
            [pscustomobject]@{
                Scene=$scene; Encoder=$setting.Encoder; Quality=$q; Run=$run
                Bytes=(Get-Item -LiteralPath $file).Length; Seconds=$seconds
                SHA256=$currentHash; Executable=$tool; Arguments=(ConvertTo-Json -InputObject $options -Compress)
            } | Export-Csv (Join-Path $dir 'runs.csv') -NoTypeInformation -Append
            $seconds
        }
        if ($managed -and $CollectStatistics) {
            $diagnosticFile = "$prefix-statistics.ivf"
            $diagnosticOptions = $options + @('--statistics',"$prefix-statistics.csv")
            $diagnosticOptions[2] = $diagnosticFile
            Invoke-CheckedTool $cli $diagnosticOptions
            if ((Get-FileHash -LiteralPath $diagnosticFile).Hash -ne $hash) { throw "Statistics changed $file" }
        }
        if ($StreamChecks) {
            $decoded = $file
            if ($managed) {
                $managedHash = Invoke-CheckedTool $cli @('--hash-decode',$file)
                foreach ($decoder in 'libdav1d','libaom-av1') {
                    $referenceHash = Invoke-CheckedTool ffmpeg @('-v','error','-nostdin','-threads',1,'-c:v',$decoder,'-i',$file,
                        '-threads',1,'-f','hash','-hash','sha256','-')
                    if ($managedHash -ne "$Frames $referenceHash") { throw "Decoder mismatch for $file with $decoder" }
                }
            }
        } else {
            $decoded = "$prefix.yuv"
            Invoke-CheckedTool ffmpeg @('-v','error','-nostdin','-threads',1,'-c:v','libdav1d','-i',$file,
                '-threads',1,'-f','rawvideo',$decoded)
            if ((Get-Item -LiteralPath $decoded).Length -ne $width * $height * 3 / 2 * $Frames) {
                throw "Unexpected number of decoded frames in $file"
            }
            if ($managed) {
                $managedDecode = "$prefix-managed.yuv"
                Invoke-CheckedTool $cli @('decode',$file,$managedDecode)
                $other = Join-Path $dir 'external.yuv'
                Invoke-CheckedTool ffmpeg @('-v','error','-y','-threads',1,'-c:v','libaom-av1','-i',$file,
                    '-threads',1,'-f','rawvideo',$other)
                $decodeHash = (Get-FileHash -LiteralPath $decoded).Hash
                if ((Get-FileHash -LiteralPath $managedDecode).Hash -ne $decodeHash -or
                    (Get-FileHash -LiteralPath $other).Hash -ne $decodeHash) { throw "Decoder mismatch for $file" }
            }
        }
        Push-Location $dir
        try { $quality = Get-VideoScores $source $decoded $prefix }
        finally { Pop-Location }
        $result = [ordered]@{
            Scene=$scene; Q=$q; Bytes=(Get-Item $file).Length
            PSNR=$quality.PSNR; SSIM=$quality.SSIM
            Seconds=(@($times | Sort-Object)[[int][Math]::Floor($Runs/2)])
        }
        $result.Encoder = $setting.Encoder
        $result.Frames = $Frames
        $result.SourceSHA256 = $sourceHash
        $packetStats = Get-VideoPacketStats $file
        foreach ($key in 'KeyPositions','KeyBytes','InterBytes','FramingBytes') {
            $result[$key] = $packetStats[$key]
        }
        [pscustomobject]$result | Export-Csv (Join-Path $dir 'scores.csv') -NoTypeInformation -Append
        if ($DiscardDecoded -and !$StreamChecks) {
            Remove-Item -LiteralPath $decoded
            if ($managed) { Remove-Item -LiteralPath $managedDecode,$other }
        }
        "$scene $($setting.Encoder) $q $($result.Bytes) $($result.PSNR) $($result.SSIM) $($result.Seconds)"
    }
}

if ($CompareLibaom) {
    & (Join-Path $PSScriptRoot 'match-video-quality.ps1') -Scores (Join-Path $dir 'scores.csv')
}
