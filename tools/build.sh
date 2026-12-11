#!/bin/sh
# Builds Virox Drone: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
sh ../monster-framework/tools/build_monster.sh model viroxdrone src/ViroxDrone/Assets
dotnet build -c Release src/ViroxDrone -v q -nologo
ls -la src/ViroxDrone/bin/Release/netstandard2.1/ViroxDrone.dll src/ViroxDrone/Assets/viroxdrone
