"""Records the null sink's monitor (the OS output, after the device mixing) with CLOCK_MONOTONIC timestamps.

usage: record.py OUT.raw OUT.meta   (stops on SIGTERM)
"""
import signal, subprocess, sys, time

raw, meta = sys.argv[1], sys.argv[2]
p = subprocess.Popen(["parec", "-d", "rec.monitor", "--raw", "--format=s16le", "--rate=48000", "--channels=1",
                      "--latency-msec=5"], stdout=subprocess.PIPE)
running = True
def stop(*_):
    global running
    running = False
signal.signal(signal.SIGTERM, stop)
first = None
total = 0
best = None  # the smallest (read time - samples read / rate): the chunk that came with the least delay
with open(raw, "wb") as f:
    while running:
        b = p.stdout.read1(4096)
        if not b:
            break
        now = time.monotonic_ns()
        if first is None:
            first = now
        total += len(b)
        f.write(b)
        start = now - (total // 2) * 1_000_000_000 // 48000
        if best is None or start < best:
            best = start
p.terminate()
with open(meta, "w") as m:
    # the time of the first sample: the read with the least delay, less the samples before it
    m.write(f"{best} {total // 2}\n")
