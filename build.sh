#!/usr/bin/env sh
# The one repo build command (ADR 0029). Usage: ./build.sh [check|build|test|ci] [--configuration Release]
set -e
root="$(cd "$(dirname "$0")" && pwd)"
exec dotnet run --project "$root/eng/Build/DotNetGE.Build.csproj" -- "$@"
