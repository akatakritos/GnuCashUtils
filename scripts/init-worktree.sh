#!/usr/bin/env bash
# Copy dev config + database (dev/home) from the primary checkout into this worktree.
# Usage: scripts/init-worktree.sh
set -euo pipefail
cd "$(dirname "$0")/.."

primary="$(git worktree list --porcelain | awk '/^worktree /{print substr($0, 10); exit}')"
here="$(git rev-parse --show-toplevel)"
if [ "$primary" = "$here" ]; then
  echo "This is the primary checkout; nothing to do." >&2
  exit 0
fi
src="$primary/dev/home"
[ -d "$src" ] || { echo "No $src to copy from." >&2; exit 1; }
mkdir -p "$here/dev/home"
# Everything except logs
for f in "$src"/*; do
  [ "$(basename "$f")" = "logs" ] && continue
  cp -Rv "$f" "$here/dev/home/"
done
