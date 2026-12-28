#!/usr/bin/env python3
"""Makes the lane's own sounds (assets/game/sound/league/fx/*.ogg) from nothing but arithmetic: no recording, no sound of the game's.

    python3 make.py <assets/game/sound/league/fx>        (needs numpy and pedalboard)

The game's own sounds serve wherever one fits (assets/league/fx.xml); these are for what the original never had: a level gained, a
recall, a heal, a blessing, a dash, a fuse, a beam, a horn, the coin of a kill. The same numbers every time: the noise has a seed.
"""
import os
import sys

import numpy as np
from pedalboard import HighpassFilter, Limiter, LowpassFilter, Pedalboard, Reverb
from pedalboard.io import AudioFile

RATE = 44100
dice = np.random.default_rng(2008)


def time(seconds):
    return np.arange(int(RATE * seconds)) / RATE


def sine(frequency, t):
    """A sine of a frequency, or of one that glides (an array)."""
    return np.sin(2 * np.pi * np.cumsum(np.broadcast_to(frequency, t.shape)) / RATE)


def fall(t, seconds, attack=0.004):
    """In at once, out within about the seconds."""
    return np.minimum(1, t / attack) * np.exp(-4.6 * t / seconds)


def swell(t, up, down):
    """Up over a time, down at the end."""
    return np.clip(t / up, 0, 1) ** 1.5 * np.clip((t[-1] - t) / down, 0, 1)


def bell(frequency, t, seconds):
    """A small bell: its partials ring the shorter the higher they are."""
    return sum(a * sine(frequency * r, t) * fall(t, seconds / r ** 0.7) for r, a in ((1, 1), (2.0, 0.5), (2.76, 0.32), (5.4, 0.14)))


def band(t, centre, width):
    """Noise in a band around a frequency that may glide: a noise's spectrum moved there."""
    slow = np.convolve(dice.standard_normal(len(t) + 400), np.hanning(max(3, int(RATE / width)))[:400], "same")[:len(t)]
    return slow / (np.abs(slow).max() + 1e-9) * sine(centre, t)


def at(whole, start, piece):
    i = int(start * RATE)
    n = min(len(piece), len(whole) - i)
    whole[i:i + n] += piece[:n]


def level():
    t = time(1.5)
    out = np.zeros_like(t)
    for i, f in enumerate((523.25, 659.25, 783.99, 1046.5)):
        at(out, 0.09 * i, bell(f, time(1.5 - 0.09 * i), 0.9 + 0.12 * i) * (0.7 + 0.1 * i))
    return out


def recall():
    # as long as a recall takes (RecallTicks): it rises until the hero is gone
    t = time(6.0)
    rise = t / 6.0
    hum = sum(sine(f * 2 ** (rise * 0.5), t) * (0.6 + 0.4 * np.sin(2 * np.pi * (3 + 5 * rise) * t + i)) for i, f in enumerate((220, 330, 440.7, 554.4)))
    air = band(t, 1400 + 2600 * rise ** 2, 500) * rise
    return (hum * 0.2 + air * 0.5) * (0.3 + 0.7 * rise) * swell(t, 0.25, 0.12)


def home():
    t = time(1.3)
    low = sine(150 * np.exp(-6 * t) + 60, t) * fall(t, 0.5)
    out = low * 0.8 + band(t, 2600 * np.exp(-3 * t) + 500, 700) * fall(t, 0.5) * 0.6
    at(out, 0.03, bell(880, time(1.2), 1.0) * 0.35)
    return out


def heal():
    t = time(1.3)
    out = np.zeros_like(t)
    for i, f in enumerate((587.3, 740, 880, 1174.7, 1480)):
        at(out, 0.07 * i, sine(f * (1 + 0.012 * np.sin(2 * np.pi * 5 * time(1.0))), time(1.0)) * swell(time(1.0), 0.08, 0.7) * 0.4)
    return out + band(t, 5200, 900) * swell(t, 0.3, 0.8) * 0.12


def blessing():
    t = time(2.0)
    chord = sum(sine(f * k * (1 + d + 0.004 * np.sin(2 * np.pi * 4.6 * t + k)), t) / k for f in (261.6, 329.6, 392, 523.25) for d in (-0.003, 0.002) for k in (1, 2, 3))
    return chord * swell(t, 0.35, 1.2) * 0.2


def dash():
    t = time(0.55)
    return band(t, 700 + 2600 * np.sin(np.pi * t / 0.55), 900) * np.sin(np.pi * t / 0.55) ** 2


def fuse():
    # as long as the Miner's fuse burns (league.ability.undermine, Ticks)
    t = time(1.5)
    crackle = np.zeros_like(t)
    for start in dice.uniform(0, 1.4, 70):
        at(crackle, start, dice.standard_normal(200) * np.exp(-np.arange(200) / 30) * dice.uniform(0.3, 1))
    return (band(t, 5200, 2500) * 0.55 + crackle * 0.35) * (0.6 + 0.4 * t / 1.5) * np.clip((1.5 - t) / 0.03, 0, 1)


def beam():
    t = time(1.0)
    return sine(2100 * np.exp(-5 * t) + 320, t) * fall(t, 0.6) * 0.6 + band(t, 3800 * np.exp(-3 * t) + 900, 1600) * fall(t, 0.7) * 0.7


def horn():
    t = time(1.3)
    f = np.where(t < 0.32, 233.1, 311.1) * (1 + 0.004 * np.sin(2 * np.pi * 5.2 * t))
    tone = sum(sine(f * k, t) * a for k, a in ((1, 1), (2, 0.8), (3, 0.6), (4, 0.38), (5, 0.22), (6, 0.1)))
    breath = np.minimum(1, t / 0.04) * np.where((t > 0.27) & (t < 0.33), 0.35, 1) * np.clip((1.3 - t) / 0.45, 0, 1)
    return np.tanh(tone * 0.5) * np.convolve(breath, np.ones(600) / 600, "same")


def coin():
    t = time(0.4)
    out = bell(2637, t, 0.22) * 0.7
    at(out, 0.055, bell(3520, time(0.34), 0.3))
    return out


# the name, the share of a hall around it, the loudness of its loudest moment
SOUNDS = {level: (0.28, 0.7), recall: (0.2, 0.6), home: (0.25, 0.8), heal: (0.25, 0.6), blessing: (0.3, 0.7), dash: (0.08, 0.8), fuse: (0.04, 0.6),
          beam: (0.2, 0.85), horn: (0.25, 0.75), coin: (0.1, 0.5)}


def main(folder):
    os.makedirs(folder, exist_ok=True)
    for make, (wet, peak) in SOUNDS.items():
        dry = make()
        tail = 0.0 if make in (recall, fuse) else 0.5
        dry = np.concatenate([dry, np.zeros(int(tail * RATE))]).astype(np.float32)
        board = Pedalboard([HighpassFilter(60), LowpassFilter(12000), Reverb(room_size=0.5, damping=0.5, wet_level=wet, dry_level=1 - wet, width=0.0), Limiter(-1.0)])
        done = board(dry[None, :], RATE)[0]
        done = done / np.abs(done).max() * peak
        done[-int(0.02 * RATE):] *= np.linspace(1, 0, int(0.02 * RATE))
        path = os.path.join(folder, make.__name__ + ".ogg")
        with AudioFile(path, "w", RATE, 1, quality="96 kbps") as out:
            out.write(done[None, :].astype(np.float32))
        loud = 20 * np.log10(np.sqrt(np.mean(done ** 2)) + 1e-9)
        print(f"{make.__name__:10s} {len(done) / RATE:4.2f} s, {loud:6.1f} dB, {os.path.getsize(path) // 1024} KB")


if __name__ == "__main__":
    main(sys.argv[1])
