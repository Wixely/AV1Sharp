param(
    [Parameter(Mandatory)][string]$Decoder,
    [Parameter(Mandatory)][string]$VectorDirectory,
    [Parameter(Mandatory)][string]$Output,
    [string[]]$Groups = @('profile0_core','profile1_core','profile2_core'),
    [ValidateRange(0,100000)][int]$CasesPerGroup = 12,
    [ValidateRange(1,16777216)][int]$MaximumFixtureBytes = 200000,
    [ValidateRange(1,16384)][int]$MaximumWidth = 16384,
    [ValidateRange(1,8704)][int]$MaximumHeight = 8704,
    [ValidateRange(1,35651584)][int]$MaximumDecodedPixels = 35651584,
    [switch]$WithoutGrain,
    [switch]$RequireAll
)

$ErrorActionPreference = 'Stop'
$managed = (Resolve-Path -LiteralPath $Decoder).Path
$vectors = (Resolve-Path -LiteralPath $VectorDirectory).Path
$directory = (New-Item -ItemType Directory -Path $Output).FullName
$binaryHash = (Get-FileHash -LiteralPath $managed).Hash
$digestDirectory = if ($WithoutGrain) { 'md5_no_film_grain' } else { 'md5_ref' }
$csv = Join-Path $directory 'fixtures.csv'

foreach ($group in $Groups) {
    if ($group -notmatch '^[a-z0-9_]+$') { throw "Invalid Argon group $group." }
    $corpus = Join-Path $vectors $group
    $streamDirectory = Join-Path $corpus 'streams'
    $files = @(Get-ChildItem -LiteralPath $streamDirectory -File -Filter '*.obu' |
        Where-Object Length -LE $MaximumFixtureBytes | Sort-Object Name)
    if ($CasesPerGroup) { $files = @($files | Select-Object -First $CasesPerGroup) }
    if ($files.Count -eq 0) { throw "No Argon fixtures matched the selection in $group." }
    foreach ($stream in $files) {
        $name = $stream.BaseName
        $referenceScript = Join-Path $corpus "ref_cmd/$name.sh"
        $referenceDigest = Join-Path $corpus "$digestDirectory/$name.md5"
        $log = Join-Path $directory "$group-$name.log"
        $expected = $null
        $actual = $null
        $frames = $null
        $command = $null
        $format = $null
        $point = 0
        $exitCode = $null
        $outcome = 'Missing published reference'
        if ((Test-Path -LiteralPath $referenceScript -PathType Leaf) -and (Test-Path -LiteralPath $referenceDigest -PathType Leaf)) {
            # Read the declarative decoder switches. The corpus shell scripts are never executed.
            $reference = Get-Content -LiteralPath $referenceScript -Raw
            $format = if ($reference -match '\s--annexb\b') { 'annexb' } else { 'obu' }
            if ($reference -match '\s--(?:oppoint|operating-point)(?:=|\s+)(\d+)') { $point = [int]$Matches[1] }
            $digest = Get-Content -LiteralPath $referenceDigest -TotalCount 1
            if ($digest -match '^([0-9a-f]{32})\s+') {
                $expected = $Matches[1]
                $command = @('--hash-av1-elementary',$stream.FullName,$format,$point,[string](!$WithoutGrain),
                    $MaximumWidth,$MaximumHeight,$MaximumDecodedPixels)
                $ErrorActionPreference = 'Continue'
                $result = & $managed @command 2> $log
                $exitCode = $LASTEXITCODE
                $ErrorActionPreference = 'Stop'
                if ($exitCode) { $outcome = 'Rejected' }
                elseif ($result -match '^(\d+) MD5=([0-9a-f]{32})$') {
                    $frames = [int]$Matches[1]
                    $actual = $Matches[2]
                    $outcome = if ($actual -ieq $expected) { 'Pass' } else { 'Sample mismatch' }
                } else { $outcome = 'Unexpected report' }
            }
        }

        [pscustomobject]@{
            Group = $group
            Vector = $name
            Provenance = 'https://aomedia.org/av1-video-decoder-verification-tool/'
            StreamSHA256 = (Get-FileHash -LiteralPath $stream.FullName).Hash
            ManagedSHA256 = $binaryHash
            Framing = $format
            OperatingPoint = $point
            FilmGrain = !$WithoutGrain
            Frames = $frames
            ExpectedMD5 = $expected
            ActualMD5 = $actual
            ExitCode = $exitCode
            Command = $(if ($command) { ConvertTo-Json -InputObject $command -Compress })
            Outcome = $outcome
        } | Export-Csv -LiteralPath $csv -NoTypeInformation -Append
    }
}
if (!(Test-Path -LiteralPath $csv)) { throw 'No Argon fixtures matched the selection.' }
$report = Import-Csv -LiteralPath $csv
$report | Group-Object Group,Outcome | Select-Object Count,Name
if ($RequireAll -and ($report | Where-Object Outcome -NE 'Pass')) {
    throw "Some Argon cases did not match their published digests. See $csv."
}
