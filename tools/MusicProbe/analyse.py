"""Finds the gaps in a recorded constant tone and matches them to the probe's events on the same clock.

usage: analyse.py OUT.raw OUT.meta EVENTS.log
A gap: a 5 ms window whose RMS falls under half the tone's, or a sample step steeper than the tone can make (a click, a
cut in the waveform). The recording is aligned with the source by the tone's onset against the probe's "play" event.
"""
import array, math, sys

RATE = 48000
raw, meta, events = sys.argv[1:4]
samples = array.array("h")
with open(raw, "rb") as f:
    samples.frombytes(f.read())
first_ns, _ = map(int, open(meta).read().split())
evs = []
for line in open(events):
    parts = line.split(None, 2)
    if len(parts) >= 2 and parts[0] == "EVT":
        evs.append((int(parts[1]), parts[2].strip() if len(parts) > 2 else ""))
play_ns = next(ns for ns, name in evs if name == "play")
quit_ns = next((ns for ns, name in evs if name == "quit"), evs[-1][0])

x = [s / 32768.0 for s in samples]
# the tone's onset: the first sample above a tenth of full scale
onset = next(i for i, v in enumerate(x) if abs(v) > 0.1)
onset_ns = first_ns + onset * 1_000_000_000 // RATE
print(f"recorded {len(x) / RATE:.1f} s; tone onset {(onset_ns - play_ns) / 1e6:.1f} ms after the play event "
      f"(output latency plus capture)")
# the reference amplitude: the tone's peak over its first second
amp = max(abs(v) for v in x[onset:onset + RATE])
step = amp * 2 * math.pi * 441 / RATE
print(f"tone amplitude {amp:.3f}, largest step a 441 Hz sine makes {step:.4f}")

def at(i):  # a sample's time on the probe's clock (the recorder's timestamp of the first sample), relative to the play event
    return (first_ns - play_ns) / 1e9 + i / RATE

def phase_at(sec):
    name = "before"
    for e_ns, e in evs:
        if (e_ns - play_ns) / 1e9 <= sec and e.startswith("begin "):
            name = e[6:]
    return name

end = int((quit_ns - first_ns) / 1e9 * RATE)
end = min(end, len(x))
W = RATE // 200
gaps = []
i = onset + W
while i + W <= end:
    rms = math.sqrt(sum(v * v for v in x[i:i + W]) / W)
    if rms < amp / math.sqrt(2) * 0.5:
        j = i
        while j + W <= end and math.sqrt(sum(v * v for v in x[j:j + W]) / W) < amp / math.sqrt(2) * 0.5:
            j += W
        gaps.append(("silence", i, j))
        i = j
    i += W
clicks = [k for k in range(onset + 1, end) if abs(x[k] - x[k - 1]) > 3 * step]
# merge clicks closer than 5 ms
merged = []
for k in clicks:
    if merged and k - merged[-1][1] < W:
        merged[-1] = (merged[-1][0], k)
    else:
        merged.append((k, k))
for a, b in merged:
    if not any(g[1] <= a <= g[2] + W for g in gaps):
        gaps.append(("click", a, b))
gaps.sort(key=lambda g: g[1])

print("\nevents (relative to the play event):")
for ns, name in evs:
    if name.startswith("long-frame"): continue
    print(f"  {(ns - play_ns) / 1e9:8.3f} s  {name}")
lf = [float(n.split()[1]) for _, n in evs if n.startswith("long-frame")]
print(f"long frames (>50 ms): {len(lf)}, longest {max(lf, default=0):.0f} ms")
print(f"\ngaps: {len(gaps)}")
for kind, a, b in gaps:
    print(f"  {at(a):8.3f} s  {kind:7s} {(b - a) / RATE * 1000:6.1f} ms  during {phase_at(at(a))}")
