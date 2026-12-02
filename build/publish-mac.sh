#!/usr/bin/env bash
#
# Builds WebhookTester.app for Apple Silicon Macs and zips it.
#
# NOT VERIFIED. This script was written on Windows with no Mac available to run it.
# Run it on a Mac with the .NET 10 SDK installed, and expect to adjust it.
#
# Output: artifacts/publish/osx-arm64/WebhookTester-osx-arm64.zip
#
# The app is signed ad hoc, which Apple Silicon requires before any program will run.
# It is not notarised, so the first launch needs right-click, Open.

set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/src/WebhookTester.App/WebhookTester.App.csproj"
out="$root/artifacts/publish/osx-arm64"
app="$out/WebhookTester.app"

rm -rf "$out"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

dotnet publish "$project" \
    -c Release \
    -r osx-arm64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:DebugType=none \
    -o "$out/bin"

cp "$out/bin/WebhookTester" "$app/Contents/MacOS/WebhookTester"
chmod +x "$app/Contents/MacOS/WebhookTester"

cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>Webhook Tester</string>
    <key>CFBundleDisplayName</key>
    <string>Webhook Tester</string>
    <key>CFBundleIdentifier</key>
    <string>local.webhooktester</string>
    <key>CFBundleExecutable</key>
    <string>WebhookTester</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>1.0.0</string>
    <key>CFBundleVersion</key>
    <string>1.0.0</string>
    <key>LSMinimumSystemVersion</key>
    <string>11.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>
</dict>
</plist>
PLIST

codesign --force --deep --sign - "$app"

(cd "$out" && ditto -c -k --keepParent WebhookTester.app WebhookTester-osx-arm64.zip)

echo "Built $out/WebhookTester-osx-arm64.zip"
