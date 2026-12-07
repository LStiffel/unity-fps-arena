"""
Builds the player rifle's dry-fire click and reload from the "Free Weapon SFX" Asset Store pack:
  Assets/DowloadedAssets/_Built/Weapons/RifleEmptyClick.wav
  Assets/DowloadedAssets/_Built/Weapons/RifleReload.wav

The pack (and so everything built from it) is under the Asset Store EULA: usable in our builds, but the
files can't be redistributed, so the pack and the built clips are git-ignored like the other packs.
Only this script and the clips' .meta GUIDs (referenced by AK74.asset) live in the repo.

Empty click: the pack has no dry fire. The handgun "aim" foley has one isolated, dry metal click,
trimmed around its transient and brought up so it reads over the game.

Reload: the 4 AR reload pieces laid out on one clip of RELOAD_LENGTH_S (= WeaponData.reloadTime),
so the bolt release (the 2nd hit of "charge") lands just before the gun is ready again:
  0.00 mag out   0.35 mag draw (pouch)   0.75 mag in   1.25 charge (bolt back ~1.27, release ~1.56)
If reloadTime changes, change RELOAD_LENGTH_S and the times, then run the script again.
WeaponData warns in the editor when the reload clip and reloadTime disagree.

Setup: import "Free Weapon SFX" from the Asset Store and move its FreeWeaponSFX_v1.1 folder to
Assets/DowloadedAssets/_AssetPacks/. Then, from the repo root:
  python Tools/Audio/build_weapon_sounds.py
Needs numpy.
"""
import os
import wave

import numpy as np

ROOT = os.path.join(os.path.dirname(__file__), "..", "..")
PACK = os.path.join(ROOT, "Assets", "DowloadedAssets", "_AssetPacks", "FreeWeaponSFX_v1.1")
OUT_DIR = os.path.join(ROOT, "Assets", "DowloadedAssets", "_Built", "Weapons")
SAMPLE_RATE = 44100
RELOAD_LENGTH_S = 2.0

RELOAD_STEPS = [  # (pack file, start time in s, gain in dB)
    ("AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav", 0.00, 0.0),
    ("AssaultRifle/Reload/sfx_wpn_ar_reload_02_magDraw.wav", 0.35, 0.0),
    ("AssaultRifle/Reload/sfx_wpn_ar_reload_03_magIn.wav", 0.75, 0.0),
    ("AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav", 1.25, 0.0),
]
CLICK_SOURCE = "Handgun/Foley/sfx_wpn_hgn_foley_aim_02.wav"
CLICK_PEAK_DB = -3.0


def load(rel):
    with wave.open(os.path.join(PACK, rel)) as w:
        assert w.getframerate() == SAMPLE_RATE and w.getsampwidth() == 2, rel
        data = np.frombuffer(w.readframes(w.getnframes()), "<i2").astype(np.float64) / 32768
        return data.reshape(-1, w.getnchannels())


def fade_edges(x, ms=3):
    n = int(ms / 1000 * SAMPLE_RATE)
    x[:n] *= np.linspace(0, 1, n)[:, None]
    x[-n:] *= np.linspace(1, 0, n)[:, None]
    return x


def write(name, x):
    path = os.path.normpath(os.path.join(OUT_DIR, name))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    pcm = np.round(np.clip(x, -1, 32767 / 32768) * 32768).astype("<i2")
    with wave.open(path, "wb") as w:
        w.setnchannels(x.shape[1])
        w.setsampwidth(2)
        w.setframerate(SAMPLE_RATE)
        w.writeframes(pcm.tobytes())
    print(f"Wrote {path}: {len(x) / SAMPLE_RATE:.3f} s, {x.shape[1]} ch, "
          f"peak {20 * np.log10(np.max(np.abs(x)) + 1e-12):.1f} dBFS")


# --- Empty click: cut 20 ms before the transient to 120 ms after, then normalize -----------------
src = load(CLICK_SOURCE)
hit = int(np.argmax(np.abs(src).max(axis=1)))
click = src[max(0, hit - int(0.02 * SAMPLE_RATE)): hit + int(0.12 * SAMPLE_RATE)].copy()
click *= 10 ** (CLICK_PEAK_DB / 20) / np.max(np.abs(click))
write("RifleEmptyClick.wav", fade_edges(click))

# --- Reload ------------------------------------------------------------------------------------------
reload_mix = np.zeros((int(RELOAD_LENGTH_S * SAMPLE_RATE), 2))
for rel, at, gain_db in RELOAD_STEPS:
    part = load(rel) * 10 ** (gain_db / 20)
    start = int(at * SAMPLE_RATE)
    end = min(len(reload_mix), start + len(part))
    reload_mix[start:end] += part[: end - start]
    if start + len(part) > len(reload_mix):
        cut = np.abs(part[end - start:]).max()
        assert cut < 10 ** (-50 / 20), f"{rel} is cut off while still audible ({20 * np.log10(cut):.0f} dB)"
peak = np.max(np.abs(reload_mix))
if peak > 0.89:  # pieces overlapping: keep it under -1 dBFS
    reload_mix *= 0.89 / peak
write("RifleReload.wav", fade_edges(reload_mix))
