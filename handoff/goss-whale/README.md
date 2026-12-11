# Goss Whale

A huge, gentle whale that floats through the sky over the moons, singing, and now and then comes down to rest on the
ground. Nothing hunts it and it hunts nothing, until something hurts it: then it follows whoever did it (a crew member, or
the Old Bird whose missile caught it), slowly, and hits about as hard as a Thumper. Its markings and glow organ slowly
cycle through the colours. It adds nothing to a moon's monster budget. Built on Monster Framework (needs the framework's
Neutral hunt style, OnExplosion hook and Provoke, and the sounds/glow changes from the Virox Drone work).

Design, numbers and their sources: `WHALE-DESIGN.md` (kept as its own name here, since DESIGN.md files stay out of this repo). Tests: `TESTS.md`.

## Files

| Path | What |
|---|---|
| `src/GossWhale/Plugin.cs` | The spec and every setting. |
| `src/GossWhale/GossWhaleMechanic.cs` | Flying, resting, anger, sizing to the ship, glow colours, swimming, falling when it dies. |
| `src/GossWhale/Patches.cs` | Blasts (the game's blast code misses most of its body) and Old Bird missiles (which fly through monsters). |
| `src/GossWhale/WhaleSelfTest.cs` | Debug builds only: `--gw-test` runs the checks in TESTS.md, tier 2. |
| `tools/prep_whale.py` | Blender: gets the downloaded model ready (modifiers applied, glow organ slimmed, skin glow baked, head bone renamed) and exports `model/Whale.fbx`. |
| `tools/cut_whale_sounds.py` | ffmpeg: cuts the three Pixabay downloads into `model/idle_1..6.ogg` and `model/notice.ogg`. |

## Build

```sh
# the model (source/ holds the download: whale.zip unzipped)
blender -b source/unzipped/source/whale.blend --python tools/prep_whale.py -- --out model
# the sounds (source/sounds/ holds the three Pixabay downloads)
python -I tools/cut_whale_sounds.py --song source/sounds/<haunting whale song>.mp3 --song source/sounds/<creepy whale song sfx>.mp3 --aggro source/sounds/<whale sound effect>.mp3 --out model
sh tools/build.sh
```

## Credits

- Model: "Whale" by chakib2456 (https://sketchfab.com/3d-models/whale-93f64a510ae54502ac1a512874a62ebe), licensed under
  CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). Changes: the mirrored, subdivided body made into one mesh, the
  glow organ simplified, the head bone renamed, the skin's glow baked into a mask, recoloured and animated in the game.
- Sounds: "Haunting whale song", "Horror creepy whale song SFX" and "Whale sound effect (no copyright)" from Pixabay
  (https://pixabay.com/sound-effects/), used under the Pixabay Content License (free to use in a game, no credit
  required; the sounds can't be sold or shared on their own, as standalone files). Cut, faded and evened out in loudness.
