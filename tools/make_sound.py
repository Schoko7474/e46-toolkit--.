"""Erzeugt den Start-Sound für das Intro, einen Blitzeinschlag mit ausrollendem Donner:

  src/TrackCore.App/Assets/start.wav   44,1 kHz, 16 Bit, Stereo

Aufruf:  pip install numpy  und dann  python tools/make_sound.py

Der Knall liegt KNALL Sekunden nach dem Anfang der Datei. Das Intro startet sie mit dem ersten Bild und schlägt 0,05 s
später ein (IntroScene.Strike), denn so lange braucht Windows etwa bis zum Lautsprecher. Der leise Vorlauf weckt
Soundkarten, die im Leerlauf abschalten und sonst den Knall verschlucken würden.
"""
import os
import wave

import numpy as np

RATE = 44100
KNALL = 0.35
LENGTH = 3.1

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TARGET = os.path.join(ROOT, "src", "TrackCore.App", "Assets", "start.wav")

rng = np.random.default_rng(46)
count = int(RATE * LENGTH)
t = np.arange(count) / RATE - KNALL  # 0 = Einschlag


def band(low, high, order=2):
    """Rauschen zwischen zwei Grenzfrequenzen, Spitzenwert etwa 1."""
    f = np.fft.rfftfreq(count, 1 / RATE)
    f[0] = 1e-6
    shape = 1 / np.sqrt((1 + (f / high) ** (2 * order)) * (1 + (low / f) ** (2 * order)))
    noise = np.fft.irfft(np.fft.rfft(rng.standard_normal(count)) * shape, count)
    return noise / (3 * noise.std())


def decay(start, tau, attack=0.0005):
    """Hüllkurve: setzt bei start ein und klingt mit der Zeitkonstante tau aus."""
    x = np.clip(t - start, 0, None)
    return np.where(t < start, 0, (1 - np.exp(-x / attack)) * np.exp(-x / tau))


def crackle(density, tau):
    """Unregelmäßige Funken: einzelne Entladungen (je Sekunde density), jede klingt mit tau aus."""
    sparks = (rng.random(count) < density / RATE) * rng.uniform(0.3, 1, count)
    fade = np.exp(-np.arange(int(tau * 8 * RATE)) / (tau * RATE))
    return np.clip(np.convolve(sparks, fade)[:count], 0, 1)


def channel():
    # Vorlauf: Es knistert, während der Blitz nach unten schießt.
    charge = 0.7 * band(2500, 9000) * (0.002 + crackle(140, 0.0012) * np.clip((t + 0.2) / 0.2, 0, 1) ** 2) * (t < 0)

    # Einschlag: Peitschenknall, dann reißt die Luft auf.
    whip = 3.2 * band(500, 15000) * decay(0, 0.012)
    tear = 3.0 * band(700, 8000) * decay(0, 0.13) * (0.3 + 0.7 * crackle(260, 0.003))

    # Strom: Der Ton fällt in einer Fünftelsekunde von schrill auf Netzbrummen und britzelt nach.
    pitch = 95 + 1500 * np.exp(-np.clip(t, 0, None) / 0.045)
    phase = 2 * np.pi * np.cumsum(pitch * (1 + 0.06 * band(5, 60))) / RATE
    buzz = np.tanh(2.5 * (np.sin(phase) + 0.6 * np.sin(2.01 * phase) + 0.4 * np.sin(5.03 * phase)))
    zap = 0.55 * buzz * decay(0, 0.11) + 0.35 * buzz * decay(0.10, 0.24, 0.03) * crackle(55, 0.012)

    # Druckwelle und Körper. Der Bereich um 200 bis 900 Hz trägt den Donner auch auf Laptop-Lautsprechern.
    drop = np.sin(2 * np.pi * np.cumsum(36 + 95 * np.exp(-np.clip(t, 0, None) / 0.09)) / RATE)
    boom = 0.55 * drop * decay(0.004, 0.26, 0.004)
    body = 2.6 * band(220, 1100) * decay(0.002, 0.19, 0.002)

    # Donner: rollt in Wellen aus, jede dumpfer als die vorige.
    roll = np.zeros(count)
    for start, tau, high, level in ((0.05, 0.45, 700, 1.0), (0.34, 0.40, 520, 0.8), (0.72, 0.50, 380, 0.65), (1.25, 0.55, 260, 0.5)):
        roll += level * band(70, high) * decay(start + rng.uniform(-0.02, 0.02), tau, 0.05)
    return charge + whip + tear + zap + boom + body + 0.9 * roll


def room(dry):
    """Nachhall einer großen Halle."""
    n = int(1.4 * RATE)
    echo = rng.standard_normal(n) * np.exp(-np.arange(n) / (0.28 * RATE))
    size = count + n
    wet = np.fft.irfft(np.fft.rfft(dry, size) * np.fft.rfft(echo, size), size)[:count]
    return dry + 0.30 * wet * dry.std() / wet.std()


center = channel()
sound = np.stack([room(0.8 * center + 0.35 * channel()) for _ in range(2)])
sound = np.tanh(1.35 * sound / np.abs(sound).max() * 1.6)  # weiche Begrenzung: laut, ohne zu klirren
sound *= np.clip((LENGTH - KNALL - t) / 0.7, 0, 1) ** 1.5
sound *= 0.92 / np.abs(sound).max()

with wave.open(TARGET, "wb") as file:
    file.setnchannels(2)
    file.setsampwidth(2)
    file.setframerate(RATE)
    file.writeframes((sound.T * 32767).round().astype("<i2").tobytes())
print(f"{TARGET}: {os.path.getsize(TARGET) / 1024:.0f} kB")
