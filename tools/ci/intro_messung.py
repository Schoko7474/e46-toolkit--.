# Einmalige Messung: Bildschirm und Tonausgabe gemeinsam aufzeichnen, während TrackCore startet.
import ctypes, subprocess, sys, threading, time, wave
import mss, numpy as np, pyaudiowpatch as pa

exe, wav, name, erwartet = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4]
DAUER = 9.0
clock = time.perf_counter
p = pa.PyAudio()
if name.startswith("geraete"):
    for i in range(p.get_device_count()):
        d = p.get_device_info_by_index(i)
        print(i, d["name"], "API", d["hostApi"], "ein", d["maxInputChannels"], "aus", d["maxOutputChannels"], d["defaultSampleRate"])

out = p.get_default_wasapi_device(d_out=True)
loop = p.get_default_wasapi_loopback()
rate, channels = int(loop["defaultSampleRate"]), loop["maxInputChannels"]
chunks = []

def record(data, frames, info, status):
    chunks.append((clock(), data))
    return None, pa.paContinue

def silence(data, frames, info, status):
    return bytes(frames * out["maxOutputChannels"] * 2), pa.paContinue

# Stille mitlaufen lassen: Ohne Ausgabe liefert die Aufnahme des Lautsprechersignals keine Daten.
play = p.open(format=pa.paInt16, channels=out["maxOutputChannels"], rate=int(out["defaultSampleRate"]), output=True,
              output_device_index=out["index"], stream_callback=silence)
rec = p.open(format=pa.paInt16, channels=channels, rate=rate, input=True, input_device_index=loop["index"],
             frames_per_buffer=rate // 100, stream_callback=record)
time.sleep(1.0)

user32 = ctypes.windll.user32
def titles(pid):
    found = []
    @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
    def each(hwnd, _):
        owner = ctypes.c_ulong()
        user32.GetWindowThreadProcessId(ctypes.c_void_p(hwnd), ctypes.byref(owner))
        if owner.value == pid and user32.IsWindowVisible(ctypes.c_void_p(hwnd)):
            text = ctypes.create_unicode_buffer(200)
            user32.GetWindowTextW(ctypes.c_void_p(hwnd), text, 200)
            found.append(text.value)
        return True
    user32.EnumWindows(each, None)
    return found

rows = []
main = intro = None
start = clock()
process = subprocess.Popen([exe])
with mss.mss() as screen:
    m = screen.monitors[1]
    area = {"left": m["left"] + m["width"] // 2 - 240, "top": m["top"] + m["height"] // 2 - 160, "width": 480, "height": 320}
    while clock() - start < DAUER:
        t = clock() - start
        shot = screen.grab(area)
        light = float(np.frombuffer(shot.raw, np.uint8).reshape(320, 480, 4)[::8, ::8, :3].mean())
        rows.append((t, light))
        if main is None:
            names = titles(process.pid)
            if intro is None and "TrackCore" in names:
                intro = t
            if any(n.startswith("TrackCore – Diagnose") for n in names):
                main = t
rec.stop_stream(); play.stop_stream()
process.terminate(); process.wait()

times = np.array([r[0] for r in rows]); light = np.array([r[1] for r in rows])
gaps = np.diff(times) * 1000
print(f"[{name}] Bildschirm {m['width']}x{m['height']}, {len(rows)} Aufnahmen, Abstand im Mittel {gaps.mean():.0f} ms, höchstens {gaps.max():.0f} ms")
dark = next((i for i in range(len(rows)) if intro is not None and times[i] >= intro and light[i] < 40), 0)
end = len(rows) if main is None else int(np.searchsorted(times, main))
flash = dark + int(np.argmax(light[dark:end]))
half = next(i for i in range(dark, end) if light[i] > light[flash] / 2)
print(f"[{name}] Intro-Fenster {intro}, dunkel ab {times[dark]:.2f} s, Blitz ab {times[half]:.3f} s (hellster Wert {light[flash]:.0f} bei {times[flash]:.3f} s), Hauptfenster {main}")
print(f"[{name}] Helligkeit um den Blitz:", " ".join(f"{times[i] - times[half]:+.3f}:{light[i]:.0f}" for i in range(max(0, half - 6), min(len(rows), half + 30))))

# Wann ist das Intro weg? Ab dem Moment, ab dem sich in der Bildmitte nichts mehr ändert.
ready = times[next(i for i in range(len(rows) - 1, 0, -1) if abs(light[i - 1] - light[-1]) > 0.6)]
print(f"[{name}] ab Fenster {intro and ready - intro:.2f} s, ab Blitz {ready - times[half]:.2f} s bis das Hauptfenster frei steht (bei {ready:.2f} s nach dem Start)")

# Tonspur: Pakete lückenlos aneinander; der Anfang ergibt sich aus der mittleren Ankunftszeit aller Pakete
sound = np.concatenate([np.frombuffer(d, np.int16).reshape(-1, channels) for _, d in chunks]).astype(np.float32).mean(axis=1) / 32768
ends = np.cumsum([len(d) // (2 * channels) for _, d in chunks]) / rate
begin = np.array([at - start for at, _ in chunks]) - ends
print(f"[{name}] Zeitbasis Ton: Streuung {1000 * begin.std():.1f} ms, Drift {1000 * (np.median(begin[-100:]) - np.median(begin[:100])):+.1f} ms, frühestes Paket {1000 * (begin.min() - np.median(begin)):+.1f} ms")
offset = float(np.median(begin))
peak = float(np.abs(sound).max())
print(f"[{name}] Ton: {len(chunks)} Pakete, {rate} Hz, Spitze {peak:.3f}")
if erwartet == "stumm":
    assert peak < 0.003, "Es war etwas zu hören, obwohl der Start-Sound aus ist"
    print(f"[{name}] ok: still")
    sys.exit()
assert peak > 0.05, "Es war nichts zu hören"
strike = offset + int(np.argmax(np.abs(sound) > 0.4 * peak)) / rate

with wave.open(wav) as w:
    x = np.frombuffer(w.readframes(w.getnframes()), np.int16).reshape(-1, 2).astype(np.float32).mean(axis=1) / 32768
    source_rate = w.getframerate()
original = np.interp(np.arange(int(len(x) * rate / source_rate)) * source_rate / rate, np.arange(len(x)), x).astype(np.float32)
n = 1 << (len(sound) + len(original)).bit_length()
corr = np.fft.irfft(np.fft.rfft(sound, n) * np.conj(np.fft.rfft(original, n)), n)[:len(sound)]
at = int(np.argmax(corr))
piece = sound[at:at + len(original)]
match = float(np.dot(piece, original[:len(piece)]) / (np.linalg.norm(piece) * np.linalg.norm(original[:len(piece)]) + 1e-9))
print(f"[{name}] Ton beginnt bei {offset + at / rate:.3f} s, Übereinstimmung mit start.wav {match:.3f}, Knall bei {strike:.3f} s")
print(f"[{name}] ERGEBNIS: Knall {1000 * (strike - times[half]):+.0f} ms gegenüber dem Blitz auf dem Bildschirm; Start bis Blitz {times[half]:.2f} s; Blitz bis Hauptfenster {(main or 0) - times[half]:.2f} s")
assert match > 0.8, "Es war etwas anderes zu hören als start.wav"
