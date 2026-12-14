# Changelog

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
