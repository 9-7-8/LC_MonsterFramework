#!/bin/sh
# Builds a monster's asset bundle from its model folder (a rigged .fbx, its textures, optional sounds) in Company R&D's
# Unity project (Assets/MonsterFramework, kept out of that repo's git by its .git/info/exclude), and copies the bundle to
# the monster mod. Run: sh tools/build_monster.sh <model folder> <bundle name> <output folder> [texture size]
# e.g. sh tools/build_monster.sh example/model crawler example/src/Crawler/Assets
# Texture size: the largest side of any texture, 1024 unless given (256, 512, 1024, 2048 or 4096). A 2048 texture takes
# four times the memory of a 1024 one for the whole session: ask for it only when the monster looks worse without.
set -e
F="$(cd "$(dirname "$0")/.." && pwd)"
MODEL="$(cd "$1" && pwd)"; NAME="$2"; OUT="$3"; SIZE="${4:-1024}"
[ -n "$NAME" ] && [ -n "$OUT" ] || { echo "usage: build_monster.sh <model folder> <bundle name> <output folder> [texture size]"; exit 2; }
U="$F/../../lethal-company/unity-project"   # next to this repo (F is its framework/ folder)
# Batch-mode Unity gets its licence token only from a running Unity Hub (an MSIX app on the laptop, not in Program Files):
# without it Unity says "No valid Unity Editor license found". Start the Hub if it isn't running (2026-12-17).
if ! tasklist //FI "IMAGENAME eq Unity Hub.exe" //NH | grep -qi "unity hub"; then
  echo "starting Unity Hub for the licence"; explorer.exe 'shell:AppsFolder\UnityTechnologies.UnityHub_2vrhnee42bhxm!UnityHub' || true; sleep 30
fi
rm -rf "$U/Assets/MonsterFramework" "$U/Assets/MonsterFramework.meta" "$U/MonsterBuild"
mkdir -p "$U/Assets/MonsterFramework/Editor" "$U/Assets/MonsterFramework/Monster"
cp "$F/unity/MonsterBundleBuilder.cs" "$U/Assets/MonsterFramework/Editor/"
find "$MODEL" -maxdepth 2 -type f \( -iname '*.fbx' -o -iname '*.png' -o -iname '*.jpg' -o -iname '*.tga' -o -iname '*.wav' -o -iname '*.ogg' -o -iname '*.mp3' -o -iname 'glow.txt' \) \
  -exec cp {} "$U/Assets/MonsterFramework/Monster/" \;
"/c/Program Files/Unity/Hub/Editor/2022.3.62f2/Editor/Unity.exe" -batchmode -projectPath "$(cygpath -w "$U")" \
  -executeMethod MonsterBundleBuilder.Build -quit -logFile "$(cygpath -w "$U/monster-build.log")" -monsterBundle "$NAME" -monsterTexture "$SIZE" || true
if ! grep -q "MONSTER BUNDLE OK" "$U/monster-build.log"; then grep -E "error|Exception" "$U/monster-build.log" | head -20; echo "BUNDLE FAILED"; exit 1; fi
mkdir -p "$OUT"
cp "$U/MonsterBuild/$NAME" "$OUT/$NAME"
cat "$U/MonsterBuild/build-report.txt"
# leave nothing of the monster in the shared Unity project
rm -rf "$U/Assets/MonsterFramework" "$U/Assets/MonsterFramework.meta" "$U/MonsterBuild"
ls -la "$OUT/$NAME"
