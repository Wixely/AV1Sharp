#!/usr/bin/env bash
set -euo pipefail
version=$(jq -er .sdk.version global.json)
expected=577d0eb17fec33d029104c5c63a1ab0accc3e28776274abef2218dbac5af18d2109b5406d26b31d76f5c245215e3ba0926a94c20246c672c41847c9e1eb1dc50
sdk="$RUNNER_TEMP/av1sharp-sdk"
archive="$RUNNER_TEMP/sdk.tar.gz"
mkdir "$sdk"
curl -fsSL --retry 3 "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-linux-x64.tar.gz" -o "$archive"
printf '%s  %s\n' "$expected" "$archive" | sha512sum -c -
tar -xzf "$archive" -C "$sdk"
printf '%s\n' "$sdk" >> "$GITHUB_PATH"
printf 'DOTNET_ROOT=%s\n' "$sdk" >> "$GITHUB_ENV"
