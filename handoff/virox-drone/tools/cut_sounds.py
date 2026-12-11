"""python -I tools/cut_sounds.py --idle <drone.mp3> --notice <beam-attack.mp3> --die <insect-death.mp3> [--resurrect <alien-bot.mp3>] [--out model]
Cuts the Virox Drone's sounds from the chosen Pixabay downloads with ffmpeg (needs ffmpeg and ffprobe on PATH):
  idle   : several 2.5-4.5 s pieces of the drone file, taken from its loud parts, spread through it -> idle_1.ogg ... idle_N.ogg
  notice : the aggro/beam-attack file, silence trimmed off both ends, at most --notice-max seconds -> notice.ogg
  die    : the insect death file, silence trimmed, at most --die-max seconds -> die.ogg
  resurrect (optional): the alien-bot file, silence trimmed, at most --resurrect-max seconds (match ConvertTime, 4 s) -> resurrect.ogg
Every clip: mono (the game plays them in 3D), a fade in and a fade out so nothing starts or stops with a click (notice and die fade in over only 0.02 s, so their attack stays sharp), the same
loudness (-18 LUFS, peaks under -2 dB), Ogg Vorbis. Prints each cut (start, end, fades) so they can be changed by hand.
Only reads the three files and writes into --out."""
import argparse, json, os, re, subprocess, sys

ap = argparse.ArgumentParser()
ap.add_argument("--idle", required=True); ap.add_argument("--notice", required=True); ap.add_argument("--die", required=True)
ap.add_argument("--resurrect", default=None); ap.add_argument("--resurrect-max", type=float, default=4.0)
ap.add_argument("--out", default="model")
ap.add_argument("--idle-count", type=int, default=5)
ap.add_argument("--idle-min", type=float, default=2.5); ap.add_argument("--idle-max", type=float, default=4.5)
ap.add_argument("--notice-max", type=float, default=3.5); ap.add_argument("--die-max", type=float, default=4.0)
ap.add_argument("--fade-in", type=float, default=0.25); ap.add_argument("--fade-out", type=float, default=0.6)
ap.add_argument("--attack-fade-in", type=float, default=0.02, help="fade-in for notice and die, short so their attack stays sharp")
ap.add_argument("--silence-db", type=float, default=-40.0)
a = ap.parse_args()
os.makedirs(a.out, exist_ok=True)

def run(cmd):
    r = subprocess.run(cmd, capture_output=True, text=True)
    if r.returncode != 0: sys.exit(f"ffmpeg failed: {' '.join(cmd)}\n{r.stderr[-800:]}")
    return r

def duration(f):
    r = run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "json", f])
    return float(json.loads(r.stdout)["format"]["duration"])

def loud_parts(f):
    """(start, end) of the parts that aren't silence."""
    total = duration(f)
    r = run(["ffmpeg", "-hide_banner", "-nostats", "-i", f, "-af", f"silencedetect=noise={a.silence_db}dB:d=0.3", "-f", "null", "-"])
    starts = [float(x) for x in re.findall(r"silence_start: ([\d.]+)", r.stderr)]
    ends = [float(x) for x in re.findall(r"silence_end: ([\d.]+)", r.stderr)]
    parts, t = [], 0.0
    for i, s in enumerate(starts):
        if s - t > 0.2: parts.append((t, s))
        t = ends[i] if i < len(ends) else total
    if total - t > 0.2: parts.append((t, total))
    return parts or [(0.0, total)], total

def cut(src, start, end, out, fade_in=None):
    length = end - start
    fi = min(a.fade_in if fade_in is None else fade_in, length / 4); fo = min(a.fade_out, length / 3)
    af = (f"atrim=start={start:.3f}:end={end:.3f},asetpts=PTS-STARTPTS,"
          f"afade=t=in:st=0:d={fi:.3f},afade=t=out:st={length - fo:.3f}:d={fo:.3f},"
          f"loudnorm=I=-18:TP=-2:LRA=11")
    run(["ffmpeg", "-hide_banner", "-y", "-i", src, "-af", af, "-ac", "1", "-ar", "44100", "-c:a", "libvorbis", "-q:a", "5", out])
    print(f"{os.path.basename(out)}: {start:.2f}-{end:.2f} s ({length:.2f} s), fade in {fi:.2f} s, fade out {fo:.2f} s")

# idle: pieces spread evenly through the file's loud parts
parts, total = loud_parts(a.idle)
loud = sum(e - s for s, e in parts)
n = max(1, a.idle_count)
prev_end = 0.0
for i in range(n):
    want = min(a.idle_max, max(a.idle_min, a.idle_min + (a.idle_max - a.idle_min) * ((i * 37) % 10) / 10))
    # where piece i starts, counted in seconds of loud sound
    at = (loud - want) * (i + 0.5) / n if loud > want else 0.0
    for s, e in parts:
        if at <= e - s: start = s + at; break
        at -= e - s
    else: start = parts[-1][0]
    if start < prev_end and prev_end + a.idle_min <= total: start = prev_end   # no two pieces share sound
    end = min(total, start + want)
    prev_end = end
    cut(a.idle, start, end, os.path.join(a.out, f"idle_{i + 1}.ogg"))

# notice and die keep their attack (a very short fade-in); resurrect fades in like idle
for src, name, cap, fin in [(a.notice, "notice", a.notice_max, a.attack_fade_in), (a.die, "die", a.die_max, a.attack_fade_in)] + \
        ([(a.resurrect, "resurrect", a.resurrect_max, None)] if a.resurrect else []):
    parts, total = loud_parts(src)
    start = parts[0][0]; end = min(parts[-1][1], start + cap)
    cut(src, start, end, os.path.join(a.out, name + ".ogg"), fade_in=fin)
