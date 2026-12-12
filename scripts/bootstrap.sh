#!/usr/bin/env bash
#
# Prepare a Seniority Factory checkout for local development on Linux or macOS.
# This script deliberately does not install tools or create configuration with
# secrets. It is safe to run repeatedly.

set -Eeuo pipefail
IFS=$'\n\t'

SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
REPO_ROOT="$(CDPATH= cd -- "$SCRIPT_DIR/.." && pwd -P)"
SOLUTION="$REPO_ROOT/Factory.sln"
GLOBAL_JSON="$REPO_ROOT/global.json"

if [[ -t 1 ]]; then
    COLOR_RESET=$'\033[0m'
    COLOR_CYAN=$'\033[36m'
    COLOR_GREEN=$'\033[32m'
    COLOR_YELLOW=$'\033[33m'
    COLOR_RED=$'\033[31m'
else
    COLOR_RESET=""
    COLOR_CYAN=""
    COLOR_GREEN=""
    COLOR_YELLOW=""
    COLOR_RED=""
fi

step() { printf '%s==> %s%s\n' "$COLOR_CYAN" "$*" "$COLOR_RESET"; }
ok() { printf '    %sOK%s %s\n' "$COLOR_GREEN" "$COLOR_RESET" "$*"; }
warn() { printf '    %sWARN%s %s\n' "$COLOR_YELLOW" "$COLOR_RESET" "$*" >&2; }
fail() {
    local message="$1"
    local exit_code="${2:-1}"
    printf '\n%sERROR%s %s\n' "$COLOR_RED" "$COLOR_RESET" "$message" >&2
    exit "$exit_code"
}

usage() {
    cat <<'EOF'
Usage: ./scripts/bootstrap.sh

Validates local prerequisites, creates data/ and docs/factory/, then restores,
builds, and tests Factory.sln in Release configuration. The script is
idempotent and does not install tools or require API credentials.
EOF
}

run_checked() {
    local description="$1"
    local status
    shift

    step "$description"
    if "$@"; then
        return 0
    else
        status=$?
        fail "$description failed (exit code $status)." "$status"
    fi
}

if [[ $# -gt 0 ]]; then
    case "$1" in
        -h|--help)
            usage
            exit 0
            ;;
        *)
            usage >&2
            fail "Unknown option: $1" 2
            ;;
    esac
fi

cd "$REPO_ROOT"

printf '\nSeniority Factory bootstrap\nRepo: %s\n\n' "$REPO_ROOT"

[[ -f "$SOLUTION" ]] || fail "Factory.sln was not found at $SOLUTION."
[[ -f "$GLOBAL_JSON" ]] || fail "global.json was not found at $GLOBAL_JSON."
[[ -d "$REPO_ROOT/src/Factory.CLI" ]] || fail "src/Factory.CLI directory was not found."

step "Checking required prerequisites"

if ! command -v dotnet >/dev/null 2>&1; then
    fail "The .NET SDK is required. Install the version declared in global.json, then open a new terminal."
fi

# Invoking dotnet from the repository root makes the SDK resolver apply
# global.json (including its rollForward policy). Do not independently guess
# compatibility from the machine-wide SDK list.
# Use a more robust extraction: match "sdk" object then "version" key.
required_sdk="$(awk -F '"' '
    /"sdk"[[:space:]]*:[[:space:]]*{/ { in_sdk=1 }
    in_sdk && /"version"[[:space:]]*:/ { print $4; exit }
' "$GLOBAL_JSON")"
[[ -n "$required_sdk" ]] || fail "Could not read sdk.version from global.json."

if ! selected_sdk="$(dotnet --version)"; then
    fail "dotnet could not resolve the SDK requested by global.json ($required_sdk). Run 'dotnet --list-sdks' and install a compatible SDK."
fi
selected_sdk="${selected_sdk%%$'\r'*}"
selected_sdk="${selected_sdk%%$'\n'*}"
[[ -n "$selected_sdk" ]] || fail "dotnet returned an empty SDK version."
ok ".NET SDK $selected_sdk selected for global.json ($required_sdk)"

if ! command -v git >/dev/null 2>&1; then
    fail "Git is required. Install Git and ensure 'git' is available on PATH."
fi
if ! git_version="$(git --version)"; then
    fail "Git is present but could not be executed."
fi
ok "$git_version"

opa_available=false
if command -v opa >/dev/null 2>&1; then
    if opa_version="$(opa version 2>/dev/null)"; then
        opa_version="${opa_version%%$'\r'*}"
        opa_version="${opa_version%%$'\n'*}"
        ok "Optional OPA available: $opa_version"
        opa_available=true
    else
        warn "Optional OPA was found but could not be run; policy tests will be skipped."
    fi
else
    warn "Optional OPA is not installed; local policy tests will be skipped. CI installs OPA."
fi

if command -v gh >/dev/null 2>&1; then
    if gh_version="$(gh --version 2>/dev/null)"; then
        gh_version="${gh_version%%$'\r'*}"
        gh_version="${gh_version%%$'\n'*}"
        ok "Optional GitHub CLI available: $gh_version"
    else
        warn "Optional GitHub CLI was found but could not be run."
    fi
else
    warn "Optional GitHub CLI is not installed; it is not needed for local development."
fi

step "Creating local working directories"
mkdir -p "$REPO_ROOT/data" "$REPO_ROOT/docs/factory"
ok "data/ and docs/factory/ are ready"

run_checked "Restoring NuGet packages" dotnet restore "$SOLUTION"
run_checked "Building Factory.sln in Release" dotnet build "$SOLUTION" -c Release --no-restore
run_checked "Running .NET tests" dotnet test "$SOLUTION" -c Release --no-build --no-restore

if [[ "$opa_available" == true && -d "$REPO_ROOT/policies" ]]; then
    run_checked "Running optional OPA policy tests" opa test "$REPO_ROOT/policies" -v
fi

printf '\n%sBootstrap completed successfully.%s\n\n' "$COLOR_GREEN" "$COLOR_RESET"
cat <<'EOF'
Next step (offline demo):
  dotnet run --project src/Factory.CLI -c Release --no-build -- demo --offline

For the full operating guide, see docs/RUNBOOK.md.
EOF
