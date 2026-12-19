param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Aomdec,
    [Parameter(Mandatory)][string]$Output,
    [string]$VectorDirectory,
    [string]$FfmpegPath = 'ffmpeg',
    [switch]$IncludeSweep,
    [switch]$IncludeScalability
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

$vectors = [ordered]@{
    'av1-1-b8-01-size-66x34.ivf' = @('yuv420p', 'E9508E4475A686D4CBBD15E767183DCB83613494D047B0B927A2A11C1107778E', 'C1D906A15E2649DE97A150803509C32B038DF3104C7B24F77FA1B9A36390D11D')
    'av1-1-b8-01-size-226x196.ivf' = @('yuv420p', '999522FBF3FCD9F8CC8DAC865BEF874B7BF655A4DAD93C397F50A7A1EC2C9027', '547DFB99C5B60FB8522E7BF86CCC7EBD1D25E86EA8CB3F8B908B80DA307C745E')
    'av1-1-b8-02-allintra.ivf' = @('yuv420p', '5FCD265FD9F9BDD0D3179340B4C4532F1422CA5E5D97741C7481B84CB5DC122F', 'CC4BD1C999FCD160C4D5215228B38157A534583004261A9CCDDB1C718F49729D')
    'av1-1-b8-03-sizedown.mkv' = @('yuv420p', '64F4E78CCA42ACBB0A9E25BD4A5C2FF2F96E3E911595902B60D2266A93F2C08F', '59876B6E7D61043ABB939D2DD9D34B4F8333F33B1EF52D0E36DD02C12801E70B')
    'av1-1-b8-03-sizeup.mkv' = @('yuv420p', '919BC6E93D1127A6BD98D413DD6C3A227BD2F4F6149EA32A2B455EEC380B2B9F', '9F849B305C137D989512220D5701C49A67683736B19F620E76677A0D41C4016A')
    'av1-1-b8-04-cdfupdate.ivf' = @('yuv420p', '14A3DBF537B6BF15EFC003182D9916D61438C93624A8BD26E6E3AE7EAF33EA82', '99779A54865629470F05E906A3A6B189B154CE6F5C2A4FB26B897811F15A788E')
    'av1-1-b8-05-mv.ivf' = @('yuv420p', '222A9050059B254DAB17CFB802FF829C778E3F93AF18961A622C8268576C1395', '76EEEBE50C438619B4CADCE90FC194010C50C4A5A876441444D726D12DE58C50')
    'av1-1-b8-06-mfmv.ivf' = @('yuv420p', 'B59BF9586D8546DFDA81DFEC4EE4E32CEB502C9D22412AB0B63A2ABB534A1F14', 'E79A565F14FFA8A4403D3D29EC395C50A4A5DE041342503D084FB6E661EF009E')
    'av1-1-b8-16-intra_only-intrabc-extreme-dv.ivf' = @('yuv420p', '0252716FE7A7C7F1EBB1EB23920A6737F45C10DFBA942304BD339AE42B5C576C', '207C2F56DD6DF85879679532AD37F34FE72D315F21CC3313B70CD03D4060E07E')
    'av1-1-b8-23-film_grain-50.ivf' = @('yuv420p', 'BA3EDD82A58414F009E1C821B947EC8DE4E0420F33803CA7BFEA39AF6AEEA155', '8996CC98E68102E60620D28208246009601B2906F05E1D1CC0DA74479C828AC9')
    'av1-1-b8-24-monochrome.ivf' = @('gray', '3DCC2A3C181F74788BD9575D94F0862D9E914415AC358A4DA4ED7D904F0535B7', '01658B28FC7B6760DE63602B472C3732AF5DEBEF53059B0A3B6F237437AFE652')
    'av1-1-b10-23-film_grain-50.ivf' = @('yuv420p10le', 'C36CF5AB6A2E9E27C212C06863759B60791E3FA681A0800B5D57FD4192EF29CB', 'D8F94BE7E77756B5B117A04DF13F1A125201EAAB6EE828F78368E237C412D97E')
    'av1-1-b10-24-monochrome.ivf' = @('gray10le', '6A1B0729305A167F10737A5375F0570139F055BCD7916DF260B653AB2210ADC1', 'AE782416C0BD5E7EE3988E809FCA9DC9AC596E683A3486912459238605C1861A')
}
if ($IncludeSweep -or $IncludeScalability) {
    $manifestPath = Join-Path $directory 'test-data.sha1'
    $manifestContent = (Invoke-WebRequest -UseBasicParsing -Uri "$($manifest)?format=TEXT").Content
    [IO.File]::WriteAllBytes($manifestPath, [Convert]::FromBase64String($manifestContent))
    if ((Get-FileHash -LiteralPath $manifestPath).Hash -ne '5090EA68F06310A05BEF5D16F3961C1DEAFF6AFA1B2D08864CACEBCDDB1EC088') {
        throw 'The downloaded AOM vector manifest differs from the pinned release.'
    }
    $digests = [ordered]@{}
    foreach ($line in (Get-Content -LiteralPath $manifestPath)) {
        if ($line -match '^([0-9a-f]{40}) \*(av1-1-[^ ]+\.ivf(?:\.md5)?)$') { $digests[$Matches[2]] = $Matches[1] }
    }
}
if ($IncludeSweep) {
    foreach ($name in $digests.Keys) {
        if ($name -match '^av1-1-(?:b(?:8|10)-00-quantizer-[0-9]+|b8-01-size-[0-9]+x[0-9]+)\.ivf$' -and !$vectors.Contains($name)) {
            $format = if ($name.StartsWith('av1-1-b10-')) { 'yuv420p10le' } else { 'yuv420p' }
            $vectors[$name] = @($format, $digests[$name], $digests["$name.md5"])
        }
    }
}
if ($IncludeScalability) {
    $scalable = [ordered]@{
        'av1-1-b8-22-svc-L1T2.ivf' = 2
        'av1-1-b8-22-svc-L2T1-2.ivf' = 2
        'av1-1-b8-22-svc-L2T2-2.ivf' = 4
    }
    foreach ($name in $scalable.Keys) {
        $vectors[$name] = @('yuv420p', $digests[$name], $digests["$name.md5"], $scalable[$name])
    }
}

$report = foreach ($name in $vectors.Keys) {
    $format, $expectedVectorHash, $expectedDigestHash, $operatingPointCount = $vectors[$name]
    $source = "https://storage.googleapis.com/aom-test-data/$name"
    $stream = Join-Path $VectorDirectory $name
    $digestFile = "$stream.md5"
    if ($download) {
        Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $stream
        Invoke-WebRequest -UseBasicParsing -Uri "$source.md5" -OutFile $digestFile
    }
    $algorithm = if ($expectedVectorHash.Length -eq 40) { 'SHA1' } else { 'SHA256' }
    if ((Get-FileHash -LiteralPath $stream -Algorithm $algorithm).Hash -ne $expectedVectorHash -or
        (Get-FileHash -LiteralPath $digestFile -Algorithm $algorithm).Hash -ne $expectedDigestHash) {
        throw "The vector or digest differs from the pinned input for $name."
    }
    $vectorHash = (Get-FileHash -LiteralPath $stream).Hash
    $digestHash = (Get-FileHash -LiteralPath $digestFile).Hash
    $remuxCommand = $null
    if ($name.EndsWith('.mkv')) {
        $ivf = Join-Path $directory ([IO.Path]::ChangeExtension($name, '.ivf'))
        $remuxCommand = @('-nostdin','-v','error','-n','-i',$stream,'-map','0:v:0','-c','copy',$ivf)
        & $ffmpeg @remuxCommand
        if ($LASTEXITCODE) { throw "Could not extract the AV1 packets for $name." }
        $stream = $ivf
    }

    $published = @((Get-Content -LiteralPath $digestFile) | ForEach-Object { ($_ -split '\s+')[0] })
    $publishedCommand = @('--threads=1','--i420','--md5','--output=frame-%w-%h-%4.i420',$stream)
    $reference = @(& $aomdec @publishedCommand | ForEach-Object { ($_ -split '\s+')[0] })
    if ($LASTEXITCODE -or ($reference -join ',') -ne ($published -join ',')) {
        throw "libaom differs from the published I420 digests for $name."
    }

    $managedCommand = @('--hash-scalable-video',$stream,0)
    $allFrames = @(& $managed @managedCommand)
    if ($LASTEXITCODE) { throw "AV1Sharp failed to decode $name." }
    $frames = $allFrames
    if ($operatingPointCount) {
        $spatialId = ($allFrames | ForEach-Object { [int]($_ -split ',')[2] } |
            Measure-Object -Maximum).Maximum
        $frames = @($allFrames | Where-Object { [int]($_ -split ',')[2] -eq $spatialId })
    }
    if ($frames.Count -ne $published.Count) { throw "AV1Sharp returned an unexpected picture count for $name." }
    $native = @($frames | ForEach-Object { ($_ -split ',')[-1] })
    if ($format -notlike 'gray*' -and ($native -join ',') -ne ($published -join ',')) {
        throw "AV1Sharp differs from the published I420 digests for $name."
    }
    $commands = [ordered]@{}
    foreach ($codec in 'libdav1d','libaom-av1') {
        $command = @('-nostdin','-v','error','-threads',1,'-c:v',$codec,'-i',$stream,
            '-noautoscale','-pix_fmt',$format,'-fps_mode','passthrough','-f','framemd5','-')
        $rows = & $ffmpeg @command
        if ($LASTEXITCODE) { throw "$codec failed to decode $name." }
        $digests = @($rows | Where-Object { !$_.StartsWith('#') } | ForEach-Object { ($_ -split ',')[-1].Trim() })
        if (($digests -join ',') -ne ($native -join ',')) { throw "$codec differs from the native AV1Sharp planes for $name." }
        $commands[$codec] = $command
    }
    $operatingPoints = @(
        for ($point = 0; $point -lt $operatingPointCount; $point++) {
            $pointCommand = @('--hash-scalable-video',$stream,$point)
            $pointFrames = if ($point -eq 0) { $allFrames } else { @(& $managed @pointCommand) }
            if ($LASTEXITCODE) { throw "AV1Sharp failed at operating point $point for $name." }
            $allLayers = @('-nostdin','-v','error','-threads',1,'-c:v','libdav1d','-oppoint',$point,'-alllayers',1,
                '-i',$stream,'-noautoscale','-pix_fmt',$format,'-fps_mode','passthrough','-f','framemd5','-')
            $pointReference = @(& $ffmpeg @allLayers | Where-Object { !$_.StartsWith('#') } |
                ForEach-Object { ($_ -split ',')[-1].Trim() })
            if ($LASTEXITCODE -or ($pointReference -join ',') -ne
                (($pointFrames | ForEach-Object { ($_ -split ',')[-1].Trim() }) -join ',')) {
                throw "dav1d differs from AV1Sharp at operating point $point for $name."
            }
            [pscustomobject]@{ OperatingPoint = $point; Frames = $pointFrames.Count; Native = $pointFrames
                ManagedDecode = $pointCommand; ReferenceDecode = $allLayers }
        }
    )

    [pscustomobject]@{
        Name = $name
        Profile = 'Main'
        Format = $format
        Frames = $frames.Count
        Source = $source
        Provenance = $manifest
        VectorSHA256 = $vectorHash
        DigestSHA256 = $digestHash
        ManagedSHA256 = $managedHash
        AomdecSHA256 = $aomHash
        FfmpegSHA256 = $ffmpegHash
        Published = $published
        Native = $frames
        Remux = $remuxCommand
        ManagedDecode = $managedCommand
        PublishedDecode = $publishedCommand
        ReferenceDecodes = $commands
        OperatingPoints = $operatingPoints
        Outcome = 'Pass'
    }
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $directory 'fixtures.json') -Encoding UTF8
$report | Select-Object Name,Profile,Format,Frames,Outcome
