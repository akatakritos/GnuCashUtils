#!/usr/bin/env bash
# Restore and build the whole solution in Release.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet restore GnuCashUtils.sln
dotnet build GnuCashUtils.sln --configuration Release --no-restore
