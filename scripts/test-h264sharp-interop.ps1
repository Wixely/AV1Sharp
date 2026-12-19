param(
    [Parameter(Mandatory=$true)][string]$H264SharpPath,
    [string]$Av1SharpPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'src\AV1Sharp.Cli\bin\Release\net10.0\AV1Sharp.Cli.exe'),
    [string]$FfmpegPath = 'ffmpeg'
)

$ErrorActionPreference = 'Stop'
$av1 = (Get-Command $Av1SharpPath -CommandType Application -ErrorAction Stop).Source
$h264 = (Get-Command $H264SharpPath -CommandType Application -ErrorAction Stop).Source
$ffmpeg = (Get-Command $FfmpegPath -CommandType Application -ErrorAction Stop).Source
$root = Join-Path (Split-Path -Parent $PSScriptRoot) ('artifacts\siblings-' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $root | Out-Null

function Invoke-CodecCommand([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program failed with code $LASTEXITCODE for $Arguments" }
}

Push-Location -LiteralPath $root
try {
    Invoke-CodecCommand $ffmpeg @('-v','error','-f','lavfi','-i','testsrc2=size=64x64:rate=25','-frames:v','6','-pix_fmt','yuv420p','source.yuv')
    Invoke-CodecCommand $av1 @('encode','source.yuv','video.ivf','--size','64x64','--frames','6','--fps','25')
    Invoke-CodecCommand $av1 @('decode','video.ivf','decoded.yuv')
    Invoke-CodecCommand $h264 @('encode','decoded.yuv','video.h264','--size','64x64','--frames','6','--qp','22')
    Invoke-CodecCommand $h264 @('video.h264','first.yuv')
    Invoke-CodecCommand $av1 @('encode','first.yuv','poster.ivf','--size','64x64')
    Invoke-CodecCommand $av1 @('poster.ivf','poster.png')
    Invoke-CodecCommand $ffmpeg @('-v','error','-i','video.ivf','-c:v','copy','av1.mp4')
    Invoke-CodecCommand $ffmpeg @('-v','error','-r','25','-i','video.h264','-c:v','copy','avc.mp4')
    foreach ($codec in @('av1','avc')) {
        $program = if ($codec -eq 'av1') { $av1 } else { $h264 }
        Invoke-CodecCommand $program @('--info',"$codec.mp4")
        Invoke-CodecCommand $program @("$codec.mp4",$codec,'--frames','0,2-3')
        Invoke-CodecCommand $program @("$codec.mp4","$codec.png",'--at-pct','0.5')
        $names = (Get-ChildItem -LiteralPath $codec -File | Sort-Object Name).Name
        if (($names -join ',') -ne 'frame_00000.png,frame_00002.png,frame_00003.png') {
            throw "Unexpected frame selection for $codec."
        }
        if ((Get-FileHash "$codec.png").Hash -ne (Get-FileHash "$codec/frame_00003.png").Hash) {
            throw "Midpoint selection disagrees with batch extraction for $codec."
        }
    }
    Write-Output "Raw picture exchange and MP4 frame selection passed in $root."
} finally {
    Pop-Location
}
