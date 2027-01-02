"""Writes responses.csv, the reference that Luna's filter math is compared with.

Development only, Luna never runs it. Needs Python 3 with NumPy and SciPy:
    python generate.py

Nothing here uses the cookbook's digital coefficients. Each filter starts as an analog prototype with its
centre at 1 rad/s. Its level is taken on the imaginary axis at tan(w/2) / tan(w0/2), which is what the
bilinear transform does to a frequency. SciPy transforms the same prototype by itself (signal.bilinear,
signal.freqz), and the script stops if the two disagree.
"""
import csv
import itertools
import math
import pathlib

import numpy as np
from scipy import signal


def prototype(kind, gain, q):
    a = 10 ** (gain / 40)
    r = math.sqrt(a)
    return {
        "Peak": ([1, a / q, 1], [1, 1 / (a * q), 1]),
        "LowShelf": ([a, a * r / q, a * a], [a, r / q, 1]),
        "HighShelf": ([a * a, a * r / q, a], [1, r / q, a]),
        "LowPass": ([1], [1, 1 / q, 1]),
        "HighPass": ([1, 0, 0], [1, 1 / q, 1]),
        "BandPass": ([1 / q, 0], [1, 1 / q, 1]),
        "Notch": ([1, 0, 1], [1, 1 / q, 1]),
    }[kind]


def level(band, rate, hz):
    kind, centre, gain, q = band
    b, a = prototype(kind, gain, q)
    warp = math.tan(math.pi * centre / rate)
    s = 1j * np.tan(np.pi * hz / rate) / warp
    exact = 20 * np.log10(np.abs(np.polyval(b, s) / np.polyval(a, s)))
    digital = signal.bilinear(b, a, fs=1 / (2 * warp))
    _, h = signal.freqz(*digital, worN=hz, fs=rate)
    worst = np.max(np.abs(20 * np.log10(np.abs(h)) - exact))
    if worst > 1e-4:
        raise SystemExit(f"SciPy disagrees by {worst} dB: {band} at {rate}")
    return exact, worst


def cases():
    rates = [8000, 44100, 48000, 96000, 192000, 384000]
    for rate, centre, q, gain in itertools.product(rates, [20, 1000, 20000], [0.1, 0.70703125, 10], [-18, 12]):
        if centre < rate / 2 - 1:
            yield rate, 0, [("Peak", centre, gain, q)]
    for rate, centre, q, gain in itertools.product([44100, 48000, 96000], [20, 105, 10000, 20000], [0.1, 0.70703125, 1, 1.41], [-18, 12]):
        for kind in ("LowShelf", "HighShelf"):
            yield rate, 0, [(kind, centre, gain, q)]
    for rate, kind, q in itertools.product([44100, 96000], ["LowPass", "HighPass", "BandPass", "Notch"], [0.5, 4]):
        yield rate, 0, [(kind, 1000, 0, q)]
    yield 48000, 0, [("Peak", 1000, 0, 1)]
    yield 48000, -6.5, [("Peak", 1000, 6, 1), ("Peak", 1000, 6, 1), ("Peak", 1000, -3, 4)]
    yield 48000, 0, [("Peak", 21000, 12, 100), ("Peak", 1, 12, 0.01)]
    random = np.random.default_rng(20270102)
    for _ in range(40):
        rate = int(random.choice([44100, 48000, 96000]))
        bands = []
        for _ in range(int(random.choice([5, 10, 20]))):
            kind = str(random.choice(["Peak", "Peak", "LowShelf", "HighShelf"]))
            bands.append((kind, int(20 * 1000 ** random.random()), round(float(random.uniform(-18, 12)) * 256) / 256,
                          round(float(random.uniform(0.1, 1 if kind != "Peak" else 10)) * 256) / 256))
        yield rate, round(float(random.uniform(-96, 0)) * 256) / 256, bands


def main():
    worst = 0
    path = pathlib.Path(__file__).with_name("responses.csv")
    with path.open("w", newline="\n", encoding="ascii") as file:
        out = csv.writer(file, lineterminator="\n")
        for rate, preamp, bands in cases():
            # Both ends, and a little beside every centre: on a notch there is nothing to compare.
            hz = np.unique(np.round(np.concatenate([np.geomspace(5, rate / 2 * 0.999, 15),
                                                    [b[1] * 1.0009 for b in bands if b[1] * 1.0009 < rate / 2]]), 4))
            total = np.full(len(hz), float(preamp))
            for band in bands:
                db, off = level(band, rate, hz)
                total += db
                worst = max(worst, off)
            out.writerow([rate, preamp, " ".join(":".join(map(str, b)) for b in bands),
                          " ".join(f"{f:g}" if f == float(f"{f:g}") else repr(float(f)) for f in hz),
                          " ".join(f"{db:.12g}" for db in total)])
    print(f"{path.name} written. SciPy and the analog prototypes agree within {worst:.1e} dB per filter.")


main()
