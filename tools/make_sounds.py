#!/usr/bin/env python3
"""make_sounds.py - synthesises the EOSAT-1 VR sounds (27 Nov 2026). No downloaded audio, so no licence questions.

    python tools/make_sounds.py            # writes Assets/Resources/Audio/*.wav
    python tools/make_sounds.py OUT_DIR

Needs Python 3.8+ and numpy. Every sound is made from sine waves and shaped noise, here, from the numbers below:

  ambience_pad.wav       64 s seamless loop: a low, slow "space" pad (A / E fifths, two octaves) with a faint airy
                         layer. Every partial and every slow swell is a whole number of cycles in 64 s, so the end
                         joins the start exactly (no click, no seam). No melody and no rhythm, so it does not tire
                         over a 15-minute demo. Mono 22.05 kHz (streamed by Unity).
  ui_click.wav           30 ms soft "tick" for every panel button press.
  ui_click_disabled.wav  45 ms lower, duller, quieter tick for a press on a greyed-out button.
  alert_bad.wav          gentle two-note falling chime (E5 -> C5, bell-like, about 1.4 s) when the data goes bad.
  alert_ok.wav           one soft rising note (C5 -> G5) when the data is good again.

Change a number, run the script again, and Unity re-imports the files.
"""
import os
import sys
import wave

import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "Assets", "Resources", "Audio")


def write_wav(name, samples, rate):
    """16-bit mono PCM."""
    samples = np.clip(samples, -1.0, 1.0)
    data = (samples * 32767.0).astype("<i2").tobytes()
    path = os.path.join(OUT, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(data)
    print("  %-22s %6.2f s  %7.1f kB  peak %5.1f dBFS" % (name, len(samples) / rate, len(data) / 1024.0,
                                                     20 * np.log10(max(1e-9, np.max(np.abs(samples))))))


def db(x):
    return 10.0 ** (x / 20.0)


# ---------------------------------------------------------------------------------------------------- ambience

def ambience(rate=22050, seconds=64):
    L = seconds
    n = rate * L
    t = np.arange(n) / rate
    rng = np.random.default_rng(1103)          # fixed seed: the same file every time
    out = np.zeros(n)

    def q(f):
        """Nearest frequency with a whole number of cycles in the loop (so the loop is seamless)."""
        return round(f * L) / L

    def swell(cycles, phase):
        """Slow 0..1 swell, 'cycles' times per loop."""
        return 0.5 + 0.5 * np.sin(2 * np.pi * cycles * t / L + phase)

    # the pad: A1, E2, A2, E3 (fifths, no third: neither happy nor sad), each a soft stack of harmonics,
    # each with a slightly detuned twin (slow beating, like a chorus)
    voices = [(55.0, 1.00), (82.4069, 0.70), (110.0, 0.55), (164.8138, 0.30), (220.0, 0.12)]
    for k, (f, amp) in enumerate(voices):
        env = 0.78 + 0.22 * swell(1 + k % 3, rng.uniform(0, 2 * np.pi))
        for h, hamp in ((1, 1.0), (2, 0.35), (3, 0.12), (4, 0.05)):
            for detune in (-2.0 / L, 2.0 / L):
                fr = q(f * h) + detune
                out += amp * hamp * env * np.sin(2 * np.pi * fr * t + rng.uniform(0, 2 * np.pi))

    # a faint "air" layer: many quiet partials between 300 and 1800 Hz with random phases, i.e. soft noise,
    # but periodic in the loop, so it loops seamlessly too; it breathes in and out twice per loop
    air = np.zeros(n)
    for _ in range(260):
        f = q(rng.uniform(300.0, 1800.0))
        air += np.sin(2 * np.pi * f * t + rng.uniform(0, 2 * np.pi)) / (f / 300.0)
    air /= np.max(np.abs(air))
    out /= np.max(np.abs(out))
    out = out + db(-26) * air * (0.6 + 0.4 * swell(2, 1.0))

    out /= np.max(np.abs(out))
    return out * db(-6), rate


# ---------------------------------------------------------------------------------------------------- UI

def click(rate=44100, freq=1750.0, tau=0.0045, length=0.030, level_db=-12.0, noise_db=-30.0):
    n = int(rate * length)
    t = np.arange(n) / rate
    rng = np.random.default_rng(7)
    env = np.exp(-t / tau)
    attack = np.minimum(1.0, t / 0.0008)                     # 0.8 ms fade-in: no pop
    tone = np.sin(2 * np.pi * freq * t) + 0.25 * np.sin(2 * np.pi * freq * 2.01 * t)
    noise = rng.standard_normal(n) * np.exp(-t / 0.0012)
    s = (tone * env + db(noise_db - level_db) * noise) * attack
    s[-int(rate * 0.003):] *= np.linspace(1, 0, int(rate * 0.003))   # fade-out
    return s / np.max(np.abs(s)) * db(level_db), rate


def click_disabled(rate=44100):
    # lower, softer, a touch longer, almost no top end: reads as "nothing happened"
    s, r = click(rate, freq=520.0, tau=0.007, length=0.045, level_db=-20.0, noise_db=-60.0)
    return s, r


# ---------------------------------------------------------------------------------------------------- alerts

def bell(t, f, tau):
    """A soft bell: fundamental plus two quiet partials, each dying away (higher ones faster)."""
    return (np.sin(2 * np.pi * f * t) * np.exp(-t / tau)
            + 0.30 * np.sin(2 * np.pi * f * 2.0 * t) * np.exp(-t / (tau * 0.55))
            + 0.08 * np.sin(2 * np.pi * f * 3.01 * t) * np.exp(-t / (tau * 0.35)))


def chime(notes, rate=44100, length=1.5, tau=0.38, level_db=-9.0):
    n = int(rate * length)
    t = np.arange(n) / rate
    out = np.zeros(n)
    for start, f, amp in notes:
        k = int(start * rate)
        tt = t[: n - k]
        attack = np.minimum(1.0, tt / 0.006)                  # 6 ms soft attack
        out[k:] += amp * bell(tt, f, tau) * attack
    out[-int(rate * 0.05):] *= np.linspace(1, 0, int(rate * 0.05))
    return out / np.max(np.abs(out)) * db(level_db), rate


def main():
    os.makedirs(OUT, exist_ok=True)
    print("writing to", OUT)
    write_wav("ambience_pad.wav", *ambience())
    write_wav("ui_click.wav", *click())
    write_wav("ui_click_disabled.wav", *click_disabled())
    # bad data: E5 then C5 (a falling major third: "attention", not "alarm")
    write_wav("alert_bad.wav", *chime([(0.0, 659.25, 1.0), (0.30, 523.25, 0.9)], length=1.5, level_db=-9.0))
    # back to normal: C5 then G5, softer and shorter
    write_wav("alert_ok.wav", *chime([(0.0, 523.25, 0.6), (0.16, 783.99, 0.8)], length=1.0, tau=0.28, level_db=-15.0))


if __name__ == "__main__":
    main()
