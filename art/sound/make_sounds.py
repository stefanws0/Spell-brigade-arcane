"""Gamble slot-machine sounds, synthesised from scratch (no samples, so no licence questions).
python3 make_sounds.py  ->  *.wav (44.1 kHz, 16-bit mono) next to this file."""
import numpy as np, wave, os

SR = 44100
rng = np.random.default_rng(7)
OUT = os.path.dirname(os.path.abspath(__file__))


def t(sec):
    return np.arange(int(SR * sec)) / SR


def env(n, attack, decay):
    x = np.arange(n) / SR
    a = np.clip(x / max(attack, 1e-4), 0, 1)
    return a * np.exp(-np.maximum(x - attack, 0) / decay)


def lowpass(x, hz):
    a = np.exp(-2 * np.pi * hz / SR)
    y = np.empty_like(x)
    acc = 0.0
    for i, v in enumerate(x):
        acc = (1 - a) * v + a * acc
        y[i] = acc
    return y


def highpass(x, hz):
    return x - lowpass(x, hz)


def bandpass(x, lo, hi):
    return lowpass(highpass(x, lo), hi)


def tone(freq, sec, decay, harmonics=((1, 1.0), (2, 0.35), (3, 0.12)), attack=0.002, detune=0.0):
    x = t(sec)
    f = np.broadcast_to(freq, x.shape) if np.ndim(freq) else np.full_like(x, freq)
    phase = 2 * np.pi * np.cumsum(f) / SR
    y = sum(a * np.sin(h * phase + (detune * h)) for h, a in harmonics)
    y = y * env(len(x), attack, decay)
    tail = min(len(y), int(0.03 * SR))  # never stop mid-wave (an audible click)
    y[-tail:] *= np.linspace(1, 0, tail)
    return y


def place(buf, clip, at, gain=1.0):
    i = int(at * SR)
    n = min(len(clip), len(buf) - i)
    if n > 0:
        buf[i:i + n] += clip[:n] * gain
    return buf


def room(x, amount=0.18):
    # small, bright room: a few early reflections and a short diffuse tail
    y = x.copy()
    for ms, g in ((23, 0.5), (37, 0.4), (53, 0.3), (79, 0.22), (113, 0.15), (157, 0.1)):
        d = int(SR * ms / 1000)
        y[d:] += x[:-d] * g * amount * 2
    return y


def save(name, x, rms_db=-16.0):
    """Levels by loudness (RMS over the audible part), not by peak, so the mix order holds:
    jackpot > win > up > lever/stop > down > dud > tick. A soft limiter keeps peaks under -1 dBFS."""
    loud = x[np.abs(x) > np.max(np.abs(x)) * 0.05]
    rms = np.sqrt(np.mean(loud ** 2)) + 1e-9
    x = x * (10 ** (rms_db / 20) / rms)
    x = np.tanh(x / 0.89) * 0.89
    fade = min(len(x), int(0.01 * SR))
    x[-fade:] *= np.linspace(1, 0, fade)
    with wave.open(os.path.join(OUT, name), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes((x * 32767).astype("<i2").tobytes())
    print(name, f"{len(x) / SR:.2f}s")


def click(bright=3200, length=0.012, ping=None):
    n = int(SR * length)
    c = bandpass(rng.standard_normal(n), bright * 0.5, bright * 1.6) * env(n, 0.0005, length / 4)
    if ping:
        c = c + 0.5 * tone(ping, length * 3, length * 0.9, ((1, 1), (2.76, 0.4)))[:n] if len(c) else c
    return c


def thunk(freq=78, sec=0.22):
    x = t(sec)
    f = freq * (1 + 0.6 * np.exp(-x / 0.02))  # pitch drops as the body settles
    body = tone(f, sec, 0.07, ((1, 1), (2, 0.25)), attack=0.001)
    knock = lowpass(rng.standard_normal(len(x)), 900) * env(len(x), 0.0005, 0.012) * 0.9
    return body + knock


def knock(freq=1700, sec=0.06, q=0.5):
    """the bright part of an impact (1-3 kHz) that small speakers can play; the thunks alone are mostly sub-bass"""
    n = int(SR * sec)
    noise = bandpass(rng.standard_normal(n), freq * (1 - q), freq * (1 + q)) * env(n, 0.0004, sec / 5)
    body = tone(freq, sec, sec / 4, ((1, 1), (1.47, 0.5), (2.09, 0.3)), attack=0.0005)
    return noise * 1.4 + body * 0.6


# 1) lever pull: ratchet clicks speeding up, a heavy clunk at the bottom, a spring twang on the way back
pull = np.zeros(int(SR * 0.75))
for i, at in enumerate((0.0, 0.045, 0.082, 0.112, 0.136, 0.155)):
    place(pull, click(3600 - i * 150, 0.014, ping=2300 + i * 60), at, 0.55)
place(pull, thunk(70, 0.3), 0.17, 0.5)
place(pull, click(1800, 0.02), 0.17, 0.6)
place(pull, knock(1500, 0.08), 0.17, 0.9)
place(pull, knock(2400, 0.05), 0.185, 0.5)
x = t(0.35)
twang = tone(330 * (1 - 0.35 * x / 0.35) * (1 + 0.012 * np.sin(2 * np.pi * 28 * x)), 0.35, 0.11, ((1, 1), (2, 0.5), (3, 0.25)))
place(pull, lowpass(twang, 2500), 0.33, 0.22)
save("gamble_lever.wav", room(pull, 0.12), -15.5)

# 2) reel tick: short crisp detent click (played at each new face, louder/brighter near the end)
tick = np.zeros(int(SR * 0.06))
place(tick, click(4200, 0.008, ping=2600), 0, 1.0)
place(tick, tone(1450, 0.04, 0.008, ((1, 1), (2.4, 0.3))), 0, 0.35)
save("gamble_tick.wav", tick, -21)

# 3) reel stop: a solid latch: thunk + metal catch
stop = np.zeros(int(SR * 0.35))
place(stop, thunk(92, 0.28), 0, 0.5)
place(stop, click(2600, 0.02, ping=1180), 0.004, 0.7)
place(stop, tone(1180, 0.2, 0.05, ((1, 1), (2.76, 0.45), (5.4, 0.2))), 0.006, 0.25)
place(stop, knock(1900, 0.07, 0.4), 0.002, 1.0)
save("gamble_stop.wav", room(stop, 0.1), -16.5)

# 4) up: bright rising bell arpeggio with a sparkle on top
def bell(f, sec=0.9, decay=0.28):
    return tone(f, sec, decay, ((1, 1), (2, 0.42), (3, 0.18), (4.2, 0.08)), attack=0.003)

up = np.zeros(int(SR * 1.0))
for i, f in enumerate((783.99, 987.77, 1174.66, 1567.98)):  # G5 B5 D6 G6
    place(up, bell(f), i * 0.055, 0.6 + 0.1 * i)
sp = highpass(rng.standard_normal(int(SR * 0.5)), 6000) * env(int(SR * 0.5), 0.05, 0.12) * 0.12
place(up, sp, 0.12)
save("gamble_win.wav", room(up, 0.22), -13.5)  # the summary after a winning pull

# 4b) up (per reel, short so three landings 0.7 s apart don't smear): two bright bell notes rising
up_s = np.zeros(int(SR * 0.4))
place(up_s, bell(1174.66, 0.38, 0.1), 0, 0.7)
place(up_s, bell(1567.98, 0.33, 0.1), 0.06, 0.9)
save("gamble_up.wav", room(up_s, 0.15), -15)

# 5) down: two-step falling "wah" (soft and a little comic, not harsh)
def wah(f0, f1, sec):
    x = t(sec)
    f = np.geomspace(f0, f1, len(x)) * (1 + 0.025 * np.sin(2 * np.pi * 6 * x))
    y = tone(f, sec, sec * 0.7, ((1, 1), (2, 0.5), (3, 0.33), (4, 0.2), (5, 0.12)), attack=0.01)
    return lowpass(y, 2600)

down = np.zeros(int(SR * 0.8))
place(down, wah(392, 370, 0.22), 0, 0.8)
place(down, wah(330, 247, 0.55), 0.2, 0.9)
save("gamble_lose.wav", room(down, 0.15), -16.5)  # the summary after a losing pull

# 5b) down (per reel, short): one soft falling blip
down_s = np.zeros(int(SR * 0.38))
place(down_s, wah(440, 311, 0.34), 0, 1.0)
save("gamble_down.wav", room(down_s, 0.1), -17)

# 6) dud: a deflating buzz
x = t(0.7)
f = 150 * np.exp(-x * 1.3) + 55
saw = 2 * ((np.cumsum(f) / SR) % 1.0) - 1
x = t(0.4)
f = 150 * np.exp(-x * 2.4) + 55
saw = 2 * ((np.cumsum(f) / SR) % 1.0) - 1
dud = lowpass(saw, 2600) * env(len(x), 0.008, 0.16) * (0.75 + 0.25 * np.sin(2 * np.pi * 18 * x))
dud = dud + 0.8 * bandpass(saw, 1000, 2400) * env(len(x), 0.008, 0.12)  # a kazoo-ish rasp that small speakers keep
place(dud, knock(1300, 0.05), 0, 0.9)
save("gamble_dud.wav", room(dud, 0.1), -18.5)

# 7) jackpot: fast fanfare arpeggio into a held major chord, with a coin shower
jp = np.zeros(int(SR * 2.0))
notes = (523.25, 659.25, 783.99, 1046.5, 1318.5, 1567.98, 2093.0)  # C5 E5 G5 C6 E6 G6 C7
for i, f in enumerate(notes):
    place(jp, bell(f, 1.2, 0.35), i * 0.06, 0.55)
for f in (523.25, 659.25, 783.99, 1046.5):
    place(jp, tone(f, 1.5, 0.6, ((1, 1), (2, 0.3), (3, 0.1)), attack=0.03), 0.42, 0.3)
for k in range(38):
    at = 0.35 + rng.uniform(0, 1.25) ** 1.3
    fc = rng.uniform(3200, 6200)
    coin = tone(fc, 0.12, 0.03, ((1, 1), (1.53, 0.6), (2.41, 0.35)), attack=0.0005)
    place(jp, coin, at, rng.uniform(0.08, 0.2))
save("gamble_jackpot.wav", room(jp, 0.25), -12)
