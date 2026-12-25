#!/bin/sh
# Builds Virox Drone: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
# 2048: the size its four textures have had since 0.1.0 (the framework's default became 1024 in 0.1.23)
sh ../../framework/tools/build_monster.sh model viroxdrone src/ViroxDrone/Assets 2048
dotnet build -c Release src/ViroxDrone -v q -nologo
ls -la src/ViroxDrone/bin/Release/netstandard2.1/ViroxDrone.dll src/ViroxDrone/Assets/viroxdrone
