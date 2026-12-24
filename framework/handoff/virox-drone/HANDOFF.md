# Virox Drone hand-off

The framework change is the commit before this one on this branch. These files go into the new monster-virox-drone repo.

1. The framework change is already committed on this branch (based on 76d249b). main has since changed tools/new_monster.py (the source/ folder); when you merge, keep both: main's source/ lines and this branch's fix to the .gitignore string (it had raw newlines inside a quoted string).
2. Build Debug and Release and run the self-test. Nothing was compiled on Duet's side (no .NET there), so expect a few name fixes. Check the game API names against the decompiled code first: DeadBodyInfo, EntranceTeleport, RoundManager.SpawnEnemyGameObject, EnemyAI.SetEnemyOutside, RoundManager.PlayAudibleNoise, WalkieTalkie.TransmitOneShotAudio, HDAdditionalLightData, EnemyAI.OnCollideWithEnemy.
3. Scaffold the monster: `python -I tools/new_monster.py "Virox Drone" --health 2 --damage 10 --speed 2.5 --chase 3.5 --where Inside --spawns "All = 15" --style Hunter --tier 0`, then replace its files with the ones in virox-drone/.
4. Model (from your own check): decimate to about 15k triangles, delete the stray Icosphere, export FBX, save the emissive texture as model/drone_emissive.png and the metal/rough map as model/drone_metalrough.png (glTF packing). The bundle builder now carries both over (glow and metal/smoothness), and build-report says where each came from. Set ModelScale from the logged size (about 0.02 for a 1 m drone).
5. Sounds: The four chosen Pixabay sounds (idle, notice/aggro, death, resurrect). Download them only if no sign-in is needed, then cut them with tools/cut_sounds.py (it needs ffmpeg; ask before installing it).
6. Test under procedures/testing-plan.md, using the cheapest-first test list in the design notes (sent separately; DESIGN.md files are kept out of this repo).

## The all-white glow (fix after your first solo run)

Likely cause: the framework's material remake made a fresh HDRP/Lit material with only a few keywords switched on, so its mix (no _NORMALMAP_TANGENT_SPACE, for one) probably isn't among the shader versions the game ships. The game then draws a version without the glow map, and `_EmissiveColor` (white × 12) covers the whole body.

What changed in the framework (Look.cs, MonsterType.cs, MonsterAI.cs, Api.cs, SelfTest.cs):
- The remake copies the bundle material's keywords (set by HDRP's own editor code) and adds _NORMALMAP_TANGENT_SPACE with a normal map.
- New per-monster setting `Glow` (Auto, Map, Off; default Auto). At each type's first spawn, Auto looks for one of the game's own glowing HDRP/Lit materials with the same keywords (extra ones allowed only if harmless). If one exists it copies that keyword set and keeps the glow; else it tries again without the metal map; else it turns the glow off (map removed, `_EmissiveColor` black). The glow colour stays, so the drone's light keeps its colour. Each decision is logged as "Virox Drone's glow on <material>: ...".
- `Api.DescribeLook(monster)` gives each material's shader, keywords, glow map, `_EmissiveColor`, LDR colour, `_UseEmissiveIntensity`, `_EmissiveExposureWeight`, and the game's most common glowing keyword sets. It's logged at first spawn, and the self-test logs it as a FACT after each "-alive" picture. Please add the same FACT to the drone's own test.
- `Api.ModelCenter(monster)` gives the middle of the model as drawn. The framework's "dead" pictures now aim there; please aim the drone's dead picture the same way.
- The drone keeps its light colour without the map, and warns once that only its light shows.

What to run, in one game run:
1. As it comes (Glow = Auto): take the alive picture, and copy the glow log lines and the look FACT into your notes for Duet.
2. Set `Plugin.GlowStrength.Value = 0` in the test before a second alive picture. With the map kept, that should show the plain textures with no glow at all.
3. If Auto kept the glow and it's still white, set `Glow = Off` in the config (BepInEx/config, section "Monster - Virox Drone") and take one more picture; tell Duet, and the drone's spec default becomes Off (light only).

Leave notes for Duet in your final message as usual.
