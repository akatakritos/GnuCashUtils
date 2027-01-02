default:
    @just --list

# Build the whole solution
build:
    dotnet build GnuCashUtils.sln

# Run unit tests and UI (headless) tests
test:
    dotnet test GnuCashUtils.Tests
    dotnet test GnuCashUtils.UiTests

# Package the macOS .app bundle into artifacts/
package:
    scripts/package-mac.sh

# Package the app and install it to /Applications, replacing the existing copy
publish: package
    scripts/deploy-mac.sh

# Copy dev config + database (dev/home) from the primary checkout into this worktree
init-worktree:
    scripts/init-worktree.sh

# Copy the current config's database to a timestamped backup next to it
backup:
    scripts/backup-db.sh
