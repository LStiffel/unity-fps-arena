"""
Synthesizes the arena's desert wind ambience loop: Assets/Audio/Ambience/DesertWind.wav

Original sound, made from filtered noise, released as CC0 with the project (see Assets/Audio/CREDITS.md).
Every layer is built periodic over the loop length (circular FFT filtering, envelopes with a whole number
of cycles per loop), so the last sample flows into the first and the loop has no seam or click.

Layers:
  body    low, soft rumble that swells with the gusts
  air     mid-band "whoosh", follows the gusts a bit faster
  whistle a few narrow, quiet tones that come and go (wind over the rooftops)
  sand    very quiet high hiss on the strongest gusts

Usage (from the repo root):  python Tools/Audio/generate_desert_wind.py
Needs numpy. Fixed seed: regenerating gives the exact same file.
"""
import os
import wave

import numpy as np

SAMPLE_RATE = 22050      # the wind has almost nothing above 8 kHz: half the rate, half the memory in WebGL
LENGTH_S = 32.0
N = int(SAMPLE_RATE * LENGTH_S)
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Audio", "Ambience", "DesertWind.wav")

rng = np.random.default_rng(20261206)
freqs = np.fft.rfftfreq(N, 1.0 / SAMPLE_RATE)
t = np.arange(N) / N  # 0..1 over the loop


def periodic_noise(shape):
    """White noise shaped in the frequency domain; circular, so it loops perfectly."""
    spectrum = np.fft.rfft(rng.standard_normal(N)) * shape
    out = np.fft.irfft(spectrum, N)
    return out / (np.std(out) + 1e-12)


def band(lo, hi, slope=0.0):
    """Smooth band-pass gain curve (gaussian edges on a log axis), with an optional dB/octave tilt."""
    f = np.maximum(freqs, 1.0)
    lf = np.log2(f)
    g = np.ones_like(f)
    g *= np.where(f < lo, np.exp(-((lf - np.log2(lo)) ** 2) / 0.5), 1.0)
    g *= np.where(f > hi, np.exp(-((lf - np.log2(hi)) ** 2) / 0.5), 1.0)
    if slope:
        g *= (f / lo) ** (slope / 6.02)
    g[0] = 0.0
    return g


def resonance(center, q):
    f = np.maximum(freqs, 1.0)
    bw = center / q
    g = np.exp(-((f - center) ** 2) / (2 * bw ** 2))
    g[0] = 0.0
    return g


def gusts(max_cycles, sharpness=1.0):
    """Slow random envelope in 0..1, periodic over the loop (only whole cycles per loop)."""
    env = np.zeros(N)
    for k in range(1, max_cycles + 1):
        env += rng.normal() / k ** 0.8 * np.cos(2 * np.pi * k * t + rng.uniform(0, 2 * np.pi))
    env = (env - env.min()) / (env.max() - env.min())
    return env ** sharpness


base_gust = gusts(6)          # the main breathing of the wind, a few long swells per loop
fast_gust = gusts(14)

body = periodic_noise(band(40, 260, slope=-3.0)) * (0.55 + 0.45 * base_gust)
air = periodic_noise(band(250, 1600, slope=-4.0)) * (0.25 + 0.75 * (0.6 * base_gust + 0.4 * fast_gust) ** 1.4)

whistle = np.zeros(N)
for center in (540.0, 690.0, 870.0):
    tone = periodic_noise(resonance(center, q=18.0))
    whistle += tone * gusts(5, sharpness=3.0) * base_gust

sand = periodic_noise(band(3000, 7500)) * base_gust ** 3

mix = 1.0 * body + 0.55 * air + 0.10 * whistle + 0.06 * sand

# "Light" wind: sits quietly under the game, the AudioSource volume and the mixer do the rest
mix *= 10 ** (-20 / 20) / np.sqrt(np.mean(mix ** 2))
peak = np.max(np.abs(mix))
if peak > 0.89:  # keep the peaks under -1 dBFS
    mix *= 0.89 / peak

os.makedirs(os.path.dirname(OUT), exist_ok=True)
pcm = np.round(mix * 32767).astype("<i2")
with wave.open(OUT, "wb") as w:
    w.setnchannels(1)
    w.setsampwidth(2)
    w.setframerate(SAMPLE_RATE)
    w.writeframes(pcm.tobytes())

seam = abs(int(pcm[-1]) - int(pcm[0]))
print(f"Wrote {os.path.normpath(OUT)}: {LENGTH_S:.0f} s, {SAMPLE_RATE} Hz mono, "
      f"peak {20 * np.log10(np.max(np.abs(mix))):.1f} dBFS, loop seam step {seam}")
