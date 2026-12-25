#!/usr/bin/env bash
# Full PR gate: build then test. Used by GitHub Actions; run locally to reproduce.
set -euo pipefail
"$(dirname "$0")/build.sh"
"$(dirname "$0")/test.sh"
