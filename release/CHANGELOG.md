# Changelog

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
