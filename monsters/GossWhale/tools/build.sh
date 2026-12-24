#!/bin/sh
# Builds Goss Whale: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
sh ../monster-framework/tools/build_monster.sh model gosswhale src/GossWhale/Assets
dotnet build -c Release src/GossWhale -v q -nologo
ls -la src/GossWhale/bin/Release/netstandard2.1/GossWhale.dll src/GossWhale/Assets/gosswhale
