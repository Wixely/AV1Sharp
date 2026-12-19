param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Avifdec,
    [Parameter(Mandatory)][string]$GainMapUtil,
    [Parameter(Mandatory)][string]$Output,
    [string]$VectorDirectory,
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$avifdec = (Get-Command $Avifdec).Source
$gainMapUtil = (Get-Command $GainMapUtil).Source
$ffmpeg = (Get-Command $FfmpegPath).Source
$root = (New-Item -ItemType Directory -Path $Output).FullName
$download = !$VectorDirectory
if ($download) { $VectorDirectory = $root }
$source = 'https://raw.githubusercontent.com/AOMediaCodec/libavif/v1.4.2/tests/data'
$provenance = 'https://github.com/AOMediaCodec/libavif/blob/v1.4.2/tests/data/README.md'
$managedHash = (Get-FileHash -LiteralPath $managed).Hash
$referenceHash = (Get-FileHash -LiteralPath $avifdec).Hash
$gainToolHash = (Get-FileHash -LiteralPath $gainMapUtil).Hash
$ffmpegHash = (Get-FileHash -LiteralPath $ffmpeg).Hash
$cases = @(
    @{ Name = 'draw_points_idat'; Type = 'Inline still'; Format = 'yuva444p'
       SHA256 = 'CE2FD627EFAE49391EA82584E9BEAE05959B867BA429E688A2B95A015B38D3DB' }
    @{ Name = 'draw_points_idat_metasize0'; Type = 'Inline still'; Format = 'yuva444p'
       SHA256 = 'A5F429BEF6D2EF2F6022BE4848D7266145BFAA060C0FE684150411FA4BF562A1' }
    @{ Name = 'draw_points_idat_progressive'; Type = 'Inline still'; Format = 'yuva444p'
       SHA256 = '077AB2AD1E46DD912A973E4F024CB1EB242A08298BE2DBF1A52A058E88C48A4A' }
    @{ Name = 'draw_points_idat_progressive_metasize0'; Type = 'Inline still'; Format = 'yuva444p'
       SHA256 = '1921CBBF0002C1FBA64072298A1A232D106B46EA1B427574723DB66D90C3443E' }
    @{ Name = 'colors-animated-8bpc'; Type = 'Sequence'; Format = 'yuv420p'; ColourTrack = '0:v:1'; Timescale = 30; Repetition = '0'
       Timing = '0/1/1,1/1/0,2/1/0,3/1/0,4/1/0'; SHA256 = '2F8683D21725261F37F86E115F0C212CC52D0FEFD3A2DDFCC4FA648C1859906D' }
    @{ Name = 'colors-animated-8bpc-audio'; Type = 'Sequence'; Format = 'yuv420p'; ColourTrack = '0:v:1'; Timescale = 30; Repetition = '0'
       Timing = '0/1/1,1/1/0,2/1/0,3/1/0,4/1/0'; SHA256 = '624F3BFE78B6BD75E9E12FE9B36C6132E3EFFAF82AA2A443F1B2A207A7D3561B' }
    @{ Name = 'colors-animated-12bpc-keyframes-0-2-3'; Type = 'Sequence'; Format = 'yuv422p12le'
       ColourTrack = '0:v:2'; AlphaTrack = '0:v:3'; Timescale = 1; Repetition = 'infinite'
       Timing = '0/1/1,1/1/0,2/1/1,3/1/1,4/1/0'; SHA256 = '3BF9F91DA471749E7DF639BA7945D4D94C1C3E3968C26F3619FBBCFC92790576' }
    @{ Name = 'color_grid_gainmap_different_grid'; Type = 'Gain map and grids'
       SHA256 = '73A68C3D6DAAD7B8298DB975A00F02BCA46B6C3F292EAC09D3C1443D2006FAB2' }
)

function Confirm-Planes([string[]]$Managed, [string[]]$Options) {
    $result = & $ffmpeg -nostdin -v error @Options -f hash -hash sha256 -
    if ($LASTEXITCODE -or $result -notmatch '^SHA256=[0-9a-f]{64}$' -or
        !($Managed -match ([regex]::Escape($result) + '$'))) {
        throw "The managed planes differ from the reference for $($case.Name)."
    }
    $result
}

$reports = foreach ($case in $cases) {
    $name = $case.Name
    $path = Join-Path $VectorDirectory "$name.avif"
    if ($download) { Invoke-WebRequest -UseBasicParsing -Uri "$source/$name.avif" -OutFile $path }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $case.SHA256) {
        throw "The published input differs from the pinned hash for $name."
    }
    $verified = [ordered]@{}
    if ($case.Type -eq 'Inline still') {
        $raw = Join-Path $root "$name.y4m"
        $null = & $avifdec -j 1 $path $raw
        if ($LASTEXITCODE) { throw "libavif could not decode $name." }
        $actual = @(& $managed --hash-avif-native-with-alpha $path)
        if ($LASTEXITCODE) { throw "AV1Sharp could not decode $name." }
        $verified.ColourAndAlpha = Confirm-Planes $actual @('-i',$raw,'-pix_fmt',$case.Format)
    } elseif ($case.Type -eq 'Sequence') {
        $actual = @(& $managed --hash-avif-sequence $path)
        if ($LASTEXITCODE -or $actual[0] -notlike "5 frames at $($case.Timescale) ticks/s, repetitions=$($case.Repetition),*" -or
            $actual[-1] -ne "Timing: $($case.Timing)") {
            throw "AV1Sharp differs from the expected timeline for $name."
        }
        foreach ($codec in 'libaom-av1','libdav1d') {
            $inputOptions = @('-threads',1,'-c:v',$codec,'-i',$path)
            $verified["$codec colour"] = Confirm-Planes @($actual[0]) ($inputOptions + @('-map',$case.ColourTrack,'-pix_fmt',$case.Format))
            if ($case.AlphaTrack) {
                $verified["$codec alpha"] = Confirm-Planes @($actual[1]) ($inputOptions + @('-map',$case.AlphaTrack,'-pix_fmt','gray12le'))
            }
        }
    } else {
        $actual = @(& $managed --inspect-avif-gain-map $path 600 1269760)
        if ($LASTEXITCODE -or $actual[0] -notlike '128x160, 8 bits SHA256=*' -or
            $actual[1] -ne 'Base 3, alternate 0, use base colour True') {
            throw "AV1Sharp differs from the expected gain-map metadata for $name."
        }
        $oldPreference = $ErrorActionPreference
        $budgetLog = Join-Path $root 'grid-budget.log'
        try {
            $ErrorActionPreference = 'Continue'
            $null = & $managed --inspect-avif-gain-map $path 600 1269759 2>$budgetLog
            if (!$LASTEXITCODE -or !(Select-String -LiteralPath $budgetLog -Pattern 'decoded-pixel budget' -Quiet)) {
                throw 'The combined pixel budget failed to reject the gain map.'
            }
        } finally {
            $ErrorActionPreference = $oldPreference
        }
        $raw = Join-Path $root 'grid-colour.y4m'
        $map = Join-Path $root 'grid-gain.avif'
        try {
            $ErrorActionPreference = 'Continue'
            $null = & $avifdec -j 1 $path $raw 2>(Join-Path $root 'grid-colour.log')
            if ($LASTEXITCODE) { throw 'libavif could not decode the base grid.' }
        } finally {
            $ErrorActionPreference = $oldPreference
        }
        $null = & $gainMapUtil extractgainmap $path $map -q 100 -s 8 -j 1
        if ($LASTEXITCODE) { throw 'libavif could not extract the gain grid.' }
        $verified.Colour = Confirm-Planes @($actual | Where-Object { $_ -like 'Base SHA256=*' }) @('-i',$raw,'-pix_fmt','yuv444p10le')
        $layout = @(foreach ($row in 0..2) { foreach ($col in 0..3) { "$($col * 128)_$($row * 200)" } }) -join '|'
        $labels = @(12..23 | ForEach-Object { "[0:$_]" }) -join ''
        foreach ($codec in 'libaom-av1','libdav1d') {
            $verified["$codec alpha"] = Confirm-Planes @($actual[-1]) @('-threads',1,'-c:v',$codec,'-i',$path,
                '-filter_complex',"$($labels)xstack=inputs=12:layout=$layout[alpha]",'-map','[alpha]','-pix_fmt','gray10le')
            $verified["$codec gain"] = Confirm-Planes @($actual[0]) @('-threads',1,'-c:v',$codec,'-i',$map,'-pix_fmt','yuv420p')
        }
    }
    [pscustomobject]@{
        Name = $name
        Requirement = $case.Type
        Source = "$source/$name.avif"
        Provenance = $provenance
        Rights = 'Generated libavif test image. License as documented in the libavif test data.'
        ImageSHA256 = $case.SHA256
        ManagedSHA256 = $managedHash
        LibavifSHA256 = $referenceHash
        GainMapUtilSHA256 = $gainToolHash
        FfmpegSHA256 = $ffmpegHash
        Managed = $actual
        Reference = $verified
        Outcome = 'Pass'
    }
}
$reports | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $root 'fixtures.json') -Encoding UTF8
$reports | Select-Object Name,Requirement,Outcome
