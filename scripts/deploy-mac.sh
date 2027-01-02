#!/usr/bin/env bash
# Install the packaged artifacts/GnuCashUtils.app, replacing any existing copy.
# Build it first with scripts/package-mac.sh (`just deploy` does both).
# Usage: scripts/deploy-mac.sh [dest-dir]   (default: /Applications)
set -euo pipefail
cd "$(dirname "$0")/.."

DEST="${1:-/Applications}"
TARGET="$DEST/GnuCashUtils.app"
STAGED="$DEST/.GnuCashUtils.app.new"

# Assemblies load lazily, so swapping the bundle under a running app can crash it
if pgrep -f "^$TARGET/Contents/MacOS/" >/dev/null; then
  echo "GnuCashUtils is running from $DEST. Quit it and try again." >&2
  exit 1
fi

# Copy first, then swap, so a failed copy leaves the installed app alone
trap 'rm -rf "$STAGED"' EXIT
rm -rf "$STAGED"
ditto artifacts/GnuCashUtils.app "$STAGED"
rm -rf "$TARGET"
mv "$STAGED" "$TARGET"

echo "Installed $TARGET"
