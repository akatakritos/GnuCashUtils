#!/usr/bin/env bash
# Build a local-use macOS .app bundle (unsigned apart from an ad-hoc signature).
# Usage: scripts/package-mac.sh [rid]   (default: auto-detect arch; e.g. osx-arm64 / osx-x64)
# Output: artifacts/GnuCashUtils.app  -- drag to /Applications.
set -euo pipefail
cd "$(dirname "$0")/.."

RID="${1:-}"
if [ -z "$RID" ]; then
  [ "$(uname -m)" = "arm64" ] && RID="osx-arm64" || RID="osx-x64"
fi

APP_NAME="GnuCashUtils"
OUT="artifacts"
APP="$OUT/$APP_NAME.app"
PUBLISH="$OUT/publish-$RID"

rm -rf "$APP" "$PUBLISH"
dotnet publish GnuCashUtils/GnuCashUtils.csproj -c Release -r "$RID" --self-contained true -o "$PUBLISH"

# Version stamped into Info.plist (shown in Finder's Get Info): <Version> from the csproj + short git sha
VERSION="$(dotnet msbuild GnuCashUtils/GnuCashUtils.csproj -getProperty:Version)"
BUILD="$(git rev-parse --short HEAD 2>/dev/null || echo 1)"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUBLISH/." "$APP/Contents/MacOS/"

# Icon is generated from scripts/icon.svg (needs rsvg-convert: brew install librsvg)
scripts/make-icon.sh "$APP/Contents/Resources/AppIcon.icns"
ICON_KEY="<key>CFBundleIconFile</key><string>AppIcon</string>"

cat > "$APP/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$APP_NAME</string>
  <key>CFBundleDisplayName</key><string>$APP_NAME</string>
  <key>CFBundleIdentifier</key><string>io.theburkes.gnucashutils</string>
  <key>CFBundleExecutable</key><string>$APP_NAME</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$BUILD</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
  $ICON_KEY
</dict>
</plist>
EOF

# Ad-hoc sign so Apple Silicon will run it
codesign --force --deep --sign - "$APP"

echo "Built $APP"
