"""python -I tools/cut_whale_sounds.py --song <haunting-whale-song.mp3> --song <creepy-whale-song-sfx.mp3> --aggro <whale-sound-effect.mp3> [--out model]
Cuts the Goss Whale's sounds from the three chosen Pixabay downloads with ffmpeg (needs ffmpeg and ffprobe on PATH):
  idle   : --per-song pieces (5-9 s) from each whale song, taken from their loud parts and spread through each file
           -> idle_1.ogg ... idle_N.ogg (the framework plays one at random every IdleEvery..IdleEveryMax seconds)
  notice : the aggro file, silence trimmed off both ends, at most --notice-max seconds, quick fades -> notice.ogg
           (played when it gets angry)
Every clip: mono (the game plays them in 3D), a slow fade in and fade out (whale song swells, so longer than usual), the
same loudness (-18 LUFS, peaks under -2 dB), Ogg Vorbis. Prints each cut (start, end, fades) so they can be changed by hand.
Only reads the files given and writes into --out."""
import argparse, json, os, re, subprocess, sys

ap = argparse.ArgumentParser()
ap.add_argument("--song", action="append", required=True, help="a whale song file (give it once per file)")
ap.add_argument("--aggro", required=True)
ap.add_argument("--out", default="model")
ap.add_argument("--per-song", type=int, default=3)
ap.add_argument("--idle-min", type=float, default=5.0); ap.add_argument("--idle-max", type=float, default=9.0)
ap.add_argument("--notice-max", type=float, default=5.0)
ap.add_argument("--fade-in", type=float, default=0.8); ap.add_argument("--fade-out", type=float, default=1.5)
ap.add_argument("--notice-fade-in", type=float, default=0.1); ap.add_argument("--notice-fade-out", type=float, default=0.8)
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
    """(start, end) of the parts that aren't silence, and the file's length."""
    total = duration(f)
    r = run(["ffmpeg", "-hide_banner", "-nostats", "-i", f, "-af", f"silencedetect=noise={a.silence_db}dB:d=0.4", "-f", "null", "-"])
    starts = [float(x) for x in re.findall(r"silence_start: (-?[\d.]+)", r.stderr)]
    ends = [float(x) for x in re.findall(r"silence_end: ([\d.]+)", r.stderr)]
    parts, t = [], 0.0
    for i, s in enumerate(starts):
        s = max(0.0, s)
        if s - t > 0.3: parts.append((t, s))
        t = ends[i] if i < len(ends) else total
    if total - t > 0.3: parts.append((t, total))
    return parts or [(0.0, total)], total

def cut(src, start, end, out, fade_in=None, fade_out=None):
    length = end - start
    fi = min(a.fade_in if fade_in is None else fade_in, length / 4); fo = min(a.fade_out if fade_out is None else fade_out, length / 3)
    af = (f"atrim=start={start:.3f}:end={end:.3f},asetpts=PTS-STARTPTS,"
          f"afade=t=in:st=0:d={fi:.3f},afade=t=out:st={length - fo:.3f}:d={fo:.3f},"
          f"loudnorm=I=-18:TP=-2:LRA=11")
    run(["ffmpeg", "-hide_banner", "-y", "-i", src, "-af", af, "-ac", "1", "-ar", "44100", "-c:a", "libvorbis", "-q:a", "5", out])
    print(f"{os.path.basename(out)} from {os.path.basename(src)}: {start:.2f}-{end:.2f} s ({length:.2f} s), fade in {fi:.2f} s, fade out {fo:.2f} s")

# idle: pieces spread through each song's loud parts; a piece is as long as the loud part allows, 5-9 s
k = 0
for song in a.song:
    parts, total = loud_parts(song)
    long_parts = [p for p in parts if p[1] - p[0] >= a.idle_min] or [max(parts, key=lambda p: p[1] - p[0])]
    loud = sum(e - s for s, e in long_parts)
    n = max(1, a.per_song)
    for i in range(n):
        # the point (i+0.5)/n of the way through the loud audio
        target, acc = loud * (i + 0.5) / n, 0.0
        for s, e in long_parts:
            if acc + (e - s) >= target:
                mid = s + (target - acc); break
            acc += e - s
        else:
            s, e = long_parts[-1]; mid = (s + e) / 2
        seg = (s, e)
        want = min(a.idle_max, max(a.idle_min, (seg[1] - seg[0]) / n))
        start = max(seg[0], min(mid - want / 2, seg[1] - want)); end = min(seg[1], start + want)
        if end - start < 1.0: continue
        k += 1
        cut(song, start, end, os.path.join(a.out, f"idle_{k}.ogg"))

# notice: the aggro sound, silence trimmed, capped
parts, total = loud_parts(a.aggro)
start = parts[0][0]; end = min(parts[-1][1], start + a.notice_max)
cut(a.aggro, start, end, os.path.join(a.out, "notice.ogg"), a.notice_fade_in, a.notice_fade_out)
print(f"{k} idle clips and notice.ogg in {a.out}")
