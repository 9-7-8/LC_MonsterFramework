# Goss Whale: tests, cheapest first

Run under the laptop's `procedures/testing-plan.md` (one game run per turn; build → solo → LAN; batch fixes; stop after 2 of
the same failure or 4 cycles).

## Tier 0: no game, no Unity

1. `prep_whale.py` ends `WHALE PREP OK`. Its log: `applied MIRROR` and `applied SUBSURF` on the body; the glow organ
   decimated to about 4,000 triangles; about 6,000–7,000 triangles in all; `whale_skin_emit.png: baked from the skin's
   emission (N% of the texture glows)` with N somewhere around 2–40 (if it says "made from the texture's bright, coloured
   parts", the bake didn't work: say so); `bone Bone.006 -> Head (vertex group on …: True)`.
   Open `model/whale_skin_emit.png`: white where the whale's markings are, black elsewhere.
2. `inspect_model.py model/Whale.fbx`: rigged, the Head bone found, triangles as above, head direction.
3. `cut_whale_sounds.py` prints 6 idle cuts and notice.ogg; listen to two idle clips and the notice clip (no clicks at
   either end, whale song, not silence).
4. The framework with the two patches builds; the whale's DLL builds (Release and Debug).

## Tier 1: the bundle (Unity, no game)

5. `tools/build.sh`: the builder's report shows the skin material with texture whale_skin and **glow from the model's
   emissive map whale_skin_emit**, a material whale_glow, and sounds idle ×6 and notice. Bundle size reasonable.

## Tier 2: solo, one run (`--gw-test`, Debug build, Experimentation or any outside moon)

6. Log: `Goss Whale ready`, no `couldn't hook the game` errors, the `Goss Whale: ship … m long, whale … m long` line (write
   both numbers down), no `no glowing material found`, no `won't swim`.
7. `GW PASS` for every check in `WhaleSelfTest.cs`: registered, spawned, half the ship long, floats at cruise height, has
   glowing parts, swim bones, hit box flies with it, glow changes colour, leaves the player alone, touch hurts nobody while
   calm, a blast against its body hurts it, stays calm with nobody to blame, angry at the player who set it off, everyone
   knows who, its touch hurts that player for 40, comes down at the player, (if an Old Bird spawns) goes after the Old Bird
   and heads for it, dies, falls. `BepInEx/gw-selftest.txt` has the totals.
8. Look at the pictures `gw-*-cruising`, `-another-colour`, `-angry`, `-after-the-old-bird`, `-dead`: size against the
   ship, above the ship's roof, the markings and organ glowing in two different colours, the light under it, the whale the
   right way round (head forward, belly down), tail flukes not torn by the swim wave.

## Tier 3: LAN, one run (host + joiner)

9. The joiner sees the whale at the same height and size, the same glow colour as the host (within a moment), and its
   rest descent. The joiner hits it with a shovel while it rests: it goes after the joiner (not the host); its touch hurts
   only the joiner. The host's log shows no errors from the mechanic.

## Later, by hand (when there's time on a moon with Old Birds)

10. An Old Bird firing at a player while the whale is overhead: a missile that flies into the whale explodes on it, and the
    whale goes after that Old Bird.
