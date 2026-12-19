param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$Aomenc,
    [Parameter(Mandatory)][string]$Output,
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$directory = (New-Item -ItemType Directory -Path $Output -ErrorAction Stop).FullName
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$aom = (Get-Command $Aomenc -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -ErrorAction Stop).Source
$cases = @(
    @{ Name = 'decoder-model'; Size = '128x96'; Frames = 12; Trace = 'decoder_model_info_present_flag.*= 1$'
        Options = @('--timing-info=model','--lag-in-frames=0','--end-usage=cbr','--target-bitrate=100') }
    @{ Name = 'switch-frame'; Size = '176x152'; Frames = 36; Trace = 'frame_type.*= 3$'
        Options = @('--sframe-dist=4','--sframe-mode=1','--lag-in-frames=15','--auto-alt-ref=1','--end-usage=q','--cq-level=32') }
    @{ Name = 'annexb-main10'; Size = '256x144'; Frames = 36; Format = 'yuv420p10le'; Depth = 10
        AnnexB = $true; Trace = 'high_bitdepth.*= 1$'
        Options = @('--annexb=1','--bit-depth=10','--lag-in-frames=12','--auto-alt-ref=1','--end-usage=q','--cq-level=30',
            '--tile-columns=1','--num-tile-groups=2') }
)
foreach ($layout in @(
    @{Format='yuv420p'; Profile='Main'; Depth=8; Options=@()},
    @{Format='yuv420p10le'; Profile='Main'; Depth=10; Options=@()},
    @{Format='yuv444p'; Profile='High'; Depth=8; Options=@()},
    @{Format='gray'; Profile='Main'; Depth=8; Options=@('--monochrome')}
)) {
    foreach ($lossless in $false,$true) {
        $mode = if ($lossless) { 'lossless' } else { 'lossy' }
        $rate = if ($lossless) { @('--lossless=1') } else { @('--end-usage=q','--cq-level=27') }
        $filter = "nullsrc=s=768x256,format=$($layout.Format)," +
            'geq=lum=16+mod(abs(cos(mod(X\,128)/8)*sin(mod(Y\,64)/5)*64+sin(mod(X\,128)/2)*cos(mod(Y\,64)/4)*24+' +
            'mod(X\,128)*mod(Y\,64)/23)\,220):cb=100+mod(X\,64)+mod(Y\,32):cr=200-mod(Y\,32)-mod(X\,64)'
        $cases += @{
            Name = "block-copy-$($layout.Format)-$mode"
            Size = '768x256'
            Frames = 1
            Format = $layout.Format
            Profile = $layout.Profile
            Depth = $layout.Depth
            Trace = 'allow_intrabc.*= 1$'
            Filter = $filter
            BlockCopy = $true
            Options = @('--tune-content=screen') + $layout.Options + $rate
        }
    }
}

function Invoke-Checked([string]$Tool, [string[]]$Arguments, [string]$Log) {
    $ErrorActionPreference = 'Continue'
    $result = & $Tool @Arguments 2>$Log
    if ($LASTEXITCODE) { throw "$Tool failed with code $LASTEXITCODE. See $Log." }
    return $result
}

$rows = foreach ($case in $cases) {
    $name = $case.Name
    $source = Join-Path $directory "$name.y4m"
    $stream = Join-Path $directory $(if ($case.AnnexB) { "$name.av1" } else { "$name.ivf" })
    $format = if ($case.Format) { $case.Format } else { 'yuv420p' }
    $filter = if ($case.Filter) { $case.Filter } else { "testsrc2=s=$($case.Size):r=30" }
    $generate = @('-nostdin','-v','error','-f','lavfi','-i',$filter,'-frames:v',$case.Frames,
        '-pix_fmt',$format,'-strict','-1','-f','yuv4mpegpipe',$source)
    $settings = @('--cpu-used=6','--threads=1','--passes=1',$(if ($case.AnnexB) { '--obu' } else { '--ivf' })) + $case.Options
    $comparison = $null
    if ($case.BlockCopy) {
        $settings += '--allintra'
        $control = Join-Path $directory "$name-no-copy.ivf"
        $comparison = $settings + @('--enable-intrabc=0','-o',$control,$source)
        $encode = $settings + @('--enable-intrabc=1','-o',$stream,$source)
    } else {
        $encode = $settings + @('--good','--kf-min-dist=30','--kf-max-dist=30','--enable-intrabc=0','-o',$stream,$source)
    }
    Invoke-Checked $ffmpeg $generate (Join-Path $directory "$name-source.log") | Out-Null
    Invoke-Checked $aom $encode (Join-Path $directory "$name-encode.log") | Out-Null
    if ($comparison) {
        Invoke-Checked $aom $comparison (Join-Path $directory "$name-no-copy.log") | Out-Null
        if ((Get-Item -LiteralPath $stream).Length -ge (Get-Item -LiteralPath $control).Length) { throw "No block-copy savings on $name." }
    }
    $trace = Join-Path $directory "$name-trace.log"
    $inputFormat = if ($case.AnnexB) { @('-f','av1') }
    $traceArgs = @('-hide_banner','-loglevel','info') + $inputFormat + @('-i',$stream,'-map','0:v','-c','copy','-bsf:v','trace_headers','-f','null','-')
    Invoke-Checked $ffmpeg $traceArgs $trace | Out-Null
    if (!(Select-String -LiteralPath $trace -Pattern $case.Trace -Quiet)) { throw "The encode did not signal $name." }

    $references = [ordered]@{}
    $decodes = [ordered]@{}
    foreach ($codec in 'libaom-av1','libdav1d') {
        $argsForCodec = @('-nostdin','-v','error','-c:v',$codec) + $inputFormat +
            @('-i',$stream,'-pix_fmt',$format,'-f','hash','-hash','sha256','-')
        $decodes[$codec] = $argsForCodec
        $references[$codec] = Invoke-Checked $ffmpeg $argsForCodec (Join-Path $directory "$name-$codec.log")
    }
    $managedArgs = @($(if ($case.AnnexB) { '--hash-annexb-video' } else { '--hash-native-video' }),$stream)
    $actual = Invoke-Checked $managed $managedArgs (Join-Path $directory "$name-managed.log")
    [pscustomobject]@{
        Name = $name
        Size = $case.Size
        Frames = $case.Frames
        Profile = if ($case.Profile) { $case.Profile } else { 'Main' }
        BitDepth = if ($case.Depth) { $case.Depth } else { 8 }
        Format = $format
        SourceRights = 'Generated FFmpeg test pattern'
        SourceSHA256 = (Get-FileHash -LiteralPath $source).Hash
        StreamSHA256 = (Get-FileHash -LiteralPath $stream).Hash
        Generate = $generate
        Encode = $encode
        EncodeWithoutBlockCopy = $comparison
        Trace = $traceArgs
        Decode = $decodes
        ManagedArgs = $managedArgs
        Expected = $references
        Actual = $actual
        Pass = $actual -eq "$($case.Frames) $($references['libdav1d'])" -and $references['libaom-av1'] -eq $references['libdav1d']
    }
}

[ordered]@{
    AomencSHA256 = (Get-FileHash -LiteralPath $aom).Hash
    FFmpeg = (& $ffmpeg -version | Select-Object -First 1)
    FFmpegSHA256 = (Get-FileHash -LiteralPath $ffmpeg).Hash
    ManagedSHA256 = (Get-FileHash -LiteralPath $managed).Hash
    Cases = @($rows)
} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $directory 'fixtures.json') -Encoding UTF8
$rows | Format-Table Name, Size, Frames, Pass
if (@($rows | Where-Object { !$_.Pass }).Count) { throw 'At least one AV1 frame type case failed.' }
