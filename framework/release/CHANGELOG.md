# Changelog

## 0.1.23
A memory pass. Nothing changes for a monster until its asset bundle is built again with this version's builder.
- Building a monster: textures are now at most 1024 px on their longest side (it was 2048; a 2048 texture takes four times
  the memory, for the whole session). A monster that needs 2048 says so in its build script
  (`build_monster.sh <model> <name> <output> 2048`). The Goss Eel and the Virox Drone say so, to look as they did.
- Building a monster: every texture, material and mesh gets a name in the bundle (`tex/<name>`, `mat/<name>`,
  `mesh/<name>`), so a texture that was freed can be loaded again by name. The prefab `Monster` and the sounds keep their
  names. To have a name, the mesh is saved as an asset of its own (a copy of the one in the model file, unchanged).
- Building a monster: a sound longer than 2 seconds stays compressed in memory and is decoded as it plays; shorter ones
  are decoded when loaded, as before. The build report says which.
- New in the API, for a mod that frees a monster's textures while it isn't around: `Api.MaterialsOf(type)`,
  `Api.TexturesOf(type)`, `Api.CanFree(type)`, `Api.EnsureLoaded(type)`, `Api.Keep(type)`, `Api.IsKept(type)` and
  `Api.TypeOf(enemyType)`. The framework brings freed textures back by itself when one of its monsters spawns. Nothing
  already in the API changed, and a mod built for 0.1.22 works as it is.
- The glow check remembers each different mix of features of the game's glowing materials once, not once per material
  (thousands of small lists in a big pack). What it decides and what it logs are the same.
- Code clean-up in the framework and the three monsters; no change in behaviour.

## 0.1.22
- Self-test (Debug builds only): the "graphics card draws it where its drawn mesh is" check now measures the model's shape
  at the end of the frame, in the pose that frame was drawn in. It used to measure it a frame early, and a held monster
  shivers a few degrees each frame. For a compact walker that made no difference, but a long, thin flier's ends moved
  about their own thickness, so the Goss Eel's outline came out at 29% (a WARN).
- The same check also compares the model's exact silhouette (its triangles projected onto the screen, not only the
  coarse grid of cells its vertices fall in). It passes at 30% of the silhouette and gives a WARN from 22%. The box and
  outline rules are unchanged. A curved serpent covers only a few percent of its own box and half-fills each outline
  cell it lies across, so it could WARN even when drawn perfectly. A model drawn somewhere else, or not at all, still
  scores near 0. No change outside the self-test; the monsters look the same.

## 0.1.21
- A flier put somewhere at once (Flight.Place) no longer pitches, banks or leans from the jump: the Goss Eel appeared on
  its ring nosed down and banked for about a second.
- Self-test (Debug builds only): with Extermination Crew, the test monsters come out of a vent the way the game spawns
  them (EC 0.4.44 and later count only vent spawns), then start on their test spot. EC's count is judged by its own
  settings: a monster not from a vent while Counting/VentSpawnsOnly is on is a SKIP, not a FAIL, and anything EC can't
  answer is a SKIP too. The body checks follow EC's Bodies/KillsLeaveBodies and NoBody: with bodies off, no body passes.
  Fliers get room for their pitch and bank in the "drawn mesh stands on the monster's spot" check (walkers keep the old
  limits), and a new check compares each monster's hitbox with its drawn mesh at rest. Lines "MF SKIP"; the summary
  and mf-selftest.txt count the skips.

## 0.1.20
- Flying monsters: MonsterSpec.Flies, FlightClearance and TurnRate, and Monster.Flight (FlyTo, Hover, Clearance, Altitude,
  Velocity, Place, Flight.GroundBelow). A flier needs no navigation mesh: it climbs over what's ahead, keeps above the
  ground, sinks slowly while stunned and falls when it dies. The model pitches and banks as it flies; Motion.LookAt points
  the head at a mechanic's own target.
- New HuntStyle.Custom: the framework's own roaming, chasing and fleeing are off and the mechanic's OnOwnerInterval decides.
- Prey: MonsterSpec.HuntedBy (only the named monsters hunt it), OnTouchedByHunter (with PreyHitEvery 0); a flying prey is
  hunted from the ground under it.
- Hunting the game's monsters from a mechanic: Api.MonstersNear, Api.KindOf, Api.IsKind, Api.HurtMonster.
- Self-test: a flier that lives outside is tested outside, held still in the open air in front of the player for its checks
  and portrait, and its portrait is framed from the ground under it. Monsters that don't fly are tested as before.

## 0.1.19
- New MonsterSpec.Strike: a monster can have a bigger strike than the small default lunge: how far it lunges, how far
  it pitches forward, how long it takes, an optional draw-back before it strikes, and (Shuffle rigs) an arm swing. With
  the Shuffle gait the gait's own sway and swing give way while it strikes, so the strike isn't lost in the shuffle.
  Monsters without one look exactly as before.
- New Api.Strike(monster): plays the strike for everyone, for a mechanic's own attacks (on other monsters, say).

## 0.1.18
- Loads faster in big packs. Looking up other mods' types no longer searches every type of every loaded mod each time.

## 0.1.17
- New gait, Gait.Shuffle: a short, hunched, alien shuffle from the owner's own movement spec. Knees bent and feet
  dragged 3 cm off the ground on a stuttering rhythm that never repeats; the body dips, sways, twists to the planted foot
  and limps; the back is curled to about 60° with a wave rippling up it; the head loops, sniffs each step, scans with a
  snap when it has no target and every 4 to 6 s tilts and freezes to listen; arms swing half in step, fingers ripple;
  and a proboscis chain (bones named tube, trunk or proboscis) lags the head's moves, wobbles, whips and pulses as if
  swallowing, its far end kept loosely in place. Every bend's direction is tested on the rig at spawn. Log line:
  "<name>'s shuffle: height …; spine … curled N° more …; legs …; proboscis … pinned to …".
- The head's look at its target no longer builds up with what a gait adds to the head that frame.
- A hip bone named "ThighBase" is no longer taken for the thigh.

## 0.1.16
- New MonsterSpec.Gait: how the framework moves the body. Classic (the default) is the old motion, unchanged. Walk is
  two legs from human gait data: stride from speed and leg length (Alexander's Froude scaling), the body's rise and fall
  twice a stride (walking highest at mid-stance, running lowest), side sway, lean into speeding up and into turns, and,
  when the rig has leg and arm bones, legs and arms swung through measured joint angles (Winter's normative gait data);
  T-posed arms are lowered first. Swim banks into turns with no steps. Hover tilts into speeding up and turning like a
  hovering machine, with a springy settle. Sources are listed in Gait.cs.
- A Walk monster logs the bones it found once: "<name>'s walk: height …, leg …; legs L …, R …; arms L …, R …".

## 0.1.15
- First spawn no longer freezes the game (2026-12-18: the first Virox Drone froze it for 3 and 11 s). While the ship lands,
  each monster type gets its glow check done and its model drawn once out of sight, so the game has its shader versions
  ready before the monster can appear. Setting General / WarmUpWhileLanding (on). Each computer does its own.
- The first spawn of each type logs how long its Start took and the slowest of the next 3 frames, so a remaining stall shows.

## 0.1.14
- New hunt style Neutral: leaves everyone alone and never goes after prey until something hurts it, then goes after
  whoever did (the latest attacker). Other monsters don't hunt it. Made for the Goss Whale.
- New mechanic hook OnExplosion(distance): the game's blast code hurt the monster (landmine, Old Bird missile, Easter
  egg); the game doesn't say who caused it. MonsterAI.LastExplosionFrame tells a mechanic the game's own blast code ran.
- New MonsterAI.Provoke(player): a mechanic makes its monster go after a player now (owner only).
- new_monster.py: --style Neutral.

## 0.1.13
- Prey: a hunter within reach (1.2 m plus both monsters' radii, 2.5 m of height) hits its prey every PreyHitEvery on the
  prey's owner, not only when their colliders touch (a Thumper next to a hovering monster never hurt it).
- Monster types get a silent clip, not none, in the game's death sound fields: the game plays them unchecked, so every
  framework monster's death logged a missing-AudioClip warning. The framework still plays the monster's own die sound.
- Self-test: the aim check counts a wall only between the camera and the model's box (the model's own colliders and the
  floor under a low model no longer count), and the body check looks where the monster died, within 8 m (a corpse
  another mod moves away, or a hovering monster's body falling to the floor, no longer reads as no body).

## 0.1.12
- Self-test portraits: back to 0.1.10's rules for a place (the 0.1.11 loosening let far places behind walls in); the
  relaxed set only when those give nothing; a place with a wall between the camera and the model is never used, and the
  wider framing is dropped when it has one. A partly hidden view still loses to a whole one.
- tools/prep_model.py: a .glb's skeleton is put in its bind pose before Blender imports it (Blender rebuilt the rest pose
  from the file's pose and skinned the meshes into it: the ditch dog's body came out 1.5 times too wide and 4 times too
  flat). Each mesh's exported proportions are checked against the source file, and prep fails loudly when they differ.

## 0.1.11
- Self-test portraits: looser rules for a place (five of eight box points in sight, a walk there up to 1.6 times the
  straight line plus 2 m), five places tried, and a place where part of the model is hidden loses to one where its whole
  outline shows.
- tools/prep_model.py logs each mesh's size as exported, to compare with the source before bundling.

## 0.1.10
- Self-test: the screen check also measures the model against its own outline on screen (from its drawn vertices), so a
  tall, thin model isn't failed for filling little of its box: it passes at 12% of the box or 30% of the outline.
- Self-test: when no portrait place meets every rule, places with a clear line to the centre and three box corners, in
  any room, are tried before the old fallback.

## 0.1.9
- Self-test portraits: the monster is held still through all the places tried (its stun ran out and it walked off, so
  pictures showed the empty spot); the framing fits the full height with a margin above and below the eye line; if the
  chosen place shows much less of the model than when it was tried, the wider 0.1.7 framing is used.
- Self-test: each skinned part's drawn proportions are compared with its own mesh's (a warning when they differ).

## 0.1.8
- `HiddenMaterials` matches a material's whole name or its end, case ignored ("material0" no longer hides
  "MainMaterial001").
- Cut-out parts are cut at a half, or at a third of the picture's highest alpha when that is low (hair whose alpha never
  reaches a half was cut away whole).
- Self-test: portraits framed from the model's broad side (height to the screen's height, width to its width), and of the
  places tried the one where the model covers most of the screen is used (the share of its own box favoured edge-on views).

## 0.1.7
- Parts whose base picture is see-through in places (feathers, hair, cloth cards; glTF MASK/BLEND materials) are cut out
  where its alpha is under a half (new spec field `AlphaClip`, on). Bundles keep no transparency, so they were drawn as
  solid dark cards that hid the model.
- New spec field `HiddenMaterials`: materials not drawn at all, by part of their name (helper shapes that are fully
  see-through in the source but come out solid white).
- tools/prep_model.py deletes faces whose material is fully see-through (alpha 0, no picture).
- Self-test: portraits are taken from the same room (the walk there little longer than the straight line), with the
  camera clear of walls and a clear line to the model's centre and six of its eight box corners; of the best four such
  places, the one where most of the model shows on screen is used.

## 0.1.6
- A model whose file pose doesn't match its bind pose (a poor upright fit) and that has foot bones is stood up with its
  feet lowest under the rest of its skeleton. "Feet in the lowest quarter" alone let such a model lie flat or stand on end.
- Self-test: the screen comparison fails under 9% of the model's box changed and warns under 12%; the portrait camera
  prefers the model's broad side, so a flat model (a T-pose, spread wings) isn't shot edge-on.

## 0.1.5
- Metal and smoothness are no longer capped by default (`MaxMetal` and `MaxSmoothness` now default to 1): the 0.1.4 cap
  washed out models that were right. Set them per monster for a model marked metal all over by mistake.
- Self-test: compares the screen with and without each monster to check the graphics card draws it where its baked
  vertices are, and logs each skinned part's root bone.

## 0.1.4
- Faces wound against their own normals are turned to match them when a model is loaded (some models from Sketchfab have
  whole parts inside out; they showed their far side only, dark).
- Metal and smoothness are capped (new spec fields `MaxMetal` 0.4 and `MaxSmoothness` 0.6): in the game's dark rooms a metal,
  smooth model shows mostly reflections and can look black or vanish against the wall behind it.
- A rig with foot or toe bones is never stood up with its feet above the lowest quarter of its skeleton.

## 0.1.3
- Models stand up by the bones that really move their vertices. Control, helper and root bones (which can sit metres away)
  threw the upright fit off, so some models lay flat or stood on end. When the file's pose isn't the bind pose turned, the
  model is stood up by its top-bone-to-head line instead.
- Stray parts are judged against the skeleton: a part far bigger than the skeleton, or far from the bones it hangs on, is
  switched off (never the biggest part). The 0.1.2 rule (the part with most vertices is the body) switched off real bodies.
- New spec fields: `ModelSize` (scale the model so its longest side is this many metres, measured after the rig rebuild) and
  `DoubleSided` (on by default: both sides of every face are drawn, as the game's own double-sided materials do; models from
  Sketchfab/glTF are double-sided and often have faces wound the wrong way).
- The head bone is looked for among bones that move vertices first (Rigify's MCH-HEAD sits away from the head).
- A warning when a model is drawn smaller than 0.3 m.
- tools/prep_model.py: a glTF material's metallic and roughness factors are multiplied into its metal/roughness picture (a
  metallicFactor of 0 over a picture whose blue is 1 made whole models metal, drawn nearly black in the game's dark rooms).

## 0.1.2
- Skinned models are drawn with four bone weights a vertex. The game skins with two (its quality setting), while the fit and
  checks measured with the mesh's four, so models whose vertices are spread over several bones could be drawn torn, thin or
  not at all where they measured fine.
- A model is stood up by the quarter turn that best carries all its bones from the bind pose to the file's own pose (it used
  one direction, head to top bone, which could stand long animals on their tails). The turn is logged.
- A part many times the size of the model's main part (a stray in the file) is switched off with a warning, instead of
  shrinking the real body to a few centimetres.
- Skittish monsters pick a place to run to whose path doesn't lead past the player.

## 0.1.1
- Models are drawn where they're measured: each model's rig is rebuilt at 1:1 scale when it's loaded (bones in their bind pose,
  the scale baked into its meshes in metres). Models converted from glTF/Sketchfab with tiny or huge node scales were invisible
  or drawn as faint spikes, though their size checks passed.
- Also first released here (built since 0.1.0): custom sounds, prey monsters, glow and metal maps with a Glow setting
  (Auto/Map/Off), models fitted by where their skinned meshes are drawn, bones put in their bind pose and turned to the
  file's own facing.

## 0.1.0
- First version: register a monster with one spec (rigged model, health, damage, speed, spawns, hunting style, mechanic).
- Models move without animations (step bob, lean, breathing, lunge, flinch, stun shiver, head tracking, falling over dead).
- Shared damage system with a public API and events; per-monster settings in LethalConfig.
- Coroner death line per monster; Extermination Crew counts, drop tiers and bodies; EverythingCanDie Alternative leaves framework monsters to it.
