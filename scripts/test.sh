#!/usr/bin/env bash
# Run all tests (unit + headless UI) against an already-built Release solution.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet test GnuCashUtils.sln --configuration Release --no-build --verbosity normal
