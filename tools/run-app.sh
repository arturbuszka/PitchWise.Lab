#!/usr/bin/env bash
# Starts PitchWise.App with the CUDA 12 libraries on the path, so the foosball detector runs on the GPU
# (without them it falls back to CPU, ~10x slower). Another library directory: CUDA_LIBS=... tools/run-app.sh
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
libs="${CUDA_LIBS:-$(ls -d ~/cuda12-libs/lib/python3*/site-packages/nvidia/*/lib 2>/dev/null | paste -sd: || true)}"
if [ -n "$libs" ]; then export LD_LIBRARY_PATH="$libs${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"; fi
exec dotnet run --project "$repo/src/PitchWise.App" -c Release "$@"
