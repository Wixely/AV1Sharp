param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Aomdec,
    [Parameter(Mandatory)][string]$Output,
    [string]$VectorDirectory,
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$aomdec = (Get-Command $Aomdec).Source
$ffmpeg = (Get-Command $FfmpegPath).Source
$directory = (New-Item -ItemType Directory -Path $Output).FullName
$download = !$VectorDirectory
if ($download) { $VectorDirectory = $directory }
$manifest = 'https://aomedia.googlesource.com/aom/+/refs/tags/v3.15.3/test/test-data.sha1'
$managedHash = (Get-FileHash -LiteralPath $managed).Hash
$aomHash = (Get-FileHash -LiteralPath $aomdec).Hash
$ffmpegHash = (Get-FileHash -LiteralPath $ffmpeg).Hash
$version = (& $ffmpeg -version | Select-Object -First 1)

$vectors = @(
    @{
        Name = 'av1-1-b8-22-svc-L1T2.ivf'
        SHA256 = 'EADE696AB60415D476E1D2A489EC2CCCD24D5EAAADFA4559C6488B7932274C5E'
        DigestSHA256 = 'B625D05A08A422446D0EA65E304B803DDF468A0F6C0A3B4F365E1AC190CA7AF0'
        Spatial = @(1,1)
        Strides = @(1,2)
        Temporal = 2
    }
    @{
        Name = 'av1-1-b8-22-svc-L2T1-2.ivf'
        SHA256 = 'D15C1C1AF4AFE691F67602FF9BD6D8181F48BEE21529EACA5DF9AB17AFA5FAD1'
        DigestSHA256 = '62FD3F515904FF5D29A87F0E70E36150D65653174B3BDAC1A54235EE69701140'
        Spatial = @(2,1)
        Strides = @(1,1)
        Temporal = 1
    }
    @{
        Name = 'av1-1-b8-22-svc-L2T2-2.ivf'
        SHA256 = 'F2AF0263E91D460366D4230E83724A91DBCC8B86FB217CA0F417B58DF4E2C0AD'
        DigestSHA256 = '2609BD9E563EAC99CA42299968930292D7AC987BAD6D1DED315782A07F0F07E5'
        Spatial = @(2,2,1,1)
        Strides = @(1,2,1,2)
        Temporal = 2
    }
)

$reports = foreach ($vector in $vectors) {
    $source = "https://storage.googleapis.com/aom-test-data/$($vector.Name)"
    $stream = Join-Path $VectorDirectory $vector.Name
    $digestFile = "$stream.md5"
    if ($download) {
        Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $stream
        Invoke-WebRequest -UseBasicParsing -Uri "$source.md5" -OutFile $digestFile
    }
    if ((Get-FileHash -LiteralPath $stream).Hash -ne $vector.SHA256 -or
        (Get-FileHash -LiteralPath $digestFile).Hash -ne $vector.DigestSHA256) {
        throw "The vector or digest file differs from the pinned input for $($vector.Name)."
    }
    $published = @((Get-Content -LiteralPath $digestFile) | ForEach-Object { ($_ -split '\s+')[0] })
    if ($published.Count -ne 8) { throw 'The published digest file must describe eight pictures.' }
    $highestLayerCount = $vector.Spatial[0]
    for ($point = 0; $point -lt $vector.Spatial.Count; $point++) {
        $layerCount = $vector.Spatial[$point]
        $frameStep = $vector.Strides[$point]
        $indices = @(0..7 | Where-Object { $_ % $frameStep -eq 0 })
        $aomCommand = @('--threads=1','--i420','--md5',"--oppoint=$point",'--all-layers',
            '--output=frame-%w-%h-%4.i420',$stream)
        $aomRaw = @(& $aomdec @aomCommand)
        if ($LASTEXITCODE -or $aomRaw.Count -ne $indices.Count * $layerCount) {
            throw "libaom returned an unexpected picture count for $($vector.Name) at operating point $point."
        }
        $aomFrames = @($aomRaw | ForEach-Object { ($_ -split '\s+')[0] })
        $expected = for ($i = 0; $i -lt $indices.Count; $i++) {
            $timestamp = $indices[$i]
            for ($layer = 0; $layer -lt $layerCount; $layer++) {
                '{0},{1},{2},{3}' -f $timestamp,($timestamp % $vector.Temporal),$layer,$aomFrames[$i * $layerCount + $layer]
            }
        }
        $topDigests = @(for ($i = $layerCount - 1; $i -lt $aomFrames.Count; $i += $layerCount) { $aomFrames[$i] })
        if ($layerCount -eq $highestLayerCount -and ($topDigests -join ',') -ne (($published[$indices]) -join ',')) {
            throw "libaom differs from the published digests for $($vector.Name) at operating point $point."
        }

        $managedCommand = @('--hash-scalable-video',$stream,$point)
        $actual = @(& $managed @managedCommand)
        if ($LASTEXITCODE -or ($actual -join ',') -ne ($expected -join ',')) {
            throw "AV1Sharp differs from libaom for $($vector.Name) at operating point $point."
        }
        $dav1dCommand = @('-nostdin','-v','error','-threads',1,'-c:v','libdav1d','-oppoint',$point,
            '-i',$stream,'-pix_fmt','yuv420p','-fps_mode','passthrough','-f','framemd5','-')
        $dav1dRaw = & $ffmpeg @dav1dCommand
        $referenceExit = $LASTEXITCODE
        $dav1d = @($dav1dRaw | Where-Object { !$_.StartsWith('#') } | ForEach-Object { ($_ -split ',')[-1].Trim() })
        if ($referenceExit -or ($dav1d -join ',') -ne ($topDigests -join ',')) {
            throw "dav1d differs from libaom for $($vector.Name) at operating point $point."
        }

        [pscustomobject]@{
            Requirement = 'Main profile scalable bitstreams with operating-point selection'
            Name = $vector.Name
            Profile = 'Main'
            BitDepth = 8
            Sampling = '4:2:0'
            Width = 640 * $layerCount
            Height = 360 * $layerCount
            Source = $source
            Provenance = $manifest
            VectorSHA256 = $vector.SHA256
            DigestSHA256 = $vector.DigestSHA256
            ManagedSHA256 = $managedHash
            AomdecSHA256 = $aomHash
            FfmpegSHA256 = $ffmpegHash
            FfmpegVersion = $version
            OperatingPoint = $point
            Frames = $expected.Count
            Expected = @($expected)
            Actual = $actual
            ManagedDecode = $managedCommand
            ReferenceDecode = @{ Libaom = $aomCommand; Dav1d = $dav1dCommand }
            Outcome = 'Pass'
        }
    }
}
$reports | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $directory 'fixtures.json') -Encoding UTF8
$reports | Select-Object Name,OperatingPoint,Frames,Outcome
