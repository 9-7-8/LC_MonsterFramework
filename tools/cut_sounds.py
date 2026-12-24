"""python -I tools/cut_sounds.py --aggro <steam-hissing-2.mp3> --passive <engine-rumble.mp3> [--out model]
Cuts the Goss Eel's two sounds from the two chosen Pixabay downloads with ffmpeg (needs ffmpeg and ffprobe on PATH):
  aggro   : "Steam Hissing 2", silence trimmed off both ends, at most --aggro-max seconds, a short fade in (it should
            hit hard) and a longer fade out -> notice.ogg (the framework plays it when the eel picks a target and before
            it dives at a player)
  passive : "Engine Rumble", silence trimmed, made into a seamless loop: its end is crossfaded into its start, so it
            can repeat with no click and no dip -> move.ogg (the framework's move loop: it fades this in when the eel
            moves and out when it stops or is stunned, so the loop itself has no fade at its ends)
Every clip: mono (the game plays them in 3D), the same loudness (-18 LUFS, peaks under -2 dB, one gain for the whole
clip so the loop stays seamless), Ogg Vorbis. Prints each cut so it can be changed by hand. Only reads the two files and
writes into --out."""
import argparse, json, os, re, subprocess, sys

ap = argparse.ArgumentParser()
ap.add_argument("--aggro", required=True); ap.add_argument("--passive", required=True)
ap.add_argument("--out", default="model")
ap.add_argument("--aggro-max", type=float, default=2.5)
ap.add_argument("--aggro-fade-in", type=float, default=0.05); ap.add_argument("--aggro-fade-out", type=float, default=0.35)
ap.add_argument("--loop-crossfade", type=float, default=0.5, help="seconds of the loop's end blended into its start")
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

def loud_span(f):
    """(start, end) from the first to the last moment that isn't silence."""
    total = duration(f)
    r = run(["ffmpeg", "-hide_banner", "-nostats", "-i", f, "-af", f"silencedetect=noise={a.silence_db}dB:d=0.05", "-f", "null", "-"])
    starts = [float(x) for x in re.findall(r"silence_start: (-?[\d.]+)", r.stderr)]
    ends = [float(x) for x in re.findall(r"silence_end: ([\d.]+)", r.stderr)]
    start, end = 0.0, total
    if starts and starts[0] <= 0.01 and ends: start = ends[0]               # silence at the very start
    if starts and (len(ends) < len(starts) or ends[-1] >= total - 0.15): end = max(start + 0.1, starts[-1])   # silence at the end
    return start, end, total

def gain_for(src, af):
    """dB to add so the clip (after af) lands at -18 LUFS with true peaks under -2 dB."""
    r = run(["ffmpeg", "-hide_banner", "-nostats", "-i", src, "-filter_complex", af + ",loudnorm=I=-18:TP=-2:print_format=json", "-ac", "1", "-f", "null", "-"])
    m = json.JSONDecoder().raw_decode(r.stderr[r.stderr.rindex("{"):])[0]  # ffmpeg prints more after the block
    i, tp = float(m["input_i"]), float(m["input_tp"])
    if i < -70: return 0.0
    return min(-18.0 - i, -2.0 - tp)

def write(src, af, out, note):
    g = gain_for(src, af)
    run(["ffmpeg", "-hide_banner", "-y", "-i", src, "-filter_complex", f"{af},volume={g:.2f}dB", "-ac", "1", "-ar", "44100", "-c:a", "libvorbis", "-q:a", "5", out])
    print(f"{os.path.basename(out)}: {note}, gain {g:+.1f} dB, {duration(out):.2f} s")

# aggro -> notice.ogg
s, e, _ = loud_span(a.aggro)
e = min(e, s + a.aggro_max); length = e - s
fi = min(a.aggro_fade_in, length / 4); fo = min(a.aggro_fade_out, length / 3)
af = (f"[0:a]aformat=channel_layouts=mono,atrim=start={s:.3f}:end={e:.3f},asetpts=PTS-STARTPTS,"
      f"afade=t=in:st=0:d={fi:.3f},afade=t=out:st={length - fo:.3f}:d={fo:.3f}")
write(a.aggro, af, os.path.join(a.out, "notice.ogg"), f"{s:.2f}-{e:.2f} s, fade in {fi:.2f} s, fade out {fo:.2f} s")

# passive -> move.ogg, a seamless loop: [end crossfaded into start] + middle
s, e, _ = loud_span(a.passive)
length = e - s
xf = min(a.loop_crossfade, length / 4)
if length < 0.4: sys.exit("the passive sound is too short to loop")
af = (f"[0:a]aformat=channel_layouts=mono,atrim=start={s:.3f}:end={e:.3f},asetpts=PTS-STARTPTS,asplit=3[x1][x2][x3];"
      f"[x1]atrim=start={length - xf:.3f}:end={length:.3f},asetpts=PTS-STARTPTS,afade=t=out:st=0:d={xf:.3f}:curve=qsin[tail];"
      f"[x2]atrim=start=0:end={xf:.3f},asetpts=PTS-STARTPTS,afade=t=in:st=0:d={xf:.3f}:curve=qsin[head];"
      f"[tail][head]amix=inputs=2:normalize=0[seam];"
      f"[x3]atrim=start={xf:.3f}:end={length - xf:.3f},asetpts=PTS-STARTPTS[mid];"
      f"[seam][mid]concat=n=2:v=0:a=1")
write(a.passive, af, os.path.join(a.out, "move.ogg"), f"{s:.2f}-{e:.2f} s, looped with a {xf:.2f} s crossfade")
print("Empty slots (no sound yet): idle, attack, hurt, stun, die, grabbed. The game just stays silent for those.")
