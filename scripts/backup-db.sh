#!/usr/bin/env bash
# Copy the current config's database to a timestamped backup next to it.
# Config dir is $GNUCASHUTILS_CONFIG_DIR, defaulting to dev/home.
# Usage: scripts/backup-db.sh
set -euo pipefail
cd "$(dirname "$0")/.."

dir="${GNUCASHUTILS_CONFIG_DIR:-dev/home}"
cfg="$dir/config.yml"
[ -f "$cfg" ] || { echo "No config at $cfg" >&2; exit 1; }
db="$(sed -nE 's/^database:[[:space:]]*"?([^"#]*[^"#[:space:]])"?.*/\1/p' "$cfg" | head -1)"
[ -n "$db" ] || { echo "No 'database:' in $cfg" >&2; exit 1; }
case "$db" in /*) ;; *) db="$dir/$db" ;; esac
[ -f "$db" ] || { echo "Database not found: $db" >&2; exit 1; }
dest="$db.$(date +%Y%m%d-%H%M%S).bak"
cp -v "$db" "$dest"
