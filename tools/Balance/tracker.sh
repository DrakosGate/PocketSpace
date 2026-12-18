#!/usr/bin/env bash
# Rebuild the local workbook from the issue ledger and optional private round exports.
set -euo pipefail
cd "$(dirname "$0")/../.."
runtime="${CODEX_NODE_ROOT:-$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/node}"
work=tools/Balance/bin/track
out=outputs/pocketspace-support-20261219
mkdir -p "$work" "$out"
if [[ ! -x "$runtime/bin/node" || ! -d "$runtime/node_modules/@oai/artifact-tool" ]]; then
    echo "Set CODEX_NODE_ROOT to the Codex Node runtime with @oai/artifact-tool." >&2
    exit 1
fi
if [[ ! -e "$work/node_modules" ]]; then
    ln -s "$runtime/node_modules" "$work/node_modules"
fi
dotnet build tools/Balance -c Release -m:1 -v:q
dotnet tools/Balance/bin/Release/net10.0/Balance.dll catalog > "$work/catalog.json"
cp tools/Balance/tracker.mjs "$work/"
if [[ $# == 0 && -d "$work/logs" ]]; then
    shopt -s nullglob
    set -- "$work"/logs/player-*.jsonl
fi
file=PocketSpace-Balance.xlsx
if [[ $# == 0 ]]; then file=PocketSpace-Coverage.xlsx; fi
"$runtime/bin/node" "$work/tracker.mjs" "$work/$file" "$@"
cp "$work/$file" "$out/$file"
echo "$out/$file"
