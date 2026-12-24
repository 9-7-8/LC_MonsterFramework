"""python -I tools/make_sound_set.py --src <folder with drone.mp3, beam.mp3, insect.mp3, alienbot.mp3> [--out model] [--list]

Makes the Virox Drone's extra sounds (the user, 2026-12-17: "cut up and pitch up and down the sound fx so we have sound fx for
everything you'd expect, like scared fleeing or attacking") from her four Pixabay picks only (Pixabay Content License:
cutting and pitching are allowed). tools/cut_sounds.py still makes idle_1..5, notice, die and resurrect; this adds the rest.
Pitch up reads small, scared or fast; pitch down reads big, angry or a swarm. A pitch change here also changes speed (the
way a tape does), which keeps the sound natural.

Every clip: mono, 44.1 kHz, short fades (a sharp 5-20 ms fade-in where the attack matters), the same loudness (RMS of its
sounding part at -18 dBFS, about -18 LUFS, peaks under -2 dBFS), Ogg Vorbis q5. The move loop is seamless: its end is
crossfaded into its start. Every recipe is in CLIPS below; --list prints them. Reads only the four files; writes only
into --out. Needs ffmpeg and ffprobe on PATH, and numpy."""
import argparse, os, subprocess, sys, tempfile, wave
import numpy as np

RATE = 44100

# name: (source, start s, length s in the source, pitch (1 = as is), extra ffmpeg filters, fade in, fade out, note)
# Event names: the framework plays move, attack, hurt, stun by itself; flee, rally, follow, hunt, spawn, burst are the
# mechanic's own (PlaySound). Numbered names are variants of one event (one is picked at random).
CLIPS = {
    # the hover hum, looped while it moves (seamless)
    "move":      ("drone",    20.0, 4.5,  1.00, "",                        "loop", "loop", "hover loop, 4 s, seamless"),
    # a sting: the beam's sharp start, small and fast
    "attack_1":  ("beam",      0.00, 0.50, 1.35, "",                        0.005, 0.10, "sting, beam start pitched up"),
    "attack_2":  ("beam",      0.15, 0.45, 1.60, "",                        0.005, 0.10, "sting, higher"),
    # hurt: the insect's cry, cut short, three heights
    "hurt_1":    ("insect",    0.00, 0.40, 1.20, "",                        0.005, 0.08, "hurt, insect cry"),
    "hurt_2":    ("insect",    0.05, 0.40, 1.45, "",                        0.005, 0.08, "hurt, higher"),
    "hurt_3":    ("insect",    0.10, 0.45, 1.00, "",                        0.005, 0.10, "hurt, as is"),
    # stunned: the alien bot slowed and wobbling
    "stun":      ("alienbot",  0.40, 1.40, 0.80, "vibrato=f=5:d=0.6",       0.02,  0.30, "stunned, slow wobble"),
    # scared: the hum, high and wavering (a lone drone running from a player)
    "flee_1":    ("drone",    10.0, 2.20, 1.85, "vibrato=f=9:d=0.55",       0.03,  0.35, "scared, high wavering hum"),
    "flee_2":    ("drone",    33.0, 2.20, 2.10, "vibrato=f=11:d=0.6",       0.03,  0.35, "scared, higher"),
    # rally: the beam, low and drawn out (a fight pulls the drones in)
    "rally":     ("beam",      0.00, 1.30, 0.70, "",                        0.01,  0.35, "fight call, beam pitched down"),
    # follow: a short bright chirp (a drone falls in behind a leader)
    "follow_1":  ("alienbot",  0.20, 0.40, 1.60, "",                        0.01,  0.10, "chirp"),
    "follow_2":  ("alienbot",  1.30, 0.45, 1.90, "",                        0.01,  0.10, "chirp, higher"),
    # hunt: low and menacing, the beam over a low hum (the swarm turns on the players)
    "hunt":      ("beam+drone@25", 0.00, 1.40, 0.62, "",                       0.02,  0.40, "swarm hunts, low beam over low hum"),
    # spawn: a new drone from a body, the bot rising
    "spawn":     ("alienbot",  2.00, 0.90, 1.25, "",                        0.02,  0.20, "new drone"),
    # burst: the body comes apart, the insect low
    "burst":     ("insect",    0.00, 0.70, 0.75, "",                        0.005, 0.20, "body taken apart"),
    # more idle and notice variants (idle_1..5 and notice come from cut_sounds.py)
    "idle_6":    ("drone",    42.0, 3.40, 1.15, "",                        0.25,  0.60, "idle, a little higher"),
    "idle_7":    ("drone",     5.0, 3.00, 0.88, "",                        0.25,  0.60, "idle, a little lower"),
    "notice_2":  ("beam",      0.00, 1.80, 1.20, "",                        0.01,  0.40, "notice, higher"),
    "notice_3":  ("beam",      0.00, 2.20, 0.85, "",                        0.01,  0.40, "notice, lower"),
}
SOURCES = {"drone": "drone.mp3", "beam": "beam.mp3", "insect": "insect.mp3", "alienbot": "alienbot.mp3"}


def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0:
        sys.exit(f"failed: {' '.join(cmd)}\n{r.stderr[-800:]}")
    return r


def render(src_dir, source, start, length, pitch, extra, tmp):
    """ffmpeg: the piece of the source, pitched (speed with it), extra filters, as mono float samples. "a+b@t" mixes source
    b (from t seconds, same length and pitch, at half volume) under a."""
    def chain(at):
        # a filter like vibrato starts with a loud click: it gets 0.2 s of sound before the cut to settle on, then that's dropped
        pre = min(0.2, at) if extra else 0.0
        c = f"aformat=sample_rates={RATE}:channel_layouts=mono,atrim=start={at - pre:.3f}:duration={length + pre:.3f},asetpts=PTS-STARTPTS"
        if pitch != 1.0: c += f",asetrate={int(RATE * pitch)},aresample={RATE}"
        if extra: c += "," + extra
        if pre > 0: c += f",atrim=start={pre / pitch:.4f},asetpts=PTS-STARTPTS"
        return c
    out = os.path.join(tmp, "r.wav")
    if "+" in source:
        a, rest = source.split("+"); b, bat = rest.split("@")
        fc = f"[0:a]{chain(start)}[x];[1:a]{chain(float(bat))},volume=0.5[y];[x][y]amix=inputs=2:duration=first:normalize=0[m]"
        run(["ffmpeg", "-hide_banner", "-y", "-i", os.path.join(src_dir, SOURCES[a]), "-i", os.path.join(src_dir, SOURCES[b]),
             "-filter_complex", fc, "-map", "[m]", "-ac", "1", "-ar", str(RATE), "-c:a", "pcm_f32le", out])
    else:
        run(["ffmpeg", "-hide_banner", "-y", "-i", os.path.join(src_dir, SOURCES[source]), "-af", chain(start),
             "-ac", "1", "-ar", str(RATE), "-c:a", "pcm_f32le", out])
    r = subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-i", out, "-f", "f32le", "-ac", "1", "-ar", str(RATE), "-"], capture_output=True)
    if r.returncode != 0: sys.exit(f"decode failed: {r.stderr[-400:]}")
    return np.frombuffer(r.stdout, dtype=np.float32).copy()


def fades(x, fin, fout):
    n_in, n_out = int(fin * RATE), int(fout * RATE)
    if n_in > 0: x[:n_in] *= np.linspace(0, 1, n_in, dtype=np.float32)
    if n_out > 0: x[-n_out:] *= np.linspace(1, 0, n_out, dtype=np.float32)
    return x


def seamless(x, overlap=0.5):
    """The last `overlap` seconds crossfaded into the first, and dropped from the end: played on a loop, no seam."""
    n = int(overlap * RATE)
    head, body, tail = x[:n], x[n:-n] if len(x) > 2 * n else x[n:], x[-n:]
    w = np.linspace(0, 1, n, dtype=np.float32)
    joined = tail * (1 - w) + head * w
    return np.concatenate([joined, body]).astype(np.float32)


def level(x, rms_db=-18.0, peak_db=-2.0):
    """RMS of the part that sounds (20 ms blocks within 40 dB of the loudest) to rms_db; then peaks no higher than peak_db.
    Returns the clip, its final RMS and peak in dBFS."""
    blk = int(0.02 * RATE)
    def sounding_rms(y):
        b = np.array([np.sqrt(np.mean(y[i:i + blk] ** 2)) for i in range(0, max(1, len(y) - blk + 1), blk)])
        b = b[b > b.max() * 0.01] if b.max() > 0 else b
        return float(np.sqrt(np.mean(b ** 2))) if len(b) else 1e-9
    x = x * (10 ** (rms_db / 20) / max(sounding_rms(x), 1e-9))
    lim = 10 ** (peak_db / 20)
    if np.abs(x).max() > lim: x = x * (lim / np.abs(x).max())
    return x.astype(np.float32), 20 * np.log10(max(sounding_rms(x), 1e-9)), 20 * np.log10(max(float(np.abs(x).max()), 1e-9))


def write_ogg(x, path, tmp):
    wav = os.path.join(tmp, "w.wav")
    pcm = (np.clip(x, -1, 1) * 32767).astype("<i2")
    with wave.open(wav, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(RATE); w.writeframes(pcm.tobytes())
    run(["ffmpeg", "-hide_banner", "-y", "-i", wav, "-c:a", "libvorbis", "-q:a", "5", path])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True); ap.add_argument("--out", default="model"); ap.add_argument("--list", action="store_true")
    ap.add_argument("--only", default="", help="comma-separated clip names")
    a = ap.parse_args()
    if a.list:
        for k, v in CLIPS.items(): print(f"{k:10} {v[0]:11} {v[1]:6.2f}+{v[2]:.2f} s  pitch {v[3]:.2f}  {v[4] or '-':22} {v[7]}")
        return
    for f in SOURCES.values():
        if not os.path.isfile(os.path.join(a.src, f)): sys.exit(f"missing {f} in {a.src}")
    os.makedirs(a.out, exist_ok=True)
    only = {s.strip() for s in a.only.split(",") if s.strip()}
    with tempfile.TemporaryDirectory() as tmp:
        for name, (src, start, length, pitch, extra, fin, fout, note) in CLIPS.items():
            if only and name not in only: continue
            x = render(a.src, src, start, length, pitch, extra, tmp)
            if len(x) < RATE * 0.05: sys.exit(f"{name}: nothing came out (check its start and length)")
            if fin == "loop": x = seamless(x)
            else: x = fades(x, fin, fout)
            x, rms, peak = level(x)
            path = os.path.join(a.out, name + ".ogg")
            write_ogg(x, path, tmp)
            print(f"{name + '.ogg':14} {len(x) / RATE:5.2f} s  rms {rms:6.1f} dB  peak {peak:5.1f} dB  ({note})")


if __name__ == "__main__":
    main()
