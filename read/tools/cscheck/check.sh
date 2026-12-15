#!/usr/bin/env bash
# Compile check of the game's C# without Unity. Needs the .NET SDK (8 or newer) and the network
# once (NuGet: UnityEngine.Modules 2021.3.33). Prints every compiler error except two known ones:
# FrameTiming.cpuMainThreadFrameTime / cpuRenderThreadFrameTime exist in Unity 6 but not in the
# 2021.3 reference assemblies. Exit code 1 if anything else fails.
set -uo pipefail
cd "$(dirname "$0")"
# The Kiro sandbox's home is read-only ("Read-only file system: /root/.dotnet"): use writable
# folders next to the repository unless the caller set them.
if ! touch "${HOME:-/nonexistent}/.cscheck_probe" 2> /dev/null; then
  W="${CSCHECK_WORK:-$(cd ../../../.. && pwd)/work}"
  mkdir -p "$W/dotnethome" "$W/nuget" "$W/tmp"
  export HOME="$W/dotnethome" DOTNET_CLI_HOME="$W/dotnethome" NUGET_PACKAGES="${NUGET_PACKAGES:-$W/nuget}" TMPDIR="$W/tmp"
else
  rm -f "$HOME/.cscheck_probe"
fi
python3 make_shims.py
out=$(dotnet build --no-incremental -nologo -v q 2>&1)
errors=$(echo "$out" | grep "error CS" | grep -v -E "cpuMainThreadFrameTime|cpuRenderThreadFrameTime" | sed 's/ \[.*csproj\]$//' | sort -u)
if [ -n "$errors" ]; then echo "$errors"; exit 1; fi
if ! echo "$out" | grep -q -E "error CS|Build succeeded"; then echo "$out" | tail -20; exit 1; fi
echo "compile check ok (the 2 known Unity 6-only FrameTiming errors are ignored)"
