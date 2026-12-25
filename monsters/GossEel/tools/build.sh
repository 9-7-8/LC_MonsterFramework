#!/bin/sh
# Builds Goss Eel: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
# 2048: the size its skin has had since 0.1.0 (the framework's default became 1024 in 0.1.23)
sh ../../framework/tools/build_monster.sh model gosseel src/GossEel/Assets 2048
dotnet build -c Release src/GossEel -v q -nologo
ls -la src/GossEel/bin/Release/netstandard2.1/GossEel.dll src/GossEel/Assets/gosseel
