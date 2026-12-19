param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Avifenc,
    [Parameter(Mandatory)][string]$Output,
    [switch]$IncludeLarge,
    [switch]$IncludeAdvancedBoundary,
    [string]$FfmpegPath = 'ffmpeg'
)
$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$avifenc = (Get-Command $Avifenc -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$root = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$producer = (& $avifenc --version | Select-Object -First 1)
$producerHash = (Get-FileHash -LiteralPath $avifenc).Hash
$referenceVersion = (& $ffmpeg -version | Select-Object -First 1)
$referenceHash = (Get-FileHash -LiteralPath $ffmpeg).Hash
$managedHash = (Get-FileHash -LiteralPath $managed).Hash
$cases = @(
    @{ Name = 'constrained-main8'; Format = 'yuv420p'; Profile = 'Main'; BitDepth = 8; Sampling = '4:2:0'; Width = 32; Height = 32
        Filter = 'nullsrc=s=32x32,geq=lum=126+3*mod(X+Y\,5):cb=113:cr=139,setparams=range=full'; Constrained = $true }
    @{ Format = 'yuv420p'; Profile = 'Main'; BitDepth = 8; Sampling = '4:2:0' }
    @{ Format = 'yuv420p10le'; Profile = 'Main'; BitDepth = 10; Sampling = '4:2:0' }
    @{ Format = 'yuv444p'; Profile = 'High'; BitDepth = 8; Sampling = '4:4:4' }
    @{ Format = 'yuv444p10le'; Profile = 'High'; BitDepth = 10; Sampling = '4:4:4' }
    @{ Format = 'yuv422p'; Profile = 'Professional'; BitDepth = 8; Sampling = '4:2:2' }
    @{ Format = 'yuv422p10le'; Profile = 'Professional'; BitDepth = 10; Sampling = '4:2:2' }
    @{ Format = 'yuv422p12le'; Profile = 'Professional'; BitDepth = 12; Sampling = '4:2:2' }
    @{ Format = 'yuv420p12le'; Profile = 'Professional'; BitDepth = 12; Sampling = '4:2:0' }
    @{ Format = 'yuv444p12le'; Profile = 'Professional'; BitDepth = 12; Sampling = '4:4:4' }
)
if ($IncludeLarge) {
    $cases += @(
        @{ Name = 'uhd-main10'; Format = 'yuv420p10le'; Profile = 'Main'; BitDepth = 10; Sampling = '4:2:0'
            Width = 3840; Height = 2160; PixelBudget = 8294400 }
        @{ Name = 'grid-main8'; Format = 'yuv420p'; Profile = 'Main'; BitDepth = 8; Sampling = '4:2:0'
            Width = 1536; Height = 896; PixelBudget = 2752512; Grid = '2x2' }
        @{ Name = 'wide-tiled-main8'; Format = 'yuv420p'; Profile = 'Main'; BitDepth = 8; Sampling = '4:2:0'
            Width = 6144; Height = 896; PixelBudget = 5505024; TileColumns = 1 }
        @{ Name = 'large-tiled-main8'; Format = 'yuv420p'; Profile = 'Main'; BitDepth = 8; Sampling = '4:2:0'
            Width = 3840; Height = 2496; PixelBudget = 9584640; TileRows = 1 }
    )
}
if ($IncludeAdvancedBoundary) {
    $cases += @(
        @{ Name = 'wide-high10-level6'; Format = 'yuv444p10le'; Profile = 'High'; BitDepth = 10; Sampling = '4:4:4'
            Width = 16384; Height = 2176; PixelBudget = 35651584; TileColumns = 2; AdvancedBoundary = $true }
        @{ Name = 'tall-high10-level6'; Format = 'yuv444p10le'; Profile = 'High'; BitDepth = 10; Sampling = '4:4:4'
            Width = 4096; Height = 8704; PixelBudget = 35651584; TileRows = 2; AdvancedBoundary = $true }
    )
}
$rows = foreach ($case in $cases) {
    $format = $case.Format
    $name = if ($case.Name) { $case.Name } else { $format }
    $width = if ($case.Width) { $case.Width } else { 96 }
    $height = if ($case.Height) { $case.Height } else { 80 }
    $filter = if ($case.Filter) { $case.Filter } else { "testsrc2=size=${width}x${height}:rate=30" }
    $source = Join-Path $root "$name.y4m"
    $imagePath = Join-Path $root "$name.avif"
    $generate = @('-nostdin','-v','error','-f','lavfi','-i',$filter,
        '-frames:v',1,'-pix_fmt',$format,'-strict','-1','-f','yuv4mpegpipe',$source)
    & $ffmpeg @generate
    if ($LASTEXITCODE) { throw "Source generation failed for $format." }
    $encode = @('--codec','aom','--jobs',1,'--speed',8)
    if ($case.Constrained) {
        $encode += @('--qcolor',45,'--cicp','1/13/6')
        foreach ($option in @('tune=psnr','min-partition-size=8','max-partition-size=32','enable-chroma-deltaq=0',
            'deltaq-mode=0','loopfilter-control=0','sb-size=64','enable-cdef=0','enable-restoration=0','enable-intrabc=0',
            'enable-filter-intra=0','enable-intra-edge-filter=0','enable-palette=0','enable-rect-partitions=0',
            'enable-ab-partitions=0','enable-1to4-partitions=0','reduced-tx-type-set=1')) {
            $encode += @('-a',$option)
        }
    } elseif ($case.PixelBudget) {
        if ($case.AdvancedBoundary) { $encode += @('--qcolor',55,'-a','target-seq-level-idx=16') }
        else { $encode += @('--qcolor',100) }
        if ($case.Grid) { $encode += @('--grid',$case.Grid) }
        if ($case.TileColumns) { $encode += @('--tilecolslog2',$case.TileColumns) }
        if ($case.TileRows) { $encode += @('--tilerowslog2',$case.TileRows) }
    } else { $encode += @('--qcolor',70) }
    $encode += @($source,$imagePath)
    & $avifenc @encode | Set-Content -LiteralPath (Join-Path $root "$name-encode.log") -Encoding UTF8
    if ($LASTEXITCODE) { throw "Image generation failed for $format." }
    if ($case.AdvancedBoundary) {
        $brands = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($imagePath), 0, 32)
        if (!$brands.Contains('MA1A')) { throw "The Advanced profile brand is missing in $name." }
    }
    $decodeCommands = [ordered]@{}
    $hashes = foreach ($codec in 'libaom-av1','libdav1d') {
        $decode = @('-nostdin','-v','error','-c:v',$codec,'-i',$imagePath,
            '-frames:v',1,'-pix_fmt',$format,'-f','hash','-hash','sha256','-')
        $decodeCommands[$codec] = $decode
        & $ffmpeg @decode
        if ($LASTEXITCODE) { throw "$codec failed for $format." }
    }
    if ($hashes[0] -ne $hashes[1]) { throw "Reference decoders differ for $format." }
    $log = Join-Path $root "$name-managed.log"
    $ErrorActionPreference = 'Continue'
    $dimensionLimit = [Math]::Max($width, $height)
    $managedArgs = if ($case.PixelBudget) { @('--hash-avif-native-large',$imagePath,$dimensionLimit,$case.PixelBudget) }
        else { @('--hash-avif-planes',$imagePath) }
    $peakWorkingSet = $null
    $allocated = $null
    try {
        $actual = & $managed @managedArgs 2>$log
        $managedExit = $LASTEXITCODE
        if ($case.PixelBudget -and !$managedExit) {
            $dimensionLog = Join-Path $root "$name-default-limit.log"
            $budgetLog = Join-Path $root "$name-pixel-budget.log"
            $null = & $managed --hash-avif-planes $imagePath 2>$dimensionLog
            if (!$LASTEXITCODE -or !(Select-String -LiteralPath $dimensionLog -Pattern 'System.IO.InvalidDataException:' -Quiet)) {
                throw "The thumbnail dimension limit failed to reject $name."
            }
            $null = & $managed --hash-avif-native-large $imagePath $dimensionLimit ($case.PixelBudget - 1) 2>$budgetLog
            if (!$LASTEXITCODE -or !(Select-String -LiteralPath $budgetLog -Pattern 'decoded-pixel budget' -Quiet)) {
                throw "The requested pixel budget failed to reject $name."
            }
            if ($actual[1] -match '^Peak working set (\d+) bytes, decoded allocation (\d+) bytes$') {
                $peakWorkingSet = [long]$Matches[1]
                $allocated = [long]$Matches[2]
            }
            $actual = [regex]::Match($actual[0], 'SHA256=[0-9a-f]{64}$').Value
        }
    } finally {
        $ErrorActionPreference = 'Stop'
    }
    $result = if (!$managedExit) { if ($actual -eq $hashes[0]) { 'Pass' } else { 'Mismatch' } }
        elseif (Select-String -LiteralPath $log -Pattern 'System.IO.InvalidDataException:' -Quiet) { 'Rejected' }
        else { 'Decoder failed' }
    [pscustomobject]@{
        Requirement = 'Read an independent AVIF coded image item'
        Name = $name
        Format = $format
        Profile = $case.Profile
        BitDepth = $case.BitDepth
        Sampling = $case.Sampling
        Width = $width
        Height = $height
        SourceRights = 'Generated FFmpeg test pattern'
        SourceSHA256 = (Get-FileHash -LiteralPath $source).Hash
        ImageSHA256 = (Get-FileHash -LiteralPath $imagePath).Hash
        Producer = $producer
        ProducerSHA256 = $producerHash
        ReferenceTool = $referenceVersion
        ReferenceToolSHA256 = $referenceHash
        ManagedSHA256 = $managedHash
        Generate = $generate
        Encode = $encode
        ReferenceDecode = $decodeCommands
        ExpectedPlanes = $hashes[0]
        ActualPlanes = $actual
        ManagedDecode = $managedArgs
        DecodedPixelBudget = $case.PixelBudget
        PeakWorkingSetBytes = $peakWorkingSet
        ManagedAllocatedBytes = $allocated
        DecoderLog = Split-Path $log -Leaf
        ExitCode = $managedExit
        Outcome = $result
    }
}
$rows | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $root 'fixtures.json') -Encoding UTF8
$rows | Select-Object Name,Format,Outcome,ExpectedPlanes
foreach ($row in $rows) {
    if ($row.Outcome -ne 'Pass') {
        throw "The independent AVIF fixture $($row.Name) did not match both reference decoders."
    }
}
if ($IncludeAdvancedBoundary) {
    $generated = Join-Path $root 'managed-wide-high10-level6.avif'
    $writer = @('--write-native-advanced-boundary',$generated)
    $sourceHash = & $managed @writer
    if ($LASTEXITCODE) { throw 'Managed Advanced AVIF generation failed.' }
    $read = @('--hash-avif-native-large',$generated,16384,35651584)
    $actual = @(& $managed @read)
    if ($LASTEXITCODE -or $actual[0] -notlike "*$sourceHash") { throw 'Managed Advanced AVIF did not reproduce its source.' }
    $brands = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($generated), 0, 32)
    if (!$brands.Contains('MA1A')) { throw 'The managed Advanced profile brand is missing.' }
    $oracles = [ordered]@{}
    foreach ($codec in 'libaom-av1','libdav1d') {
        $command = @('-nostdin','-v','error','-c:v',$codec,'-i',$generated,
            '-frames:v',1,'-pix_fmt','yuv444p10le','-f','hash','-hash','sha256','-')
        $decoded = & $ffmpeg @command
        if ($LASTEXITCODE -or $decoded -ne $sourceHash) { throw "$codec did not reproduce the managed Advanced AVIF source." }
        $oracles[$codec] = $command
    }
    [pscustomobject]@{
        Name = 'managed-wide-high10-level6'
        Geometry = '16384x2176'
        Profile = 'High 10'
        Brand = 'MA1A'
        SourcePlanes = $sourceHash
        ImageSHA256 = (Get-FileHash -LiteralPath $generated).Hash
        ManagedSHA256 = $managedHash
        ReferenceToolSHA256 = $referenceHash
        Encode = $writer
        Decode = $read
        ReferenceDecodes = $oracles
        ManagedResult = $actual
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $root 'managed-advanced.json') -Encoding UTF8
}
