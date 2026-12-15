#!/usr/bin/env bash
# Compile check of the game's C# without Unity. Needs the .NET SDK (8 or newer) and the network
# once (NuGet: UnityEngine.Modules 2021.3.33). Prints every compiler error except two known ones:
# FrameTiming.cpuMainThreadFrameTime / cpuRenderThreadFrameTime exist in Unity 6 but not in the
# 2021.3 reference assemblies. Exit code 1 if anything else fails.
# In the Kiro sandbox set HOME, DOTNET_CLI_HOME, NUGET_PACKAGES and TMPDIR to writable folders first.
set -uo pipefail
cd "$(dirname "$0")"
python3 make_shims.py
out=$(dotnet build --no-incremental -nologo -v q 2>&1)
errors=$(echo "$out" | grep "error CS" | grep -v -E "cpuMainThreadFrameTime|cpuRenderThreadFrameTime" | sed 's/ \[.*csproj\]$//' | sort -u)
if [ -n "$errors" ]; then echo "$errors"; exit 1; fi
if ! echo "$out" | grep -q -E "error CS|Build succeeded"; then echo "$out" | tail -20; exit 1; fi
echo "compile check ok (the 2 known Unity 6-only FrameTiming errors are ignored)"
