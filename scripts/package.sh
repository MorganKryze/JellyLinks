#!/usr/bin/env bash
# Builds one plugin ZIP (DLL + meta.json + icon) per Jellyfin version, from a single multi-target build.
# Usage: scripts/package.sh 0.3.1
#   → dist/Jellyfin.Plugin.JellyLinks_10.11.zip (net9.0, targetAbi 10.11.10.0)
#   → dist/Jellyfin.Plugin.JellyLinks_12.zip    (net10.0, targetAbi 12.0.0.0)
set -euo pipefail
version="${1:?usage: scripts/package.sh <version, e.g. 0.3.1>}"
full="${version}.0"
root="$(cd "$(dirname "$0")/.." && pwd)"
dist="$root/dist"
rm -rf "$dist"
mkdir -p "$dist"

# Everything but the final key=value lines goes to stderr: the CI appends stdout to $GITHUB_OUTPUT.
dotnet build "$root/Jellyfin.Plugin.JellyLinks/JellyLinks.csproj" --configuration Release --no-incremental --nologo -v q \
  -p:Version="$full" -p:AssemblyVersion="$full" -p:FileVersion="$full" >&2

echo "version=$full"
# jellyfin series, target framework, targetAbi
for target in "10.11 net9.0 10.11.10.0" "12 net10.0 12.0.0.0"; do
  read -r series tfm abi <<< "$target"
  stage="$dist/stage-$series"
  zip="$dist/Jellyfin.Plugin.JellyLinks_$series.zip"
  mkdir -p "$stage"
  cp "$root/Jellyfin.Plugin.JellyLinks/bin/Release/$tfm/Jellyfin.Plugin.JellyLinks.dll" "$stage/" >&2
  cp "$root/assets/icon.png" "$stage/" >&2

  # Jellyfin reads these keys case-sensitively (camelCase): PascalCase ones are silently ignored.
  jq -n --arg ver "$full" --arg abi "$abi" --arg ts "$(date -u +%Y-%m-%dT%H:%M:%S)" '{
    guid: "5b0f6e0c-2d4b-4f5e-9a57-3c1d8e7a4b21",
    name: "JellyLinks",
    version: $ver,
    timestamp: $ts,
    targetAbi: $abi,
    changelog: "",
    autoUpdate: true,
    imagePath: "icon.png",
    assemblies: ["Jellyfin.Plugin.JellyLinks.dll"]
  }' > "$stage/meta.json"

  (cd "$stage" && zip -q -X "$zip" Jellyfin.Plugin.JellyLinks.dll meta.json icon.png) >&2
  checksum="$( (md5sum "$zip" 2>/dev/null || md5 -r "$zip") | awk '{print toupper($1)}')"
  echo "checksum_${series//./_}=$checksum"
done
