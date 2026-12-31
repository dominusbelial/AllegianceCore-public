#!/usr/bin/env python3
"""SP2 - computes the explosion sounds of the New look. No recordings, everything from here is ours (MIT).

    python3 explosions.py <out folder> [character ...]     needs numpy; writes 48 kHz, 16-bit, mono WAV files
    character: mix (the default, in the game), film or sharp

A blast is made of layers: crack (the first milliseconds), body (roaring noise that darkens), boom (a falling low tone),
metal (torn plates ringing and tumbling), rubble (rock), crackle, and a tail that ends when the picture ends.
Each size has several variants, so the same blast is never heard twice in a row.
"""
import sys, wave, zlib
from pathlib import Path
import numpy as np

RATE = 48000


def times(seconds):
    return np.arange(int(seconds * RATE)) / RATE


def shaped_noise(rng, seconds, cutoff, floor=25.0, slope=1.0, tilt=0.5):
    """Noise whose spectrum changes over time. cutoff(t) in Hz: above it the level falls by `slope` * 12 dB per octave."""
    size, hop = 2048, 512
    n = int(seconds * RATE) + 2 * size
    noise = rng.standard_normal(n)
    window = np.sqrt(np.hanning(size + 1)[:-1])
    freq = np.maximum(np.fft.rfftfreq(size, 1 / RATE), 1.0)
    out = np.zeros(n)
    for start in range(0, n - size, hop):
        t = max(0.0, (start + size / 2 - size) / RATE)
        fc = cutoff(t)
        gain = (freq / 200.0) ** -tilt / (1 + (freq / fc) ** 2) ** slope / (1 + (floor / freq) ** 4)
        out[start:start + size] += np.fft.irfft(np.fft.rfft(noise[start:start + size] * window) * gain) * window
    out = out[size:size + int(seconds * RATE)]
    return out / (np.sqrt(np.mean(out ** 2)) + 1e-9)


def slow_random(rng, seconds, rate_hz, depth):
    """Turbulence: a level that wanders. Never below zero."""
    points = max(4, int(seconds * rate_hz) + 3)
    x = np.linspace(0, points - 1, int(seconds * RATE))
    return np.maximum(0.05, 1 + depth * np.interp(x, np.arange(points), rng.standard_normal(points)))


def envelope(t, attack, decay, hold=0.0):
    return np.minimum(1, t / attack) * np.exp(-np.maximum(0, t - attack - hold) / decay)


def crack(rng, length=0.09, count=3, bright=9000):
    t = times(length)
    out = np.zeros(len(t))
    for i in range(count):
        at = 0 if i == 0 else rng.uniform(0.008, 0.055)
        k = t - at
        on = k >= 0
        noise = np.diff(rng.standard_normal(len(t) + 1)) * 0.6 + rng.standard_normal(len(t)) * 0.6
        out += np.where(on, noise * np.exp(-np.maximum(0, k) / rng.uniform(0.004, 0.012)), 0) * (1 if i == 0 else rng.uniform(0.35, 0.7))
    spectrum = np.fft.rfft(out)
    freq = np.fft.rfftfreq(len(out), 1 / RATE)
    out = np.fft.irfft(spectrum / (1 + (freq / bright) ** 2), len(out))
    return out / np.max(np.abs(out))


def boom(rng, seconds, top, bottom, fall, decay, drive=2.0):
    """The low blow. Driven a little, so that small loudspeakers have its overtones."""
    t = times(seconds)
    pitch = bottom + (top - bottom) * np.exp(-t / fall)
    pitch = pitch * (1 + 0.03 * np.interp(t, np.linspace(0, seconds, 12), rng.standard_normal(12)))
    tone = np.sin(2 * np.pi * np.cumsum(pitch) / RATE)
    level = envelope(t, 0.006, decay)
    return np.tanh(drive * tone * level) / np.tanh(drive)


def add(out, sound, at, level=1.0):
    start = int(at * RATE)
    if start >= len(out):
        return
    end = min(len(out), start + len(sound))
    out[start:end] += sound[:end - start] * level


def plate(rng, low, high, ring):
    """One struck piece of hull: a few tones that do not fit together, and a short scrape."""
    seconds = min(1.6, ring * 5)
    t = times(seconds)
    base = np.exp(rng.uniform(np.log(low), np.log(high)))
    out = np.zeros(len(t))
    for ratio in (1.0, 1.51, 2.09, 2.76, 3.63, 4.9, 6.1):
        f = base * ratio * rng.uniform(0.96, 1.04)
        if f > 9000:
            continue
        out += np.sin(2 * np.pi * f * t + rng.uniform(0, 6.28)) * np.exp(-t * (1 + 0.35 * ratio) / ring) * rng.uniform(0.3, 1) / ratio ** 0.6
    # It tumbles: its loudness turns with it.
    out *= 1 + 0.5 * np.sin(2 * np.pi * rng.uniform(4, 13) * t + rng.uniform(0, 6.28))
    strike = rng.standard_normal(len(t)) * np.exp(-t / 0.006) * 0.8
    out = (out + strike) * np.minimum(1, t / 0.0008)
    return out / np.max(np.abs(out))


def pieces(rng, seconds, count, first, spread, low, high, ring):
    """Plates: many right after the blast, then fewer."""
    out = np.zeros(int(seconds * RATE))
    for _ in range(count):
        at = first + rng.exponential(spread)
        if at < seconds - 0.2:
            add(out, plate(rng, low, high, ring * rng.uniform(0.5, 1.6)), at, rng.uniform(0.15, 1) * np.exp(-at / (spread * 2.5)))
    return out


def crackle(rng, seconds, per_second, decay, low, high):
    """Small bursts of fire, or rock breaking when low."""
    out = np.zeros(int(seconds * RATE))
    t = 0.03
    while t < seconds - 0.1:
        t += rng.exponential(1 / per_second) * (1 + t / decay)
        length = rng.uniform(0.004, 0.02) * (2500 / low) ** 0.5
        k = times(length * 5)
        f = np.exp(rng.uniform(np.log(low), np.log(high)))
        grain = rng.standard_normal(len(k)) * np.exp(-k / length)
        spectrum = np.fft.rfft(grain)
        freq = np.fft.rfftfreq(len(grain), 1 / RATE)
        grain = np.fft.irfft(spectrum * np.exp(-(np.log((freq + 1) / f) / 0.7) ** 2), len(grain))
        add(out, grain / (np.max(np.abs(grain)) + 1e-9), t, rng.uniform(0.1, 1) ** 2 * np.exp(-t / decay))
    return out


def darkening(start, end, speed):
    return lambda t: end + (start - end) * np.exp(-t / speed)


# What a size is made of. seconds: as long as the picture (the last part of it is nearly silent).
SIZES = {
    "pop":  dict(loud=-12.0, seconds=1.5,  variants=4, body=(6500, 500, 0.12), decay=0.20, boom=(170, 70, 0.05, 0.13), metal=(5, .03, .16, 700, 2600, .05), crackle=(30, .3), rumble=0.05),
    "ship": dict(loud=-11.0, seconds=4.25, variants=4, body=(7000, 260, 0.28), decay=0.62, boom=(150, 52, 0.09, 0.32), metal=(22, .06, .55, 260, 1900, .16), crackle=(38, 1.0), rumble=0.16),
    "big":  dict(loud=-10.5, seconds=5.25, variants=3, body=(6000, 190, 0.42), decay=0.95, boom=(125, 44, 0.14, 0.55), metal=(30, .10, .85, 130, 1100, .28), crackle=(34, 1.4), rumble=0.22),
    "rock": dict(loud=-11.0, seconds=4.25, variants=3, body=(3200, 170, 0.30), decay=0.70, boom=(110, 46, 0.12, 0.42), metal=None, crackle=None, rubble=(46, 1.0), rumble=0.20),
    "base": dict(loud=-9.5, seconds=7.65, variants=3, body=(6500, 130, 0.65), decay=1.60, boom=(110, 38, 0.24, 0.95), metal=(46, .20, 1.4, 70, 800, .45), crackle=(40, 2.2), rumble=0.34),
}

# How the layers weigh. mix is what the game has: the long low boom of film under the bright crack of sharp.
# film: deep, long, the boom leads. sharp: the crack and the torn metal lead, over sooner.
CHARACTERS = {
    "mix":   dict(crack=2.00, body=0.25, boom=0.55, metal=0.36, crackle=0.22, rumble=0.65, decay=1.08, dark=1.35, drive=1.0),
    "film":  dict(crack=0.70, body=0.27, boom=0.55, metal=0.20, crackle=0.13, rumble=0.7, decay=1.15, dark=0.80, drive=1.0),
    "sharp": dict(crack=1.10, body=0.25, boom=0.36, metal=0.36, crackle=0.22, rumble=0.35, decay=0.72, dark=1.35, drive=1.0),
}


def blast(size, character, variant):
    s, c = SIZES[size], CHARACTERS[character]
    rng = np.random.default_rng(zlib.crc32(f"{size}-{variant}".encode()))
    seconds = s["seconds"]
    t = times(seconds)
    start, end, speed = s["body"]
    start, end = start * c["dark"] * rng.uniform(.85, 1.15), end * rng.uniform(.9, 1.2)
    decay = s["decay"] * c["decay"] * rng.uniform(.88, 1.12)
    out = np.zeros(len(t))
    # Large things do not go off in one instant: the front of the body rises over some milliseconds and comes again.
    body = shaped_noise(rng, seconds, darkening(start, end, speed))
    level = envelope(t, 0.004, decay, 0.02)
    if size in ("big", "base"):
        for _ in range(2 if size == "big" else 4):
            at = rng.uniform(0.09, 0.32) * (1 if size == "big" else 2)
            level += rng.uniform(.35, .7) * np.where(t > at, envelope(np.maximum(0, t - at), 0.012, decay * .6), 0)
            add(out, crack(rng, bright=5000), at, 0.35 * c["crack"])
            add(out, boom(rng, 1.2, s["boom"][0] * .9, s["boom"][1], .08, .25), at, 0.35 * c["boom"])
    out += body * level * slow_random(rng, seconds, 17, .22) * slow_random(rng, seconds, 5, .15) * c["body"]
    add(out, crack(rng, bright=6500 if character == "film" else 11000), 0, c["crack"])
    top, bottom, fall, low_decay = s["boom"]
    out += boom(rng, seconds, top * rng.uniform(.9, 1.1), bottom * rng.uniform(.95, 1.08), fall, low_decay * c["decay"]) * c["boom"]
    if s["metal"]:
        count, first, spread, low, high, ring = s["metal"]
        out += pieces(rng, seconds, count, first, spread, low, high, ring) * c["metal"]
    if s["crackle"]:
        out += crackle(rng, seconds, *s["crackle"], 1200, 6500) * c["crackle"]
    if s.get("rubble"):
        out += crackle(rng, seconds, *s["rubble"], 180, 1500) * {"film": 0.42, "mix": 0.5, "sharp": 0.6}[character]
    # The tail: low, uneven, and gone with the picture.
    out += shaped_noise(rng, seconds, lambda _: 110, tilt=.2) * slow_random(rng, seconds, 7, .4) * s["rumble"] * c["rumble"] \
        * np.minimum(1, t / .15) * np.exp(-t / (seconds * .33))
    out = np.tanh(c["drive"] * out) / c["drive"]
    # Nothing below 28 Hz: it moves loudspeakers and is not heard.
    out = through(out, lambda f: 1 / (1 + (28 / np.maximum(f, .1)) ** 6))
    fade = np.clip((seconds - t) / (seconds * .35), 0, 1)
    out *= fade * fade * (3 - 2 * fade)
    out[:24] *= np.linspace(0, 1, 24)
    # As loud as the original's sound for this size, so that the game's own balance stays. Peaks bend instead of breaking.
    out *= 10 ** ((s["loud"] - loudest(out)) / 20)
    return np.where(np.abs(out) < .6, out, np.sign(out) * (.6 + .26 * np.tanh((np.abs(out) - .6) / .26)))


def through(sound, gain):
    """A filter, given as gain over frequency."""
    padded = np.concatenate([sound, np.zeros(RATE)])
    return np.fft.irfft(np.fft.rfft(padded) * gain(np.fft.rfftfreq(len(padded), 1 / RATE)), len(padded))[:len(sound)]


def loudest(sound):
    """The loudest 0.4 s in dB, heard as in ITU-R BS.1770: little weight below 60 Hz, more above 1.5 kHz."""
    heard = through(sound, lambda f: (1 + .58 * f ** 2 / (f ** 2 + 1500 ** 2)) / (1 + (38 / np.maximum(f, .1)) ** 2))
    power = np.cumsum(np.concatenate([[0], heard ** 2]))
    span = min(int(.4 * RATE), len(sound))
    return 10 * np.log10(np.max(power[span:] - power[:-span]) / span + 1e-12)


def save(path, sound):
    data = (np.clip(sound, -1, 1) * 32767).astype("<i2")
    with wave.open(str(path), "wb") as f:
        f.setnchannels(1); f.setsampwidth(2); f.setframerate(RATE); f.writeframes(data.tobytes())


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    for character in sys.argv[2:] or ["mix"]:
        folder = Path(sys.argv[1]) / character
        folder.mkdir(parents=True, exist_ok=True)
        for size, s in SIZES.items():
            for v in range(1, s["variants"] + 1):
                save(folder / f"{size}{v}.wav", blast(size, character, v))
