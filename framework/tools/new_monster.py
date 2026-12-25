"""python -I tools/new_monster.py "<Monster Name>" [options]
Makes a new monster mod folder in this repo (monsters/<Name>/) from the Scuttler example: the plugin with its spec
filled in from the options, an empty mechanic to fill in, the csproj, a model/ folder for the rigged model (.fbx, its
textures, sounds named idle/notice/attack/hurt/die or anything
the mechanic plays, and an optional glow.txt), and a build script. Then:
  1. put the model in monsters/<Name>/model/
  2. sh tools/build.sh   (in the new folder: builds the bundle with Unity, then the DLL)
Options (all optional; each becomes a setting players can change):
  --health 3 --damage 30 --speed 3.5 --chase 6.5 --where Inside|Outside|Daytime --spawns "All = 20"
  --power 1 --max 2 --style Hunter|Ambusher|Skittish|Neutral --line "Was killed by a ..." --tier -1 --description "..."
"""
import argparse, os, re, shutil, sys

F = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ap = argparse.ArgumentParser()
ap.add_argument("name")
ap.add_argument("--health", type=int, default=3); ap.add_argument("--damage", type=int, default=30)
ap.add_argument("--speed", type=float, default=3.5); ap.add_argument("--chase", type=float, default=6.5)
ap.add_argument("--where", default="Inside", choices=["Inside", "Outside", "Daytime"])
ap.add_argument("--spawns", default="All = 20"); ap.add_argument("--power", type=float, default=1.0)
ap.add_argument("--max", type=int, default=2); ap.add_argument("--style", default="Hunter", choices=["Hunter", "Ambusher", "Skittish", "Neutral"])
ap.add_argument("--line", default=None); ap.add_argument("--tier", type=int, default=-1)
ap.add_argument("--description", default=None)
a = ap.parse_args()

cls = re.sub(r"[^A-Za-z0-9]", "", a.name.title())
if not cls or not cls[0].isalpha(): sys.exit("the name needs to start with a letter")
slug = re.sub(r"[^a-z0-9]+", "-", a.name.lower()).strip("-")
bundle = slug.replace("-", "")
dest = os.path.join(os.path.dirname(F), "monsters", cls)   # F is the repo's framework/ folder
# a folder holding only the downloaded model (source/) is fine: the model check comes before the build
if os.path.exists(dest) and set(os.listdir(dest)) - {"source"}: sys.exit(dest + " already exists")

def q(s): return '"' + s.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n") + '"'
def f(x): return (str(x) if "." in str(x) else str(x) + ".0") + "f"

src = os.path.join(dest, "src", cls)
os.makedirs(src); os.makedirs(os.path.join(dest, "model"), exist_ok=True); os.makedirs(os.path.join(dest, "tools"))
ex = os.path.join(F, "example", "src", "Scuttler")
proj = open(os.path.join(ex, "Scuttler.csproj"), encoding="utf-8").read().replace("Scuttler", cls)
open(os.path.join(src, cls + ".csproj"), "w", encoding="utf-8").write(proj)

desc = a.description or f"{a.name.upper()}\n\nNo more is known about it."
open(os.path.join(src, "Plugin.cs"), "w", encoding="utf-8").write(f'''using System.IO;
using BepInEx;
using MonsterFramework;
using UnityEngine;

namespace {cls}
{{
    /// <summary>{a.name}: a monster built on Monster Framework. Its model, textures and sounds are in the asset bundle
    /// "{bundle}" next to the DLL (built from model/ by tools/build.sh). Its own mechanic is in {cls}Mechanic.cs.</summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency(MonsterFramework.Plugin.Guid)]
    public class Plugin : BaseUnityPlugin
    {{
        public const string Guid = "nine78.{bundle}", Name = {q(a.name)}, Version = "0.1.0";

        void Awake()
        {{
            var bundle = AssetBundle.LoadFromFile(Path.Combine(Path.GetDirectoryName(Info.Location), "{bundle}"));
            if (bundle == null) {{ Logger.LogError("The {bundle} bundle is missing: reinstall the mod"); return; }}
            Api.Register(this, new MonsterSpec
            {{
                Name = {q(a.name)},
                Model = bundle.LoadAsset<GameObject>("Monster"),
                Health = {a.health},
                Damage = {a.damage},
                Speed = {f(a.speed)}, ChaseSpeed = {f(a.chase)},
                Where = Where.{a.where},
                Spawns = {q(a.spawns)},
                PowerLevel = {f(a.power)},
                MaxCount = {a.max},
                Behaviour = HuntStyle.{a.style},
                Mechanic = typeof({cls}Mechanic),
                DeathLine = {q(a.line) if a.line else "null"},
                DropTier = {a.tier},
                Description = {q(desc)},
                // every sound in model/, by file name: idle, notice, attack, hurt, die, or the mechanic's own (idle_1, idle_2 … are variants)
                Sounds = MonsterSounds.FromBundle(bundle),
            }});
        }}
    }}
}}
''')
open(os.path.join(src, cls + "Mechanic.cs"), "w", encoding="utf-8").write(f'''using GameNetcodeStuff;
using MonsterFramework;

namespace {cls}
{{
    /// <summary>{a.name}'s own mechanic. Override what it needs (see MonsterMechanic): OnSpawn, OnUpdate (every computer,
    /// every frame), OnOwnerInterval (the owner's decisions; return true to steer it yourself), OnHitPlayer, OnHurt, OnDeath.
    /// Monster is the monster; Monster.SpeedBoost speeds it up or slows it down.</summary>
    public class {cls}Mechanic : MonsterMechanic
    {{
    }}
}}
''')
open(os.path.join(dest, "tools", "build.sh"), "w", encoding="utf-8", newline="\n").write(f'''#!/bin/sh
# Builds {a.name}: the asset bundle from model/ (Unity, through Monster Framework's tools/build_monster.sh), then the DLL.
set -e
R="$(cd "$(dirname "$0")/.." && pwd)"; cd "$R"
# textures are at most 1024 px; add 2048 at the end of the next line only if the monster looks worse without
sh ../../framework/tools/build_monster.sh model {bundle} src/{cls}/Assets
dotnet build -c Release src/{cls} -v q -nologo
ls -la src/{cls}/bin/Release/netstandard2.1/{cls}.dll src/{cls}/Assets/{bundle}
''')
shutil.copy(os.path.join(os.path.dirname(F), "LICENSE"), dest)
with open(os.path.join(dest, ".gitignore"), "w", encoding="utf-8") as g:   # the repo's root .gitignore covers builds and notes
    g.write("# the source model: her art, and its files carry the folder they were saved from\nmodel/\nsource/\n")
open(os.path.join(dest, "model", "PUT-THE-MODEL-HERE.txt"), "w", encoding="utf-8").write(
    "The rigged model (.fbx; Blender: File > Export > FBX), its textures (.png; a normal map with 'normal' in its name),\n"
    "and any sounds (.wav or .ogg): idle, notice (sees a player), attack, hurt, die, or any name its mechanic plays;\n"
    "idle_1, idle_2 ... are variants picked at random. Optional glow.txt makes the texture's bright parts glow (see\n"
    "Monster Framework's unity/MonsterBundleBuilder.cs). No animations needed: Monster Framework moves it.\n"
    "A bone named Head (or Skull, or Neck) turns to look at its prey.\n")
print("made", dest)
print("next: put the model in", os.path.join(dest, "model"), "then: sh tools/build.sh (in", dest + ")")
