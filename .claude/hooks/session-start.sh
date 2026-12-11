#!/usr/bin/env bash
# SessionStart hook: provisions the .NET SDK in Claude Code cloud sessions.
# Does nothing in local sessions.
set -euo pipefail

[ "${CLAUDE_CODE_REMOTE:-}" = "true" ] || exit 0

dotnet_root="$HOME/.dotnet"

has_sdk() {
    # global.json requires SDK 10.0.300 or a later feature band.
    "$1" --list-sdks 2>/dev/null | grep -Eq '^10\.0\.([3-9][0-9]{2})'
}

dotnet_cmd=""
if command -v dotnet >/dev/null 2>&1 && has_sdk dotnet; then
    dotnet_cmd="dotnet"
elif [ -x "$dotnet_root/dotnet" ] && has_sdk "$dotnet_root/dotnet"; then
    dotnet_cmd="$dotnet_root/dotnet"
else
    installer="$(mktemp)"
    curl -sSfL https://dot.net/v1/dotnet-install.sh -o "$installer"
    bash "$installer" --channel 10.0 --install-dir "$dotnet_root" >/dev/null
    rm -f "$installer"
    dotnet_cmd="$dotnet_root/dotnet"
fi

if [ -n "${CLAUDE_ENV_FILE:-}" ]; then
    {
        echo "export DOTNET_CLI_TELEMETRY_OPTOUT=1"
        echo "export DOTNET_NOLOGO=1"
        if [ "$dotnet_cmd" = "$dotnet_root/dotnet" ]; then
            echo "export DOTNET_ROOT=\"$dotnet_root\""
            echo "export PATH=\"$dotnet_root:\$PATH\""
        fi
    } >> "$CLAUDE_ENV_FILE"
fi

# Warm the NuGet cache so the first build is fast.
cd "${CLAUDE_PROJECT_DIR:-.}"
DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 "$dotnet_cmd" restore CaelithasEngine.slnx >/dev/null
