# Changelog

## 0.1.7
- With Extermination Crew, the Goss Whale is a tier A monster (it was tier D, where it was far harder to kill than anything else and kept moons from being cleared). It ships an ecstats.json with its real numbers: 40 health, 40 damage every 3 s.

## 0.1.6
- After climbing over something it now comes back down to dive at its target: once it's within its dive distance and nothing solid is on the straight line to the target, it lets the climb go, even if its body brushes a tree. Trees no longer count as obstacles, and no climb is held more than 8 s (then none for 3 s).

## 0.1.5
- It no longer gets stuck with its head in a rock while it's chasing someone. Five times a second it looks ahead along
  its body; when a rock, cliff or building is in the way it rises over it, or goes round it to the left or right if it's
  too tall. If it still hasn't moved for 2 s, it climbs 6 m and goes round. The log says once each time:
  `Goss Whale: blocked by <what> while chasing; climbing N m` (or `going round left/right`).

## 0.1.4
- New swim from blue-whale maths: a wave runs down the body, growing toward the tail (the front two thirds barely bend);
  one beat every 5.6 s cruising (0.18 Hz), faster when angry (0.24 Hz), slow and small while resting; the head and neck
  stay one rigid piece with a small nod; the flukes pitch a quarter beat ahead of their up-down stroke; a slight surge
  twice a beat. Needs Monster Framework 0.1.16 (it banks into turns with the framework's Swim gait and no walking bob).

## 0.1.3
- As long as the ship (about 24 m) by default: new setting Size / ShipLengths = 1 (the old LengthVsShip = 0.5 line in
  settings files is no longer read).
- It only comes down to rest where its body has room (not into the ship, buildings, rocks or a hillside); otherwise it
  swims on and tries again a few seconds later.

## 0.1.2
- Its slow up-and-down drift follows the network's shared clock, so every player sees it at the same height (a joiner
  saw it 2.8 m lower than the host).
- Tested with two players over LAN (two copies on one PC): same size, height and glow colour on both; a joiner's hit
  makes it go after the joiner only.

## 0.1.1
- Sounds: two whale songs it sings now and then while calm, and a call when it turns on someone (from Pixabay).

## 0.1.0
- First pre-release: the Goss Whale floats over the moons, rests now and then, and fights back only against whoever hurt
  it (players, Old Birds whose missiles hit it, other monsters). Sized to half the ship (11.9 m). Markings and glow organ
  cycle through the colours. No sounds yet.
- Needs Monster Framework 0.1.14 (Neutral hunt style, OnExplosion hook, Provoke).
