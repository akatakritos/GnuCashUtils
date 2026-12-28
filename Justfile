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
publish:
    scripts/package-mac.sh

# Copy dev config + database (dev/home) from the primary checkout into this worktree
init-worktree:
    scripts/init-worktree.sh

# Copy the current config's database to a timestamped backup next to it
backup:
    scripts/backup-db.sh
