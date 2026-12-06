"""
Synthesizes the player rifle's dry-fire click and reload:
  Assets/Audio/Weapons/RifleEmptyClick.wav   short, dry "tick-clack" of the trigger and hammer on an empty chamber
  Assets/Audio/Weapons/RifleReload.wav       one clip timed to WeaponData.reloadTime (2.0 s on the AK74)

Original sounds, made from noise bursts and damped metal resonances, released as CC0 with the project
(see Assets/Audio/CREDITS.md). Punchy / arcade direction: the mechanical hits are exaggerated so they
read clearly over gunfire.

Reload timeline (seconds), the gun is ready at the end of the clip:
  0.06  magazine release button
  0.14  old magazine slides out, 0.40 thump as it leaves the well
  0.55  hand in the pouch (cloth rustle)
  0.98  new magazine slides in, 1.12 hard seat "clack"
  1.42  bolt pulled back, 1.60 click at the rear stop
  1.74  bolt slams home (loudest hit), short ring-out until 2.0

If reloadTime changes, change RELOAD_LENGTH_S and the event times, then regenerate.
WeaponData warns in the editor when the reload clip and reloadTime disagree.

Usage (from the repo root):  python Tools/Audio/generate_weapon_sounds.py
Needs numpy. Fixed seed: regenerating gives the exact same files.
"""
import os
import wave

import numpy as np

SAMPLE_RATE = 44100      # transients and metal ring need the full band
RELOAD_LENGTH_S = 2.0    # = AK74 reloadTime
OUT_DIR = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "Audio", "Weapons")

rng = np.random.default_rng(20261207)


def butter_band(x, lo, hi):
    """Zero-phase band-pass in the frequency domain (clips are short, so one FFT is fine)."""
    spectrum = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1.0 / SAMPLE_RATE)
    g = np.ones_like(f)
    if lo:
        g /= np.sqrt(1 + (lo / np.maximum(f, 1.0)) ** 4)
    if hi:
        g /= np.sqrt(1 + (f / hi) ** 4)
    return np.fft.irfft(spectrum * g, len(x))


def metal_hit(length_s, partials, decay_s, noise_level=0.6, noise_band=(1500, 9000), click_s=0.004):
    """A strike on a metal part: a short filtered noise click plus inharmonic damped sine partials."""
    n = int(length_s * SAMPLE_RATE)
    t = np.arange(n) / SAMPLE_RATE
    out = np.zeros(n)
    for i, freq in enumerate(partials):
        amp = 1.0 / (1 + i * 0.6)
        d = decay_s / (1 + i * 0.35)              # higher partials die faster
        out += amp * np.sin(2 * np.pi * freq * t + rng.uniform(0, 2 * np.pi)) * np.exp(-t / d)
    out /= np.max(np.abs(out)) + 1e-12
    click = butter_band(rng.standard_normal(n), *noise_band) * np.exp(-t / click_s)
    click /= np.max(np.abs(click)) + 1e-12
    return out + noise_level * click


def thump(length_s, freq, decay_s, drop=0.5):
    """Low body thump with a little pitch drop (plastic/steel magazine hitting the receiver)."""
    n = int(length_s * SAMPLE_RATE)
    t = np.arange(n) / SAMPLE_RATE
    f = freq * (1 + drop * np.exp(-t / 0.01))
    phase = 2 * np.pi * np.cumsum(f) / SAMPLE_RATE
    return np.sin(phase) * np.exp(-t / decay_s)


def scrape(length_s, lo, hi, attack=0.3, rattle_hz=0.0, rise=0.0):
    """Metal-on-metal slide: band-passed noise with a soft envelope, optional rattle and upward sweep."""
    n = int(length_s * SAMPLE_RATE)
    t = np.linspace(0, 1, n)
    noise = butter_band(rng.standard_normal(n), lo, hi)
    if rise:  # brighten towards the end by mixing in a higher band
        noise = (1 - rise * t) * noise + rise * t * butter_band(rng.standard_normal(n), lo * 1.8, hi * 1.4)
    env = np.minimum(t / attack, 1.0) * (1 - t) ** 0.7
    if rattle_hz:
        tt = np.arange(n) / SAMPLE_RATE
        env *= 0.55 + 0.45 * np.abs(np.sin(np.pi * rattle_hz * tt + rng.uniform(0, np.pi))) ** 3
    noise /= np.max(np.abs(noise)) + 1e-12
    return noise * env


def rustle(length_s):
    """Cloth / pouch rustle: soft mid noise with irregular grain."""
    n = int(length_s * SAMPLE_RATE)
    t = np.linspace(0, 1, n)
    grain = np.abs(butter_band(rng.standard_normal(n), 0, 30))  # slow random amplitude
    grain /= np.max(grain) + 1e-12
    noise = butter_band(rng.standard_normal(n), 600, 4500)
    noise /= np.max(np.abs(noise)) + 1e-12
    return noise * grain * np.sin(np.pi * t) ** 0.8


def place(track, clip, at_s, gain_db):
    start = int(at_s * SAMPLE_RATE)
    end = min(len(track), start + len(clip))
    track[start:end] += clip[: end - start] * 10 ** (gain_db / 20)


def finish(mix, peak_db):
    """Fade the very edges (no click at start/end), then normalize the peak."""
    fade = int(0.002 * SAMPLE_RATE)
    mix[:fade] *= np.linspace(0, 1, fade)
    mix[-fade:] *= np.linspace(1, 0, fade)
    return mix * (10 ** (peak_db / 20) / (np.max(np.abs(mix)) + 1e-12))


def write(name, mix):
    path = os.path.normpath(os.path.join(OUT_DIR, name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    pcm = np.round(np.clip(mix, -1, 1) * 32767).astype("<i2")
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SAMPLE_RATE)
        w.writeframes(pcm.tobytes())
    print(f"Wrote {path}: {len(mix) / SAMPLE_RATE:.3f} s, {SAMPLE_RATE} Hz mono, "
          f"peak {20 * np.log10(np.max(np.abs(mix))):.1f} dBFS")


# --- Empty click: trigger "tick" then the hammer falling on nothing, dry and short ----------------
click = np.zeros(int(0.14 * SAMPLE_RATE))
place(click, metal_hit(0.05, [3100, 4870, 7300], 0.006, noise_level=0.8, noise_band=(2500, 11000)), 0.000, -9)
place(click, metal_hit(0.11, [1850, 2960, 4420, 6900], 0.018, noise_level=0.9, click_s=0.003), 0.016, 0)
place(click, thump(0.06, 210, 0.012, drop=0.3), 0.016, -14)  # a bit of body so it's not just a tick
write("RifleEmptyClick.wav", finish(click, -1.0))

# --- Reload, 2.0 s --------------------------------------------------------------------------------
reload_mix = np.zeros(int(RELOAD_LENGTH_S * SAMPLE_RATE))

# Magazine out
place(reload_mix, metal_hit(0.06, [2600, 4100, 6300], 0.008, noise_level=0.7), 0.06, -12)   # release button
place(reload_mix, scrape(0.26, 900, 5000, attack=0.15, rattle_hz=22), 0.14, -16)            # slide out
place(reload_mix, thump(0.12, 150, 0.03, drop=0.4), 0.40, -13)                               # leaves the well
place(reload_mix, metal_hit(0.08, [1300, 2150, 3400], 0.02, noise_level=0.4), 0.40, -18)

# New magazine from the pouch
place(reload_mix, rustle(0.34), 0.55, -24)

# Magazine in: slide, then a hard, satisfying seat
place(reload_mix, scrape(0.14, 1100, 6000, attack=0.4, rattle_hz=30), 0.98, -15)
place(reload_mix, thump(0.16, 120, 0.045, drop=0.6), 1.12, -5)
place(reload_mix, metal_hit(0.18, [980, 1640, 2710, 4230], 0.04, noise_level=0.9, click_s=0.005), 1.12, -3)

# Bolt: pull back with a rising scrape, click at the rear, then the slam home
place(reload_mix, metal_hit(0.05, [2300, 3800], 0.006, noise_level=0.6), 1.40, -16)          # hand grabs the handle
place(reload_mix, scrape(0.18, 1400, 7000, attack=0.25, rise=0.7), 1.42, -12)
place(reload_mix, metal_hit(0.08, [2050, 3320, 5150], 0.012, noise_level=0.8), 1.60, -9)
place(reload_mix, thump(0.22, 95, 0.06, drop=0.8), 1.74, -2)
place(reload_mix, metal_hit(0.26, [760, 1290, 2140, 3380, 5020], 0.07, noise_level=1.0, click_s=0.006), 1.74, 0)
write("RifleReload.wav", finish(reload_mix, -1.0))
