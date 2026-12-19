param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$HeifEnc,
    [Parameter(Mandatory)][string]$HeifDec,
    [Parameter(Mandatory)][string]$Output,
    [string]$ManagedCollection,
    [string]$ManagedStereoPair,
    [string]$HeifInfo,
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$heifEncoder = (Get-Command $HeifEnc -ErrorAction Stop).Source
$heifDecoder = (Get-Command $HeifDec -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$root = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
if ($ManagedStereoPair -and !$HeifInfo) { throw 'Supply HeifInfo when checking the managed stereo pair.' }

function Invoke-Checked([string]$Tool, [string[]]$Arguments, [string]$Log) {
    $ErrorActionPreference = 'Continue'
    $result = & $Tool @Arguments 2>$Log
    if ($LASTEXITCODE) { throw "$Tool failed with code $LASTEXITCODE. See $Log." }
    return $result
}

$cases = @(
    @{ Name = 'rgba-aom'; Format = 'gbrp'; Alpha = $true; Codec = 'aom'; Options = @('-L')
        Filter = 'testsrc2=s=96x80,format=rgba,geq=r=r(X\,Y):g=g(X\,Y):b=b(X\,Y):a=mod(3*X+5*Y\,256)' }
    @{ Name = 'rgba-grid-aom'; Format = 'gbrp'; Alpha = $true; Codec = 'aom'; Options = @('-L','--cut-tiles','64')
        Filter = 'testsrc2=s=96x80,format=rgba,geq=r=r(X\,Y):g=g(X\,Y):b=b(X\,Y):a=mod(3*X+5*Y\,256)' }
    @{ Name = 'grey-svt'; Format = 'yuv420p'; Codec = 'svt'; Options = @('-q','70','--no-alpha')
        Filter = 'nullsrc=s=96x80,format=gray,geq=lum=mod(9*X+5*Y\,256)' }
    @{ Name = 'hdr-rav1e'; Format = 'yuv420p10le'; Codec = 'rav1e'
        Options = @('-q','70','-b','10','--color-profile','2020','--clli','1000,400')
        Filter = 'nullsrc=s=96x80,format=rgb48be,geq=r=512*X:g=512*Y:b=300*(X+Y)' }
)

$results = foreach ($case in $cases) {
    $name = $case.Name
    $source = Join-Path $root "$name-source.png"
    $image = Join-Path $root "$name.avif"
    $generate = @('-v','error','-f','lavfi','-i',$case.Filter,'-frames:v','1','-threads','1',$source)
    $encode = @('-A','-o',$image,'-e',$case.Codec) + $case.Options + @($source)
    Invoke-Checked $ffmpeg $generate (Join-Path $root "$name-generate.log") | Out-Null
    Invoke-Checked $heifEncoder $encode (Join-Path $root "$name-encode.log") | Out-Null
    $managedArgs = @('--hash-avif-planes',$image)
    $actual = Invoke-Checked $managed $managedArgs (Join-Path $root "$name-managed.log")
    $decodes = [ordered]@{}
    $hashes = [ordered]@{}
    foreach ($codec in 'libaom-av1','libdav1d') {
        $arguments = @('-v','error','-c:v',$codec,'-i',$image,'-frames:v','1','-pix_fmt',$case.Format,'-f','hash','-hash','sha256','-')
        $decodes[$codec] = $arguments
        $hashes[$codec] = Invoke-Checked $ffmpeg $arguments (Join-Path $root "$name-$codec.log")
    }

    $rgba = $null
    if ($case.Alpha) {
        $png = Join-Path $root "$name-libheif.png"
        $decode = @('--quiet',$image,$png)
        Invoke-Checked $heifDecoder $decode (Join-Path $root "$name-libheif.log") | Out-Null
        $hashArgs = @('-frames:v','1','-pix_fmt','rgba','-f','hash','-hash','sha256','-')
        $original = Invoke-Checked $ffmpeg (@('-v','error','-i',$source) + $hashArgs) (Join-Path $root "$name-source-rgba.log")
        $reference = Invoke-Checked $ffmpeg (@('-v','error','-i',$png) + $hashArgs) (Join-Path $root "$name-libheif-rgba.log")
        $decoded = Invoke-Checked $managed @('--hash-avif-rgba',$image) (Join-Path $root "$name-managed-rgba.log")
        $rgba = [ordered]@{ Source = $original; LibHeif = $reference; Managed = $decoded; Exact = $original -eq $reference -and $original -eq $decoded }
    }
    [pscustomobject]@{
        Name = $name
        Codec = $case.Codec
        Format = $case.Format
        Size = '96x80'
        SourceRights = 'Generated FFmpeg test pattern'
        SourceSHA256 = (Get-FileHash -LiteralPath $source).Hash
        ContainerSHA256 = (Get-FileHash -LiteralPath $image).Hash
        Generate = $generate
        Encode = $encode
        Decode = $decodes
        ManagedArgs = $managedArgs
        Color = $hashes
        ManagedColor = $actual
        Rgba = $rgba
        Pass = $actual -eq $hashes['libaom-av1'] -and $actual -eq $hashes['libdav1d'] -and ($null -eq $rgba -or $rgba.Exact)
    }
}

[ordered]@{
    LibHeif = @(& $heifEncoder --version)
    HeifEncoderSHA256 = (Get-FileHash -LiteralPath $heifEncoder).Hash
    HeifDecoderSHA256 = (Get-FileHash -LiteralPath $heifDecoder).Hash
    Encoders = @(& $heifEncoder --list-encoders)
    FFmpeg = (& $ffmpeg -version | Select-Object -First 1)
    FFmpegSHA256 = (Get-FileHash -LiteralPath $ffmpeg).Hash
    ManagedSHA256 = (Get-FileHash -LiteralPath $managed).Hash
    Cases = @($results)
} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $root 'fixtures.json') -Encoding UTF8
$results | Format-Table Name, Codec, Format, Pass
if (@($results | Where-Object { !$_.Pass }).Count) { throw 'At least one libheif interoperability case failed.' }

$first = Join-Path $root 'collection-first.png'
$second = Join-Path $root 'collection-second.png'
$collection = Join-Path $root 'libheif-collection.avif'
$generateFirst = @('-v','error','-f','lavfi','-i','testsrc2=s=42x30','-frames:v','1','-threads','1',$first)
$generateSecond = @('-v','error','-f','lavfi','-i','smptebars=s=67x55','-frames:v','1','-threads','1',$second)
Invoke-Checked $ffmpeg $generateFirst (Join-Path $root 'collection-first.log') | Out-Null
Invoke-Checked $ffmpeg $generateSecond (Join-Path $root 'collection-second.log') | Out-Null
$encodeCollection = @('-A','-e','aom','-L','-t','20','-o',$collection,$first,$second)
Invoke-Checked $heifEncoder $encodeCollection (Join-Path $root 'collection-encode.log') | Out-Null
$links = @(Invoke-Checked $managed @('--inspect-avif-items',$collection) (Join-Path $root 'collection-managed.log'))
if ($links -notcontains 'Primary 1' -or $links -notcontains 'thmb 2 1' -or $links -notcontains 'thmb 4 3') {
    throw 'The independent AVIF collection lost its primary or thumbnail relationships.'
}

$collectionRows = foreach ($case in @(
    @{ File = $collection; Name = 'libheif'; Format = 'gbrp'; Sizes = @('42x30','20x14','67x55','20x16') },
    @{ File = $ManagedCollection; Name = 'managed'; Format = 'gray'; Sizes = @('43x35','41x31','17x15','41x31') },
    @{ File = $ManagedStereoPair; Name = 'managed-stereo'; Format = 'gray'; Sizes = @('41x31','41x31') }
)) {
    if (!$case.File) { continue }
    $collectionPath = (Resolve-Path -LiteralPath $case.File).Path
    foreach ($item in 1..($case.Sizes.Count)) {
        $name = "$($case.Name)-item-$item"
        $managedArgs = @('--hash-avif-item',$collectionPath,$item)
        $actual = Invoke-Checked $managed $managedArgs (Join-Path $root "$name.log")
        $hashes = [ordered]@{}
        $decodes = [ordered]@{}
        foreach ($codec in 'libaom-av1','libdav1d') {
            $decode = @('-v','error','-c:v',$codec,'-i',$collectionPath,'-map',"0:i:$item",
                '-frames:v','1','-pix_fmt',$case.Format,'-f','hash','-hash','sha256','-')
            $decodes[$codec] = $decode
            $hashes[$codec] = Invoke-Checked $ffmpeg $decode (Join-Path $root "$name-$codec.log")
        }
        $expected = "$($case.Sizes[$item - 1]) $($hashes['libdav1d'])"
        if ($actual -ne $expected -or $hashes['libaom-av1'] -ne $hashes['libdav1d']) { throw "Decoded planes disagree for $name." }
        [pscustomobject]@{ Name = $name; Container = $collectionPath; Format = $case.Format; Item = $item
            NativePlanes = $expected; Decode = $decodes; ManagedArgs = $managedArgs; Pass = $true }
    }
}

if ($ManagedCollection) {
    $export = Join-Path $root 'managed-collection.png'
    $exportCommand = @('--quiet','--with-aux',(Resolve-Path -LiteralPath $ManagedCollection).Path,$export)
    Invoke-Checked $heifDecoder $exportCommand (Join-Path $root 'export-managed-collection.log') | Out-Null
    $depth = Get-ChildItem -LiteralPath $root -Filter 'managed-collection-*-depth.png'
    if (@($depth).Count -ne 1) { throw 'libheif did not expose the managed depth item.' }
    $depthCommand = @('-v','error','-i',$depth.FullName,'-frames:v','1','-pix_fmt','gray','-f','hash','-hash','sha256','-')
    $depthHash = Invoke-Checked $ffmpeg $depthCommand (Join-Path $root 'export-managed-depth.log')
    if ($depthHash -ne (($collectionRows | Where-Object Name -eq 'managed-item-4').NativePlanes -split ' ')[1]) {
        throw 'libheif changed the managed depth samples.'
    }
}

if ($ManagedStereoPair) {
    $stereoPath = (Resolve-Path -LiteralPath $ManagedStereoPair).Path
    $heifInfoPath = (Get-Command $HeifInfo).Source
    $stereoDirectory = @(Invoke-Checked $managed @('--inspect-avif-items',$stereoPath) (Join-Path $root 'stereo-directory.log'))
    $boxes = (Invoke-Checked $heifInfoPath @('--dump-boxes',$stereoPath) (Join-Path $root 'stereo-heif-info.log')) -join "`n"
    if ($stereoDirectory -notcontains 'Primary 2' -or $stereoDirectory -notcontains 'Group ster 100 1,2' -or
        $boxes -notmatch 'Box: ster.+Stereo pair' -or $boxes -notmatch 'left image ID: 1\b' -or
        $boxes -notmatch 'right image ID: 2\b') {
        throw 'The stereo group differs between the managed reader and libheif.'
    }
}

[ordered]@{
    Source = 'Generated FFmpeg image patterns'
    SourceCommands = @($generateFirst,$generateSecond)
    SourceSHA256 = @((Get-FileHash -LiteralPath $first).Hash,(Get-FileHash -LiteralPath $second).Hash)
    Encode = $encodeCollection
    LibHeifCollectionSHA256 = (Get-FileHash -LiteralPath $collection).Hash
    ManagedCollectionSHA256 = $(if ($ManagedCollection) { (Get-FileHash -LiteralPath $ManagedCollection).Hash })
    IndependentDirectory = $links
    ManagedStereoSHA256 = $(if ($ManagedStereoPair) { (Get-FileHash -LiteralPath $ManagedStereoPair).Hash })
    StereoDirectory = $(if ($ManagedStereoPair) { $stereoDirectory })
    HeifInfoSHA256 = $(if ($ManagedStereoPair) { (Get-FileHash -LiteralPath $heifInfoPath).Hash })
    ManagedDepthPngHash = $(if ($ManagedCollection) { $depthHash })
    Items = @($collectionRows)
} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $root 'collections.json') -Encoding UTF8
$collectionRows | Format-Table Name, Item, Format, Pass
