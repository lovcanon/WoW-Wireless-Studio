#!/bin/sh
set -eu

root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root"

swift build -c release --product WoWWirelessStudio

app="$root/dist/WoWWirelessStudio.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

cp ".build/release/WoWWirelessStudio" "$app/Contents/MacOS/WoWWirelessStudio"
cp "macos/Resources/Info.plist" "$app/Contents/Info.plist"

codesign --force --sign - "$app"

echo "Built $app"
