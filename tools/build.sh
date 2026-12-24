#!/bin/sh
# Builds Goss Eel: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
sh ../monster-framework/tools/build_monster.sh model gosseel src/GossEel/Assets
dotnet build -c Release src/GossEel -v q -nologo
ls -la src/GossEel/bin/Release/netstandard2.1/GossEel.dll src/GossEel/Assets/gosseel
