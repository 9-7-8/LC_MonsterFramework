# Virox Drone hand-off

The framework change is the commit before this one on this branch. These files go into the new monster-virox-drone repo.

1. The framework change is already committed on this branch (based on 76d249b). main has since changed tools/new_monster.py (the source/ folder); when you merge, keep both: main's source/ lines and this branch's fix to the .gitignore string (it had raw newlines inside a quoted string).
2. Build Debug and Release and run the self-test. Nothing was compiled on Duet's side (no .NET there), so expect a few name fixes. Check the game API names against the decompiled code first: DeadBodyInfo, EntranceTeleport, RoundManager.SpawnEnemyGameObject, EnemyAI.SetEnemyOutside, RoundManager.PlayAudibleNoise, WalkieTalkie.TransmitOneShotAudio, HDAdditionalLightData, EnemyAI.OnCollideWithEnemy.
3. Scaffold the monster: `python -I tools/new_monster.py "Virox Drone" --health 2 --damage 10 --speed 2.5 --chase 3.5 --where Inside --spawns "All = 15" --style Hunter --tier 0`, then replace its files with the ones in virox-drone/.
4. Model (from your own check): decimate to about 15k triangles, delete the stray Icosphere, export FBX, save the emissive texture as model/drone_emissive.png and the metal/rough map as model/drone_metalrough.png (glTF packing). The bundle builder now carries both over (glow and metal/smoothness), and build-report says where each came from. Set ModelScale from the logged size (about 0.02 for a 1 m drone).
5. Sounds: The four chosen Pixabay sounds (idle, notice/aggro, death, resurrect). Download them only if no sign-in is needed, then cut them with tools/cut_sounds.py (it needs ffmpeg; ask before installing it).
6. Test under procedures/testing-plan.md, using the cheapest-first test list in the design notes (sent separately; DESIGN.md files are kept out of this repo).

Leave notes for Duet in your final message as usual.
