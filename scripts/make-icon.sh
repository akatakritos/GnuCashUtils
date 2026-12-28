#!/usr/bin/env bash
# Render scripts/icon.svg into an .icns (needs rsvg-convert + iconutil).
# Usage: scripts/make-icon.sh [output.icns]   (default: artifacts/AppIcon.icns)
set -euo pipefail
# Resolve the output path against the caller's cwd before we cd into scripts/
OUT="${1:-$(dirname "$0")/../artifacts/AppIcon.icns}"
mkdir -p "$(dirname "$OUT")"
OUT="$(cd "$(dirname "$OUT")" && pwd)/$(basename "$OUT")"
cd "$(dirname "$0")"
SET="$(mktemp -d)/AppIcon.iconset"
mkdir -p "$SET"
for s in 16 32 128 256 512; do
  rsvg-convert -w $s -h $s icon.svg -o "$SET/icon_${s}x${s}.png"
  rsvg-convert -w $((s*2)) -h $((s*2)) icon.svg -o "$SET/icon_${s}x${s}@2x.png"
done
iconutil -c icns "$SET" -o "$OUT"
echo "Wrote $OUT"
