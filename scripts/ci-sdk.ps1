$ErrorActionPreference = 'Stop'
$version = (Get-Content -Raw -LiteralPath 'global.json' | ConvertFrom-Json).sdk.version
$expected = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
$sdk = Join-Path $env:RUNNER_TEMP 'av1sharp-sdk'
$archive = Join-Path $env:RUNNER_TEMP 'sdk.zip'
New-Item -ItemType Directory -Path $sdk | Out-Null
curl.exe -fsSL --retry 3 "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x64.zip" -o $archive
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -Algorithm SHA512 -LiteralPath $archive).Hash -ne $expected) {
    throw 'Check the Windows SDK version and SHA-512 digest against the .NET release metadata.'
}
tar.exe -xf $archive -C $sdk
if ($LASTEXITCODE -ne 0) { throw 'SDK extraction failed.' }
Add-Content -Encoding UTF8 -LiteralPath $env:GITHUB_PATH -Value $sdk
Add-Content -Encoding UTF8 -LiteralPath $env:GITHUB_ENV -Value "DOTNET_ROOT=$sdk"
