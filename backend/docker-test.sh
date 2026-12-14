#!/usr/bin/env bash
# Backend testlerini .NET 8 SDK konteynerinde çalıştırır (Windows Akıllı Uygulama Denetimi yerel derlemeyi engellediğinde).
# Kullanım (proje kökünden): bash backend/docker-test.sh ["dotnet test filtresi"]
set -e
cd "$(dirname "$0")/.."
root="$(pwd -W 2>/dev/null || pwd)"
MSYS_NO_PATHCONV=1 docker run --rm -e FILTER="${1:-}" \
  -v "$root/backend:/repo/backend:ro" -v "$root/samples:/repo/samples:ro" \
  mcr.microsoft.com/dotnet/sdk:8.0 bash -c '
    mkdir /work && cp -r /repo/backend /repo/samples /work/ && cd /work/backend &&
    find . -type d \( -name bin -o -name obj \) -prune -exec rm -rf {} + &&
    dotnet test Sds.Tests --logger "console;verbosity=normal" ${FILTER:+--filter "$FILTER"}'
