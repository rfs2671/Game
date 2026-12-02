#!/usr/bin/env python3
"""
Resonance - procedural sound design generator (original material, no samples, no voices).

Writes 16-bit PCM WAVs into Assets/Resonance/Resources/Audio, plus Unity .meta import settings for
the long loops and the new clips. Everything is deterministic: each asset gets its own seeded RNG.

    python -I Tools/audio/generate_audio.py              # build everything, then verify
    python -I Tools/audio/generate_audio.py amb_ mus_    # only assets whose names start with these
    python -I Tools/audio/generate_audio.py --check      # verify the files on disk, write nothing
    python -I Tools/audio/generate_audio.py --list       # list the assets

Loops are synthesised circularly so the seam is exact rather than hidden: noise is generated in
the frequency domain over exactly one loop period, LFOs and drones complete whole cycles per loop,
event tails (drips, notes, hits) wrap from the end back to the start, filters are applied as
circular steady-state responses and reverbs are circular convolutions. The last sample therefore
flows straight into the first; the verifier measures the seam to prove it.

Sample rates: SFX, music, stingers and distant one-shots are 44.1 kHz. The four 60 s stereo ambience
beds are 22.05 kHz (BED_SR) to keep the repository audio budget under ~45 MB; set BED_SR = 44100 for
full-band beds (+21 MB).
"""
import argparse
import math
import os
import re
import sys
import time
import uuid
import zlib

import numpy as np
from scipy import signal
from scipy.io import wavfile
from scipy.ndimage import minimum_filter1d, uniform_filter1d

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "Resonance", "Resources", "Audio")

SEED = 20261130
SR = 44100
BED_SR = 22050
BED_SECONDS = 60
BPM = 84
BARS = 16
BEAT_N = SR * 60 // BPM          # 31500 samples per beat at 84 BPM (exact)
BAR_N = 4 * BEAT_N               # 126000
STEP_N = BEAT_N // 4             # 7875 (16th note)
MUS_N = BARS * BAR_N             # 2016000 samples = 45.714 s
TAU = 2.0 * np.pi


# ============================================================================ basic helpers
def db(v):
    return 10.0 ** (v / 20.0)


def todb(v):
    return 20.0 * math.log10(max(float(v), 1e-12))


def rms(x):
    return float(np.sqrt(np.mean(np.square(x))))


def peak(x):
    return float(np.max(np.abs(x)))


def mtof(m):
    return 440.0 * 2.0 ** ((m - 69) / 12.0)


def tt(n, sr):
    return np.arange(n) / sr


def as_st(x):
    return np.stack([x, x], 1) if x.ndim == 1 else x


def pan(x, p):
    """Equal-power pan of a mono signal; p may be a scalar or a per-sample array in [-1, 1]."""
    a = (np.clip(p, -1.0, 1.0) + 1.0) * np.pi / 4.0
    return np.stack([x * np.cos(a), x * np.sin(a)], 1)


def at_rms(x, dbfs, sr=None, weighted=False):
    r = rms(hp(x, 100.0, sr, 2) if weighted else x)
    return x * (db(dbfs) / max(r, 1e-12))


def at_peak(x, dbfs=0.0):
    return x * (db(dbfs) / max(peak(x), 1e-12))


def sat(x, drive=1.5, mix=1.0):
    y = np.tanh(x * drive) / np.tanh(drive)
    return x * (1.0 - mix) + y * mix


def fade(x, sr, fin=0.002, fout=0.03):
    n = x.shape[0]
    e = np.ones(n)
    a, b = min(n, int(fin * sr)), min(n, int(fout * sr))
    if a > 1:
        e[:a] = np.sin(np.linspace(0, np.pi / 2, a)) ** 2
    if b > 1:
        e[-b:] *= np.cos(np.linspace(0, np.pi / 2, b)) ** 2
    return x * (e[:, None] if x.ndim == 2 else e)


def env_pts(n, sr, pts):
    """Piecewise-linear envelope from [(seconds, value), ...]."""
    ts = np.array([p[0] for p in pts]) * sr
    vs = np.array([p[1] for p in pts], float)
    return np.interp(np.arange(n), ts, vs)


def onset(n, sr, ms=1.0):
    return 1.0 - np.exp(-tt(n, sr) / (ms / 1000.0))


def add(buf, sig, start, gain=1.0, wrap=True):
    """Mix sig into buf at sample `start`. With wrap, anything past the end continues at the start."""
    if buf.ndim == 2 and sig.ndim == 1:
        sig = pan(sig, 0.0)
    sig = sig * gain
    n, start = buf.shape[0], int(round(start))
    if wrap:
        start %= n
        pos = 0
        while pos < sig.shape[0]:
            s = (start + pos) % n
            k = min(sig.shape[0] - pos, n - s)
            buf[s:s + k] += sig[pos:pos + k]
            pos += k
    else:
        if start >= n:
            return
        if start < 0:
            sig, start = sig[-start:], 0
        k = min(sig.shape[0], n - start)
        buf[start:start + k] += sig[:k]


def fold(y, n):
    """Wrap a long buffer into one loop period (sum the overlapping periods)."""
    out = np.zeros((n,) + y.shape[1:])
    for i in range(0, y.shape[0], n):
        seg = y[i:i + n]
        out[:seg.shape[0]] += seg
    return out


def fit(x, n):
    """Trim or zero-pad to exactly n samples."""
    if x.shape[0] >= n:
        return x[:n]
    return np.concatenate([x, np.zeros((n - x.shape[0],) + x.shape[1:])], 0)


# ============================================================================ filters
def _sos(kind, f, sr, order):
    nyq = sr * 0.5
    if kind == "bandpass":
        lo, hi = max(f[0], 5.0), min(f[1], nyq * 0.92)
        hi = max(hi, lo * 1.05)
        return signal.butter(order, [lo / nyq, hi / nyq], btype="bandpass", output="sos")
    return signal.butter(order, min(max(f, 5.0), nyq * 0.92) / nyq, btype=kind, output="sos")


def sosf(x, sos):
    return signal.sosfilt(sos, x, axis=0)


def lp(x, f, sr, order=2):
    return sosf(x, _sos("lowpass", f, sr, order))


def hp(x, f, sr, order=2):
    return sosf(x, _sos("highpass", f, sr, order))


def bp(x, lo, hi, sr, order=2):
    return sosf(x, _sos("bandpass", (lo, hi), sr, order))


def _biquad(b, a):
    b = np.asarray(b, float) / a[0]
    a = np.asarray(a, float) / a[0]
    return np.array([[b[0], b[1], b[2], 1.0, a[1], a[2]]])


def peq(x, f0, q, gain_db, sr):
    A = 10 ** (gain_db / 40.0)
    w = TAU * min(f0, sr * 0.45) / sr
    al, c = np.sin(w) / (2 * q), np.cos(w)
    return sosf(x, _biquad([1 + al * A, -2 * c, 1 - al * A], [1 + al / A, -2 * c, 1 - al / A]))


def shelf(x, f0, gain_db, sr, high=True):
    A = 10 ** (gain_db / 40.0)
    w = TAU * min(f0, sr * 0.45) / sr
    c, s = np.cos(w), np.sin(w)
    al = s / 2 * np.sqrt(2.0)
    sa = 2 * np.sqrt(A) * al
    if high:
        b = [A * ((A + 1) + (A - 1) * c + sa), -2 * A * ((A - 1) + (A + 1) * c), A * ((A + 1) + (A - 1) * c - sa)]
        a = [(A + 1) - (A - 1) * c + sa, 2 * ((A - 1) - (A + 1) * c), (A + 1) - (A - 1) * c - sa]
    else:
        b = [A * ((A + 1) - (A - 1) * c + sa), 2 * A * ((A - 1) - (A + 1) * c), A * ((A + 1) - (A - 1) * c - sa)]
        a = [(A + 1) + (A - 1) * c + sa, -2 * ((A - 1) + (A + 1) * c), (A + 1) + (A - 1) * c - sa]
    return sosf(x, _biquad(b, a))


def svf_lp(x, fc, q, sr):
    """Time-varying TPT state-variable lowpass (per sample; used only on short notes)."""
    fc = np.broadcast_to(np.asarray(fc, float), x.shape)
    g = np.tan(np.pi * np.minimum(fc, sr * 0.45) / sr)
    k = 1.0 / q
    y = np.empty_like(x)
    ic1 = ic2 = 0.0
    for i in range(x.shape[0]):
        gi = g[i]
        a1 = 1.0 / (1.0 + gi * (gi + k))
        a2 = gi * a1
        a3 = gi * a2
        v3 = x[i] - ic2
        v1 = a1 * ic1 + a2 * v3
        v2 = ic2 + a2 * ic1 + a3 * v3
        ic1 = 2.0 * v1 - ic1
        ic2 = 2.0 * v2 - ic2
        y[i] = v2
    return y


# ---- frequency-domain (zero-phase, circular) responses for loops
def bandmag(f, lo=None, hi=None, order=2):
    ff = np.maximum(f, 1e-3)
    m = np.ones_like(ff)
    if lo:
        m = m / np.sqrt(1.0 + (lo / ff) ** (2 * order))
    if hi:
        m = m / np.sqrt(1.0 + (ff / hi) ** (2 * order))
    return m


def peakmag(f, f0, q):
    ff = np.maximum(f, 1e-3)
    return 1.0 / np.sqrt(1.0 + (q * (ff / f0 - f0 / ff)) ** 2)


def tilt(f, slope_db_oct, ref=1000.0):
    return (np.maximum(f, 1.0) / ref) ** (slope_db_oct / 6.0206)


def comb_H(f0, g, sr, odd=False, damp_hz=None):
    """Feedback comb as a frequency response (exact circular steady state; fractional delay)."""
    D = sr / (2.0 * f0) if odd else sr / f0
    s = -1.0 if odd else 1.0

    def H(f):
        loop = g * (bandmag(f, None, damp_hz, 1) if damp_hz else 1.0)
        return (1.0 - g) / (1.0 - s * loop * np.exp(-1j * TAU * f * D / sr))
    return H


def fdfilter(x, sr, H):
    """Circular zero-phase filtering with response H(f) (callable)."""
    n = x.shape[0]
    X = np.fft.rfft(x, axis=0)
    h = H(np.fft.rfftfreq(n, 1.0 / sr))
    if x.ndim == 2:
        h = h[:, None]
    return np.fft.irfft(X * h, n, axis=0)


def bank_sweep(x, sr, centers, curve, bw_oct=0.8, width=0.5):
    """Time-varying band-pass: a bank of fixed bands crossfaded by a centre-frequency curve (circular)."""
    n = x.shape[0]
    X = np.fft.rfft(x, axis=0)
    f = np.fft.rfftfreq(n, 1.0 / sr)
    out = np.zeros_like(x)
    wsum = np.zeros(n)
    lc = np.log2(np.maximum(curve, 1.0))
    for c in centers:
        h = bandmag(f, c * 2 ** (-bw_oct / 2), c * 2 ** (bw_oct / 2), 2)
        b = np.fft.irfft(X * (h[:, None] if x.ndim == 2 else h), n, axis=0)
        w = np.exp(-0.5 * ((lc - np.log2(c)) / width) ** 2)
        wsum += w
        out += b * (w[:, None] if x.ndim == 2 else w)
    wsum = np.maximum(wsum, 1e-3)
    return out / (wsum[:, None] if x.ndim == 2 else wsum)


# ============================================================================ generators
def fd_noise(n, sr, rng, shape, ch=1, corr=0.0):
    """Noise that is exactly periodic over n samples, with magnitude spectrum shape(f)."""
    f = np.fft.rfftfreq(n, 1.0 / sr)
    mag = shape(f)
    mag[0] = 0.0

    def one():
        z = rng.standard_normal(f.shape[0]) + 1j * rng.standard_normal(f.shape[0])
        return np.fft.irfft(z * mag, n)
    if ch == 1:
        y = one()
    else:
        common = one()
        y = np.stack([np.sqrt(corr) * common + np.sqrt(1 - corr) * one() for _ in range(ch)], 1)
    return y / (np.std(y) + 1e-12)


def lfo(n, sr, rng, rate, ctrl=64):
    """Smooth random modulation in [-1, 1], periodic over n samples, energy below ~rate Hz."""
    nc = max(32, n // ctrl)
    fc = np.fft.rfftfreq(nc, (n / nc) / sr)
    spec = np.zeros(fc.shape[0], complex)
    m = (fc > 0) & (fc <= rate * 2.5)
    if not m.any():
        m[1] = True
    k = int(m.sum())
    spec[m] = (rng.standard_normal(k) + 1j * rng.standard_normal(k)) * np.exp(-(fc[m] / max(rate, 1e-3)) ** 2)
    y = np.fft.irfft(spec, nc)
    y = np.append(y, y[0])
    out = np.interp(np.arange(n) * (nc / n), np.arange(nc + 1), y)
    out -= out.mean()
    return out / (np.abs(out).max() + 1e-12)


def u01(x):
    return 0.5 + 0.5 * x


def qf(f, n, sr):
    """Snap a frequency so it completes a whole number of cycles in n samples."""
    return max(1, round(f * n / sr)) * sr / n


def psin(f, n, sr, phase=0.0):
    k = max(1, round(f * n / sr))
    return np.sin(TAU * k * np.arange(n) / n + phase)


def additive_fd(n, sr, partials, rng, ch=1):
    """Sum of sinusoids on the loop's bin grid (periodic). partials: [(freq, amp), ...]."""
    nb = n // 2 + 1
    outs = []
    for _ in range(ch):
        spec = np.zeros(nb, complex)
        for f, a in partials:
            k = int(round(f * n / sr))
            if 0 < k < nb - 1:
                spec[k] += a * np.exp(1j * rng.uniform(0, TAU)) * n / 2.0
        outs.append(np.fft.irfft(spec, n))
    return np.stack(outs, 1) if ch > 1 else outs[0]


def saw(freq, n, sr, phase0=0.0, periodic=False):
    """Band-limited (polyBLEP) sawtooth; freq may be per-sample. periodic=True forces whole cycles."""
    f = np.broadcast_to(np.asarray(freq, float), (n,)).astype(float)
    dt = f / sr
    if periodic:
        tot = dt.sum()
        dt = dt * (max(1, round(tot)) / tot)
    ph = (phase0 + np.concatenate([[0.0], np.cumsum(dt[1:])])) % 1.0
    y = 2.0 * ph - 1.0
    m = ph < dt
    x = ph[m] / dt[m]
    y[m] -= x + x - x * x - 1.0
    m = ph > 1.0 - dt
    x = (ph[m] - 1.0) / dt[m]
    y[m] -= x * x + x + x + 1.0
    return y


def chirp_sin(f, sr, phase=0.0):
    return np.sin(phase + TAU * np.cumsum(f) / sr)


def modal_ir(sr, modes, rng, dur=None):
    """Sum of exponentially decaying sinusoids: [(freq, t60, gain), ...]."""
    dur = dur or max(m[1] for m in modes) * 1.05
    n = int(dur * sr)
    t = tt(n, sr)
    ir = np.zeros(n)
    for f, t60, g in modes:
        if 20 < f < sr * 0.45:
            ir += g * np.exp(-6.9078 * t / t60) * np.sin(TAU * f * t + rng.uniform(0, TAU))
    return ir


def beam_modes(f1, rng, t60=(1.2, 0.2), count=6, tilt_=0.8, jit=0.015):
    ratios = [1.0, 2.756, 5.404, 8.933, 13.344, 18.64, 24.9]
    out = []
    for i, r in enumerate(ratios[:count]):
        k = i / max(1, count - 1)
        out.append((f1 * r * (1 + rng.normal(0, jit)), t60[0] * (t60[1] / t60[0]) ** k, (1.0 / (i + 1)) ** tilt_))
    return out


def plate_modes(f1, rng, count=9, t60=(1.4, 0.35), spread=5.5):
    rs = np.sort(1.0 + spread * rng.uniform(0, 1, count) ** 1.4)
    rs[0] = 1.0
    out = []
    for i, r in enumerate(rs):
        k = i / max(1, count - 1)
        out.append((f1 * r, t60[0] * (t60[1] / t60[0]) ** k, rng.uniform(0.4, 1.0) / (1 + 0.3 * i)))
    return out


def stone_modes(rng, lo=150, hi=1100, count=7, t60=(0.16, 0.035)):
    fs = np.sort(np.exp(rng.uniform(np.log(lo), np.log(hi), count)))
    return [(f, t60[0] * (t60[1] / t60[0]) ** (i / max(1, count - 1)), rng.uniform(0.5, 1.0)) for i, f in enumerate(fs)]


# ============================================================================ reverb, dynamics
def make_ir(sr, rng, rt60=2.5, pre=0.02, lf=1.2, hf=0.5, er=10, er_time=0.06, width=1.0, build_ms=15.0,
            dur=None, echoes=(), flutter=None, lp_hz=None, stereo=True, er_level=0.35):
    """Synthetic room: band-split decaying noise tail + early reflections (+ optional discrete echoes)."""
    dur = dur or min(rt60 * 1.25, 9.0)
    n = int(dur * sr)
    t = tt(n, sr)
    ch = 2 if stereo else 1
    tail = np.zeros((n, ch))
    nyq = sr * 0.45
    bands = [(None, 250.0, rt60 * lf), (250.0, 2000.0, rt60), (2000.0, 6000.0, rt60 * (0.5 + 0.5 * hf)), (6000.0, None, rt60 * hf)]
    for c in range(ch):
        nz = rng.standard_normal(n)
        acc = np.zeros(n)
        for lo_, hi_, rt in bands:
            if lo_ is not None and lo_ >= nyq:
                continue
            if hi_ is not None and hi_ >= nyq:
                hi_ = None
            if lo_ is None:
                b = lp(nz, hi_, sr, 4)
            elif hi_ is None:
                b = hp(nz, lo_, sr, 4)
            else:
                b = bp(nz, lo_, hi_, sr, 2)
            acc += b * np.exp(-6.9078 * t / max(rt, 0.05))
        tail[:, c] = acc
    tail *= (1.0 - np.exp(-t / (build_ms / 1000.0)))[:, None]
    if stereo and width != 1.0:
        m = tail.mean(1, keepdims=True)
        s = (tail[:, :1] - tail[:, 1:]) * 0.5
        tail = np.concatenate([m + s * width, m - s * width], 1)
    tail /= np.sqrt(np.sum(tail ** 2) / ch)
    erb = np.zeros((n, ch))
    for _ in range(er):
        d = rng.uniform(0.002, er_time)
        g = rng.uniform(0.3, 0.9) * np.exp(-d / er_time)
        k = int(d * sr)
        if stereo:
            a = (rng.uniform(-0.9, 0.9) + 1) * np.pi / 4
            erb[k, 0] += g * np.cos(a)
            erb[k, 1] += g * np.sin(a)
        else:
            erb[k, 0] += g
    if flutter:
        period, count, decay = flutter
        for i in range(1, count + 1):
            k = int(i * period * sr * (1 + rng.normal(0, 0.01)))
            if k < n:
                erb[k, :] += 0.5 * decay ** i * (1 if i % 2 else -1)
    if np.any(erb):
        erb = lp(erb, min(9000.0, sr * 0.4), sr, 2)
        erb *= np.sqrt(er_level / (np.sum(erb ** 2) / ch))
    ir = tail + erb
    for et, eg in echoes:
        k = int(et * sr)
        if k < n:
            burst = lp(rng.standard_normal(int(0.012 * sr)) * np.exp(-tt(int(0.012 * sr), sr) / 0.003), 2500, sr, 2)
            burst = burst / (np.sqrt(np.sum(burst ** 2)) + 1e-12) * eg
            for c in range(ch):
                add(ir[:, c], burst * (1 if c == 0 else 0.85), k + (c * int(0.004 * sr)), wrap=False)
    if lp_hz:
        ir = lp(ir, lp_hz, sr, 2)
    ir = np.concatenate([np.zeros((int(pre * sr), ch)), ir], 0)
    ir /= np.sqrt(np.sum(ir ** 2) / ch)
    return ir if stereo else ir[:, 0]


def cconv(x, ir):
    """Circular convolution of a loop with an IR (stereo out)."""
    n = x.shape[0]
    x, ir = as_st(x), as_st(ir)
    if ir.shape[0] > n:
        ir = fold(ir, n)
    return np.fft.irfft(np.fft.rfft(x, axis=0) * np.fft.rfft(ir, n, axis=0), n, axis=0)


def conv(x, ir):
    """Linear convolution (one-shots). Mono x with mono IR stays mono."""
    if x.ndim == 1 and ir.ndim == 1:
        return signal.fftconvolve(x, ir)
    return signal.fftconvolve(as_st(x), as_st(ir), axes=0)


def limiter(x, sr, ceil_db=-1.5, win_ms=10.0, circ=False):
    """Look-ahead peak limiter (min-filter + box smoothing guarantees the ceiling)."""
    c = db(ceil_db)
    a = np.abs(x) if x.ndim == 1 else np.abs(x).max(1)
    g = np.minimum(1.0, c / np.maximum(a, 1e-9))
    w = max(3, int(win_ms * sr / 1000.0)) | 1
    mode = "wrap" if circ else "nearest"
    g = uniform_filter1d(minimum_filter1d(g, w, mode=mode), w, mode=mode)
    return x * (g[:, None] if x.ndim == 2 else g)


def compress(x, sr, thr_db=-20.0, ratio=2.5, env_hz=7.0, circ=False):
    """Gentle glue compressor with a zero-phase envelope (circular for loops)."""
    p = np.mean(x ** 2, 1) if x.ndim == 2 else x ** 2
    if circ:
        env = fdfilter(p, sr, lambda f: bandmag(f, None, env_hz, 2))
    else:
        b, a = signal.butter(2, env_hz / (sr / 2))
        env = signal.filtfilt(b, a, p)
    lvl = 10 * np.log10(np.maximum(env, 1e-12))
    gdb = -np.maximum(lvl - thr_db, 0.0) * (1.0 - 1.0 / ratio)
    g = 10 ** (gdb / 20.0)
    return x * (g[:, None] if x.ndim == 2 else g)


def finish_loop(x, sr, level_db, ceil_db=-3.0, hp_hz=22.0):
    """Loop mastering: circular subsonic/DC filter, weighted level, circular limiter."""
    x = fdfilter(x, sr, lambda f: bandmag(f, hp_hz, None, 2))
    x = x - x.mean(0)
    x = x * (db(level_db) / max(rms(fdfilter(x, sr, lambda f: bandmag(f, 100.0, None, 2))), 1e-12))
    return limiter(x, sr, ceil_db, 12.0, circ=True)


def finish_shot(x, sr, peak_db=-1.2, hp_hz=25.0, st_db=None, fin=0.0015, fout=0.08):
    """One-shot mastering: DC/subsonic high-pass, optional loudness target, peak ceiling, fades."""
    x = hp(x, hp_hz, sr, 2)
    if st_db is not None:     # short-term loudness: loudest 400 ms window (100 Hz weighted)
        m = hp(x if x.ndim == 1 else x.mean(1), 100.0, sr, 2)
        w = int(0.4 * sr)
        k = max(1, m.shape[0] // w)
        st = np.sqrt(np.mean(m[:k * w].reshape(k, w) ** 2, 1)).max()
        x = x * (db(st_db) / max(st, 1e-12))
    x = limiter(x, sr, peak_db - 0.15, 3.0)
    x = fade(x, sr, fin, fout)
    if peak(x) > db(peak_db):
        x = at_peak(x, peak_db)
    return x


# ============================================================================ sound sources (shared)
def grains(sr, rng, dur, count, start=0.0, tau=None, band=(1500, 7000), gdur=(0.0005, 0.004),
           tick=0.3, tick_f=(1800, 5200), sigma=0.6, bounces=0):
    """Granular debris: noise grains and pebble ticks, optional bouncing pebbles."""
    n = int(dur * sr)
    out = np.zeros(n)
    if tau:
        times = start + rng.exponential(tau, count)
    else:
        times = rng.uniform(start, dur * 0.85, count)
    for t0 in times:
        k = int(t0 * sr)
        if k >= n - 16:
            continue
        a = np.exp(rng.normal(0, sigma))
        if tau:
            a *= np.exp(-(t0 - start) / (tau * 2.0))
        if rng.random() < tick:
            d = rng.uniform(0.003, 0.012)
            m = int(d * sr * 4)
            x = tt(m, sr)
            g = np.sin(TAU * rng.uniform(*tick_f) * x + rng.uniform(0, TAU)) * np.exp(-x / d)
        else:
            d = rng.uniform(*gdur)
            m = max(6, int(d * sr * 4))
            g = rng.standard_normal(m) * np.exp(-tt(m, sr) / d)
        add(out, g * a, k, wrap=False)
    for _ in range(bounces):
        t0 = start + rng.uniform(0.02, 0.25)
        gap = rng.uniform(0.09, 0.16)
        f = rng.uniform(2200, 5000)
        a = rng.uniform(1.2, 2.2)
        for _b in range(int(rng.integers(3, 6))):
            m = int(0.03 * sr)
            x = tt(m, sr)
            g = np.sin(TAU * f * x) * np.exp(-x / 0.006) + 0.4 * rng.standard_normal(m) * np.exp(-x / 0.001)
            add(out, g * a, int(t0 * sr), wrap=False)
            t0 += gap
            gap *= rng.uniform(0.55, 0.75)
            a *= rng.uniform(0.45, 0.7)
            f *= rng.uniform(0.97, 1.05)
    return bp(out, band[0], band[1], sr, 2)


def thud(sr, rng, f0=55.0, dur=2.0, tau=0.35, punch=1.0, noise_lp=700.0):
    """Heavy impact: pitched sub, a low-mid knock that survives small speakers, and a noise skin."""
    n = int(dur * sr)
    t = tt(n, sr)
    f = f0 * (1.0 + punch * 1.3 * np.exp(-t / 0.028))
    body = chirp_sin(f, sr) * np.exp(-t / tau) * 0.7
    nz = lp(rng.standard_normal(n), noise_lp, sr, 2) * np.exp(-t / 0.06) * 0.6
    mid = bp(rng.standard_normal(n), 110, 520, sr, 2) * np.exp(-t / 0.13) * 0.9
    exc = np.zeros(int(0.004 * sr))
    exc[0] = 1.0
    knock = fit(conv(exc, modal_ir(sr, stone_modes(rng, 120, 650, 6, (0.22, 0.06)), rng)), n)
    knock = knock / (peak(knock) + 1e-9) * 0.45
    return sat(body + nz + mid + knock, 2.2) * onset(n, sr, 1.2)


def crumble(sr, rng, dur=2.5, count=120, heavy=False):
    """Stone settling: a low knock, then grit and pebbles running out."""
    n = int(dur * sr)
    out = np.zeros(n)
    if heavy:
        add(out, thud(sr, rng, rng.uniform(48, 75), 1.2, 0.22, 0.6, 500) * 0.8, 0, wrap=False)
    out += grains(sr, rng, dur, count, start=rng.uniform(0.0, 0.08), tau=dur * rng.uniform(0.15, 0.3),
                  band=(700, 6000), tick=0.35, bounces=int(rng.integers(1, 4))) * 0.9
    grind = bp(rng.standard_normal(n), 90, 500, sr, 2) * u01(lfo(n, sr, rng, 14.0)) ** 2
    out += grind * np.exp(-tt(n, sr) / (dur * 0.25)) * 0.25 * onset(n, sr, 20)
    return out


def creak(sr, rng, dur, rates, modes, jitter=0.2, grit=0.4, swell=1.5):
    """Stick-slip friction (impulse train with a gliding rate) driving a modal resonator bank."""
    n = int(dur * sr)
    t = tt(n, sr)
    env = np.sin(np.pi * np.clip(t / dur, 0, 1)) ** swell
    bp_t = np.linspace(0, dur, len(rates))
    exc = np.zeros(n)
    x = rng.uniform(0, 0.02)
    while x < dur:
        k = int(x * sr)
        if rng.random() > 0.07:
            exc[k] += env[k] * rng.uniform(0.55, 1.0)
        r = np.interp(x, bp_t, rates)
        x += max(0.25 / r, (1.0 / r) * (1.0 + rng.normal(0, jitter)))
    exc += lp(rng.standard_normal(n), 2500, sr, 1) * env * grit * 0.03
    ir = modal_ir(sr, modes, rng)
    return conv(exc, ir)


def drip(sr, rng, f0=None, tau=None):
    f0 = f0 or rng.uniform(900, 3200)
    tau = tau or rng.uniform(0.012, 0.035)
    n = int(0.16 * sr)
    t = tt(n, sr)
    f = f0 * (1.0 + rng.uniform(0.3, 0.9) * (1.0 - np.exp(-t / 0.02)))
    y = chirp_sin(f, sr) * np.exp(-t / tau) * onset(n, sr, 0.6)
    click = hp(rng.standard_normal(n), 2500, sr, 2) * np.exp(-t / 0.0015) * 0.25
    return y + click


def crackle(sr, rng, dur, count, band=(1500, 9000)):
    n = int(dur * sr)
    out = np.zeros(n)
    for _ in range(count):
        k = int(rng.uniform(0, dur * 0.95) * sr)
        a = rng.pareto(2.5) + 0.3
        m = int(rng.uniform(0.0004, 0.003) * sr) + 4
        add(out, rng.standard_normal(m) * np.exp(-tt(m, sr) / 0.0006) * a, k, wrap=False)
    return bp(out, band[0], min(band[1], sr * 0.45), sr, 2)


def buzz_tone(sr, n, rng, f_line=100.0, top=6000.0, tilt_=0.75, periodic=True):
    top = min(top, sr * 0.45)
    ks = np.arange(1, int(top / f_line) + 1)
    if periodic:
        return additive_fd(n, sr, [(f_line * k, k ** -tilt_ * rng.uniform(0.4, 1.0)) for k in ks], rng)
    t = tt(n, sr)
    y = np.zeros(n)
    for k in ks:
        y += k ** -tilt_ * rng.uniform(0.4, 1.0) * np.sin(TAU * f_line * k * t + rng.uniform(0, TAU))
    return y


def stutter(n, sr, rng, rate=(8, 22), duty=0.6, smooth_ms=3.0):
    """Random on/off gating (electrical flicker)."""
    g = np.zeros(n)
    x = 0
    on = True
    while x < n:
        seg = int(sr / rng.uniform(*rate))
        if on:
            g[x:x + seg] = rng.uniform(0.5, 1.0)
        x += seg
        on = rng.random() < (duty if not on else 1 - duty * 0.5)
    w = max(3, int(smooth_ms * sr / 1000))
    return uniform_filter1d(g, w)


def pressure_swell(sr, rng, dur=7.0, peak_at=0.55, f_sub=30.0, ch=2):
    n = int(dur * sr)
    t = tt(n, sr)
    k = t / dur
    e = np.where(k < peak_at, (k / peak_at) ** 2.2, np.exp(-((k - peak_at) / (1 - peak_at)) * 3.2))
    e = e * onset(n, sr, 40)
    src = fd_noise(n, sr, rng, lambda f: tilt(f, -6.0, 60.0) * bandmag(f, 20, 900, 2), ch=ch, corr=0.5)
    nz = bank_sweep(src, sr, np.geomspace(60, 900, 10), 70.0 * 2 ** (3.2 * e), 1.0, 0.6)
    flutter = 1.0 + 0.3 * e * np.sin(TAU * rng.uniform(3.5, 5.5) * t)
    nz = nz * (e * flutter)[:, None] if ch == 2 else nz * e * flutter
    sub = np.sin(TAU * np.cumsum(f_sub * (1.0 + 0.06 * e)) / sr) * e ** 1.3
    sub = pan(sub, 0) if ch == 2 else sub
    return 0.8 * nz / (rms(nz) + 1e-9) * 0.25 + 0.5 * sub


def slam(sr, rng, dur=3.0):
    """Far bulkhead/door: heavy body thud, latch clank, short rattle."""
    n = int(dur * sr)
    out = np.zeros(n)
    add(out, thud(sr, rng, 52, 2.0, 0.4, 1.0, 900), 0, wrap=False)
    latch = np.zeros(int(0.02 * sr))
    latch[0] = 1.0
    clank = conv(latch, modal_ir(sr, plate_modes(rng.uniform(260, 340), rng, 9, (0.9, 0.2), 4.0), rng)) * 0.5
    add(out, clank, int(0.035 * sr), wrap=False)
    rattle = creak(sr, rng, 0.35, [60, 35], plate_modes(rng.uniform(500, 700), rng, 6, (0.12, 0.05)), 0.3, 0.1, 0.8)
    add(out, rattle * 0.25, int(0.08 * sr), wrap=False)
    return out


def bell(f, sr, rng, dur=4.0, beat=(0.4, 1.6)):
    """Struck metal with beating mode pairs (glassy, uncanny)."""
    ratios = [1.0, 2.0, 2.76, 3.91, 5.40, 6.79]
    gains = [1.0, 0.55, 0.42, 0.25, 0.16, 0.10]
    modes = []
    for i, (r, g) in enumerate(zip(ratios, gains)):
        b = rng.uniform(*beat)
        t60 = dur * (0.85 ** i) * (1.0 if i == 0 else 0.7)
        modes += [(f * r - b / 2, t60, g), (f * r + b / 2, t60 * 0.9, g * 0.8)]
    imp = np.zeros(int(0.005 * sr))
    imp[0] = 1.0
    y = conv(imp, modal_ir(sr, modes, rng, dur))
    n = y.shape[0]
    y += hp(rng.standard_normal(n), 3000, sr, 2) * np.exp(-tt(n, sr) / 0.002) * 0.15
    return y


# ============================================================================ asset registry
class Asset:
    def __init__(self, name, fn, sr, kind, loop=False, meta=None):
        self.name, self.fn, self.sr, self.kind, self.loop, self.meta = name, fn, sr, kind, loop, meta


ASSETS = []
# Unity AudioImporter (loadType, compressionFormat, quality, preloadAudioData):
# loadType 0 DecompressOnLoad, 1 CompressedInMemory, 2 Streaming; compressionFormat 1 Vorbis.
META_BED = (2, 1, 0.5, 0)      # streamed: a small buffer instead of 60 s of PCM per bed
META_MUSIC = (1, 1, 0.6, 1)    # compressed in memory: sample-accurate lock-step looping, ~1 MB each
META_SHOT = (1, 1, 0.7, 1)     # compressed in memory: decoded on the audio thread while playing, so a first
                               # play mid-game never stalls the main thread on a Vorbis decode


def asset(name, sr, kind, loop=False, meta=None):
    def deco(fn):
        ASSETS.append(Asset(name, fn, sr, kind, loop, meta))
        return fn
    return deco


# ============================================================================ ambience beds
BED_N = BED_SECONDS * BED_SR


@asset("amb_quarry", BED_SR, "bed", True, META_BED)
def amb_quarry(a, rng):
    sr, n = a.sr, BED_N
    out = np.zeros((n, 2))
    send = np.zeros((n, 2))
    # Wind over a vast open pit: gust envelope moves a resonance bank up and down, the right channel lags.
    src = fd_noise(n, sr, rng, lambda f: tilt(f, -3.0) * bandmag(f, 40, 6000, 2), ch=2, corr=0.3)
    gust = np.clip(0.6 * u01(lfo(n, sr, rng, 0.05)) + 0.3 * u01(lfo(n, sr, rng, 0.14)) + 0.1 * u01(lfo(n, sr, rng, 0.6)), 0, 1)
    gst = np.stack([gust, np.roll(gust, int(0.45 * sr))], 1)
    centre = 190.0 * 2 ** (3.3 * np.stack([gust, np.roll(gust, int(0.45 * sr))], 1).mean(1) ** 1.3)
    wind = bank_sweep(src, sr, np.geomspace(140, 2600, 15), centre, 1.0, 0.55) * (0.16 + 0.84 * gst ** 1.7)
    body = fdfilter(src, sr, lambda f: bandmag(f, 28, 300, 2)) * (0.45 + 0.55 * gst)
    whistle = fdfilter(src[:, ::-1], sr, lambda f: peakmag(f, 905, 45) + 0.7 * peakmag(f, 1342, 60)) * gst ** 3.2
    wind, body, whistle = at_rms(wind, -22), at_rms(body, -27), at_rms(whistle, -38)
    out += wind + body + whistle
    send += 0.2 * wind + 0.3 * whistle
    # Deep sub drone with slow beating (E1 against itself, octave and fifth), lightly saturated so it
    # survives small speakers.
    drone = additive_fd(n, sr, [(41.2, 1.0), (41.2 + 7 / 60, 0.8), (82.4, 0.45), (82.4 + 9 / 60, 0.35),
                                (61.74, 0.22), (123.47, 0.1)], rng, ch=2)
    drone *= (0.65 + 0.35 * np.sin(TAU * 2 * np.arange(n) / n))[:, None]
    drone = fdfilter(sat(drone / peak(drone), 2.2), sr, lambda f: bandmag(f, 25, 380, 2))
    out += at_rms(drone, -25)
    # A faint inharmonic "singing" of the rock face that comes and goes.
    hum = np.zeros((n, 2))
    for r, g in [(1.0, 1.0), (2.76, 0.6), (5.40, 0.35), (8.93, 0.2)]:
        e = u01(lfo(n, sr, rng, 0.03)) ** 3
        hum += pan(psin(98.0 * r, n, sr, rng.uniform(0, TAU)) * g * e, rng.uniform(-0.6, 0.6))
    out += at_rms(hum, -42)
    send += at_rms(hum, -36)
    # Distant stone settling and rockfall.
    for i in range(8):
        t0 = (i + rng.uniform(0.1, 0.9)) * BED_SECONDS / 8
        ev = crumble(sr, rng, rng.uniform(1.6, 3.2), int(rng.uniform(40, 170)), heavy=rng.random() < 0.5)
        ev = lp(ev, rng.uniform(1600, 3200), sr, 2)
        st = pan(at_peak(ev) * db(rng.uniform(-22, -15)), rng.uniform(-0.9, 0.9))
        add(out, st * 0.45, t0 * sr)
        add(send, st, t0 * sr)
    for i in range(3):
        t0 = (i + rng.uniform(0.2, 0.8)) * BED_SECONDS / 3
        ev = lp(thud(sr, rng, rng.uniform(42, 62), 2.5, 0.5, 0.7, 500), 500, sr, 2)
        st = pan(at_peak(ev) * db(rng.uniform(-18, -13)), rng.uniform(-0.8, 0.8))
        add(out, st * 0.3, t0 * sr)
        add(send, st, t0 * sr)
    ir = make_ir(sr, rng, rt60=3.4, pre=0.03, lf=1.1, hf=0.35, er=6, er_time=0.09, build_ms=40,
                 echoes=[(0.23, 0.55), (0.41, 0.38), (0.67, 0.3), (1.05, 0.2), (1.6, 0.12)], lp_hz=5000)
    out += cconv(send, ir) * db(-2)
    return finish_loop(out, sr, -19.0)


def pump_chug(sr, rng):
    n = int(0.7 * sr)
    t = tt(n, sr)
    thump = chirp_sin(42 + 30 * np.exp(-t / 0.02), sr) * np.exp(-t / 0.09)
    hiss = np.zeros(n)
    add(hiss, bp(rng.standard_normal(int(0.2 * sr)), 250, 1100, sr, 2) * env_pts(int(0.2 * sr), sr, [(0, 0), (0.03, 1), (0.2, 0)]), int(0.24 * sr), wrap=False)
    imp = np.zeros(int(0.01 * sr))
    imp[0] = 1
    clank = conv(imp, modal_ir(sr, plate_modes(380, rng, 5, (0.14, 0.05), 2.0), rng))
    y = thump + 0.35 * hiss
    add(y, clank * 0.12, int(0.05 * sr), wrap=False)
    return y


@asset("amb_tunnel", BED_SR, "bed", True, META_BED)
def amb_tunnel(a, rng):
    sr, n = a.sr, BED_N
    out = np.zeros((n, 2))
    send = np.zeros((n, 2))
    # Enclosed rock: low room tone through tunnel modes.
    room = fd_noise(n, sr, rng, lambda f: tilt(f, -6.0, 100) * bandmag(f, 25, 520, 2), ch=2, corr=0.5)
    room = fdfilter(room, sr, comb_H(47.0, 0.55, sr, damp_hz=300)) * (0.8 + 0.2 * lfo(n, sr, rng, 0.04))[:, None]
    out += at_rms(room, -26)
    # A long pipe somewhere: closed-pipe (odd harmonic) resonance that swells and fades.
    psrc = fd_noise(n, sr, rng, lambda f: bandmag(f, 50, 900, 2))
    pipe = fdfilter(psrc, sr, comb_H(36.5, 0.95, sr, odd=True, damp_hz=600))
    pipe *= 0.12 + 0.88 * u01(lfo(n, sr, rng, 0.035)) ** 2.5
    pipe = pan(at_rms(pipe, -31), -0.35)
    out += pipe
    send += 0.6 * pipe
    # Draft moving through the galleries.
    draft = fd_noise(n, sr, rng, lambda f: tilt(f, -3.0) * bandmag(f, 250, 2600, 2), ch=2, corr=0.2)
    draft *= (0.3 + 0.7 * u01(lfo(n, sr, rng, 0.08)) ** 2)[:, None]
    out += at_rms(draft, -34)
    # Low machinery far down the line: a pump (84 strokes per loop) and a motor hum.
    cycles = int(round(1.4 * BED_SECONDS))
    mach = np.zeros(n)
    chug = pump_chug(sr, rng)
    for i in range(cycles):
        add(mach, chug * rng.uniform(0.8, 1.1), i * n / cycles + rng.normal(0, 0.004 * sr))
    mach += 0.3 * peak(mach) * additive_fd(n, sr, [(24.5 * k, k ** -0.8) for k in range(1, 12)], rng) / 3.0
    mach = fdfilter(mach, sr, lambda f: bandmag(f, 30, 420, 2)) * (0.55 + 0.45 * u01(lfo(n, sr, rng, 0.03)))
    mach = pan(at_rms(mach, -31), 0.55)
    out += 0.55 * mach
    send += 0.8 * mach
    # Drips: three steady leaks (fixed pitch and place) plus strays.
    for p, per, f0, g in [(-0.6, 2.35, 2400, -17), (0.45, 3.7, 1600, -19), (0.85, 5.3, 2900, -22)]:
        x = rng.uniform(0, per)
        while x < BED_SECONDS:
            d = drip(sr, rng, f0 * rng.uniform(0.95, 1.05)) * db(g + rng.uniform(-2, 1))
            st = pan(d, p)
            add(out, st * 0.55, x * sr)
            add(send, st, x * sr)
            x += per * rng.uniform(0.85, 1.2)
    for _ in range(14):
        st = pan(drip(sr, rng, rng.uniform(800, 3500)) * db(rng.uniform(-30, -22)), rng.uniform(-1, 1))
        x = rng.uniform(0, BED_SECONDS) * sr
        add(out, st * 0.5, x)
        add(send, st, x)
    # Metal creaks from old shoring and rail.
    for i in range(4):
        t0 = (i + rng.uniform(0.15, 0.85)) * BED_SECONDS / 4
        d = rng.uniform(0.9, 2.4)
        cr = creak(sr, rng, d, [rng.uniform(10, 18), rng.uniform(28, 55), rng.uniform(12, 25)],
                   beam_modes(rng.uniform(140, 260), rng, (0.5, 0.08)), 0.25, 0.4)
        cr = lp(cr, 2600, sr, 2)
        st = pan(at_peak(cr) * db(rng.uniform(-24, -18)), rng.uniform(-0.9, 0.9))
        add(out, st * 0.4, t0 * sr)
        add(send, st, t0 * sr)
    for _ in range(4):
        ev = lp(crumble(sr, rng, 1.4, int(rng.uniform(20, 60))), 3500, sr, 2)
        st = pan(at_peak(ev) * db(rng.uniform(-28, -21)), rng.uniform(-1, 1))
        x = rng.uniform(0, BED_SECONDS) * sr
        add(out, st * 0.5, x)
        add(send, st, x)
    ir = make_ir(sr, rng, rt60=2.3, pre=0.012, lf=1.3, hf=0.45, er=14, er_time=0.05, build_ms=12, flutter=(0.011, 12, 0.72))
    out += cconv(send, ir) * db(-1)
    return finish_loop(out, sr, -20.0)


@asset("amb_station", BED_SR, "bed", True, META_BED)
def amb_station(a, rng):
    sr, n = a.sr, BED_N
    out = np.zeros((n, 2))
    send = np.zeros((n, 2))
    T = BED_SECONDS
    # Brutalist hall room tone and HVAC airflow with duct resonance.
    room = fd_noise(n, sr, rng, lambda f: tilt(f, -3.0) * bandmag(f, 30, 1600, 2), ch=2, corr=0.4)
    out += at_rms(room, -31)
    hvac = fd_noise(n, sr, rng, lambda f: tilt(f, -2.5, 300) * bandmag(f, 90, 1600, 2), ch=2, corr=0.6)
    hvac = fdfilter(hvac, sr, comb_H(118.0, 0.35, sr, damp_hz=900)) * (0.85 + 0.15 * lfo(n, sr, rng, 0.03))[:, None]
    out += at_rms(hvac, -25.5)
    send += at_rms(hvac, -31)
    fan = additive_fd(n, sr, [(87.0, 1.0), (174.0, 0.45), (261.0, 0.22), (348.0, 0.1)], rng) * (1 + 0.25 * lfo(n, sr, rng, 0.7))
    out += pan(at_rms(fan, -36), 0.2)
    # Fluorescent fixtures: 100 Hz buzz stacks, each its own colour and place, with flicker episodes.
    for p in (-0.65, 0.1, 0.7):
        bz = buzz_tone(sr, n, rng, 100.0, 7000.0, 0.85)
        fpk = rng.uniform(2500, 4200)
        bz = fdfilter(bz, sr, lambda f: bandmag(f, 350, 7000, 2) * (1 + 1.5 * peakmag(f, fpk, 2.0)))
        gate = np.ones(n)
        for _ in range(int(rng.integers(1, 3))):
            s = int(rng.uniform(0, T - 2) * sr)
            m = int(rng.uniform(0.4, 1.2) * sr)
            gate[s:s + m] = stutter(m, sr, rng)
            cr = crackle(sr, rng, m / sr, int(rng.integers(8, 25)))
            add(out, pan(at_peak(cr) * db(-30), p), s)
        out += pan(at_rms(bz * gate, -38.5), p)
    out += at_rms(additive_fd(n, sr, [(100, 1.0), (200, 0.35), (300, 0.15)], rng, ch=2), -38)
    # Faint electrical crackle around the room.
    for _ in range(9):
        cr = crackle(sr, rng, rng.uniform(0.15, 0.7), int(rng.integers(6, 40)))
        st = pan(at_peak(cr) * db(rng.uniform(-30, -23)), rng.uniform(-1, 1))
        x = rng.uniform(0, T) * sr
        add(out, st * 0.7, x)
        add(send, st * 0.6, x)
    # Uneasy detuned pad: D, A-flat (tritone) and E-flat (minor ninth), each a beating saw pair.
    pad = np.zeros((n, 2))
    for f0 in (146.83, 207.65, 311.13):
        e = u01(lfo(n, sr, rng, 0.03)) ** 2
        for d in (-1, 1):
            s = saw(qf(f0 + d * rng.uniform(0.08, 0.22), n, sr), n, sr, rng.random(), periodic=True)
            pad += pan(s * e, d * 0.5 + rng.uniform(-0.2, 0.2))
    pad = fdfilter(pad, sr, lambda f: bandmag(f, 60, 750, 2))
    out += at_rms(pad, -32.5)
    send += at_rms(pad, -31)
    # Far doors somewhere in the complex.
    for i in range(2):
        ev = lp(slam(sr, rng), 900, sr, 2)
        st = pan(at_peak(ev) * db(rng.uniform(-20, -15)), rng.uniform(-0.9, 0.9))
        x = (i + rng.uniform(0.2, 0.8)) * T / 2 * sr
        add(out, st * 0.25, x)
        add(send, st, x)
    ir = make_ir(sr, rng, rt60=3.4, pre=0.025, lf=1.15, hf=0.6, er=12, er_time=0.07, build_ms=20)
    out += cconv(send, ir) * db(-2)
    return finish_loop(out, sr, -20.0)


@asset("amb_chamber", BED_SR, "bed", True, META_BED)
def amb_chamber(a, rng):
    sr, n = a.sr, BED_N
    out = np.zeros((n, 2))
    send = np.zeros((n, 2))
    T = BED_SECONDS
    t = np.arange(n)
    f0 = qf(36.667, n, sr)
    # Colossal resonant hum: 16 harmonics, each breathing on its own, plus detuned shadows that beat.
    hum = np.zeros((n, 2))
    for k in range(1, 17):
        amp = k ** -0.85 * rng.uniform(0.6, 1.0)
        e = 0.55 + 0.45 * lfo(n, sr, rng, rng.uniform(0.015, 0.07))
        dlt = rng.uniform(0.1, 0.35) * (1 if rng.random() < 0.5 else -1)
        for c in range(2):
            ph = rng.uniform(0, TAU)
            hum[:, c] += amp * e * (np.sin(TAU * k * f0 * t / sr + ph) + 0.5 * psin(k * f0 + dlt, n, sr, ph + c))
    hum = fdfilter(sat(hum / peak(hum), 1.6), sr, lambda f: bandmag(f, 25, 1300, 2))
    out += at_rms(hum, -22)
    send += at_rms(hum, -28)
    # Slow pressure swells.
    for c0 in (4.0, 13.5, 22.0, 33.0, 41.5, 52.0):
        sw = pressure_swell(sr, rng, rng.uniform(7, 9), rng.uniform(0.45, 0.65), rng.uniform(27, 33))
        x = (c0 + rng.uniform(-1.5, 1.5) - 4.0) * sr
        sw = at_peak(sw) * db(rng.uniform(-15, -12))
        add(out, sw, x)
        add(send, sw * 0.6, x)
    # Shimmering high harmonics: prime partials of the hum that glint in and out.
    shim = np.zeros((n, 2))
    for k in (23, 29, 31, 37, 41, 43, 47, 53, 59, 61, 67, 71, 79, 89):
        e = np.maximum(lfo(n, sr, rng, rng.uniform(0.12, 0.5)), 0) ** 3
        s = psin(k * f0, n, sr, rng.uniform(0, TAU)) + 0.3 * psin(2 * k * f0, n, sr, rng.uniform(0, TAU))
        shim += pan(s * e * rng.uniform(0.5, 1.0) / np.sqrt(k / 23.0), rng.uniform(-0.9, 0.9))
    out += at_rms(shim, -34)
    send += at_rms(shim, -29)
    air = fd_noise(n, sr, rng, lambda f: bandmag(f, 2000, 8000, 2), ch=2) * (0.4 + 0.6 * u01(lfo(n, sr, rng, 0.05)))[:, None]
    out += at_rms(air, -45)
    # Deep groans of stressed stone and steel.
    for i in range(3):
        d = rng.uniform(1.8, 3.0)
        cr = creak(sr, rng, d, [rng.uniform(8, 14), rng.uniform(20, 32), rng.uniform(9, 15)],
                   beam_modes(rng.uniform(52, 70), rng, (1.0, 0.2)), 0.2, 0.3)
        cr = lp(cr, 900, sr, 2)
        st = pan(at_peak(cr) * db(rng.uniform(-20, -15)), rng.uniform(-0.8, 0.8))
        x = (i + rng.uniform(0.2, 0.8)) * T / 3 * sr
        add(out, st * 0.3, x)
        add(send, st, x)
    ir = make_ir(sr, rng, rt60=7.0, pre=0.07, lf=1.1, hf=0.35, er=8, er_time=0.12, build_ms=60, dur=8.5)
    out += cconv(send, ir) * db(-1)
    return finish_loop(out, sr, -19.0)


# ============================================================================ music (84 BPM, 16 bars, loops in lock-step)
# (start bar, bars, pad voicing, ostinato root, stab note) - D minor with a Phrygian E-flat, a B-flat,
# a tritone A-flat and a bare A that turns back to D.
CHORDS = [
    (0, 4, [38, 45, 50, 53], 38, 62),
    (4, 4, [38, 46, 51, 55], 39, 63),
    (8, 4, [34, 41, 50, 53], 34, 58),
    (12, 2, [32, 39, 48, 51], 32, 56),
    (14, 2, [33, 40, 45, 52], 33, 57),
]


def chord_at(bar):
    for c in CHORDS:
        if c[0] <= bar < c[0] + c[1]:
            return c
    return CHORDS[0]


def string_note(f0, dur, sr, rng, voices=6, detune=9.0, att=1.6, rel=2.6, cutoff=None):
    n = int((dur + rel) * sr)
    t = tt(n, sr)
    out = np.zeros((n, 2))
    vr = rng.uniform(4.8, 5.6)
    vd = 0.0022 * np.clip((t - 0.6) / 1.5, 0, 1)
    for v in range(voices):
        k = v / max(1, voices - 1)
        c = (k - 0.5) * 2 * detune + rng.normal(0, 1.2)
        ff = f0 * 2 ** (c / 1200) * (1 + vd * np.sin(TAU * vr * t + rng.uniform(0, TAU)) + 0.0012 * lfo(n, sr, rng, 0.5))
        out += pan(saw(ff, n, sr, rng.random()), k * 1.5 - 0.75)
    out /= np.sqrt(voices)
    out = lp(out, cutoff or float(np.clip(f0 * 7, 500, 2600)), sr, 2)
    out = peq(out, 300, 1.0, 2.0, sr)
    out = peq(out, 1150, 1.3, 2.5, sr)
    out = shelf(out, 5000, -6, sr)
    env = np.ones(n)
    a = int(att * sr)
    env[:a] = np.sin(np.linspace(0, np.pi / 2, a)) ** 2
    d = int(dur * sr)
    env[d:] *= np.exp(-(t[d:] - dur) / (rel / 4.5))
    return out * env[:, None]


def sub_pluck(f, sr, rng, vel=1.0):
    n = int(0.9 * sr)
    t = tt(n, sr)
    y = np.sin(TAU * f * t) * np.exp(-t / 0.32) + 0.3 * np.sin(TAU * 2 * f * t) * np.exp(-t / 0.15)
    y += lp(saw(f, n, sr), 700, sr, 2) * np.exp(-t / 0.05) * 0.35
    return sat(y * onset(n, sr, 4), 1.4) * vel


def boom(sr, rng, f0=44.0, dur=2.6):
    n = int(dur * sr)
    t = tt(n, sr)
    y = chirp_sin(f0 * (1 + 0.8 * np.exp(-t / 0.05)), sr) * np.exp(-t / 0.7)
    y += lp(rng.standard_normal(n), 250, sr, 2) * np.exp(-t / 0.25) * 0.4
    return sat(y * onset(n, sr, 2), 1.6)


def shepard(sr, dur, rng, base=55.0, octaves=1.0, centre=650.0, sigma=1.1, parts=8):
    n = int(dur * sr)
    s = octaves * tt(n, sr) / dur
    out = np.zeros(n)
    for k in range(parts):
        lf = np.log2(base) + k + s
        amp = np.exp(-0.5 * ((lf - np.log2(centre)) / sigma) ** 2)
        out += amp * chirp_sin(2 ** lf, sr, rng.uniform(0, TAU))
    return out


def riser(sr, rng, dur):
    n = int(dur * sr)
    k = tt(n, sr) / dur
    src = rng.standard_normal((n, 2))
    nz = bank_sweep(src, sr, np.geomspace(200, 9000, 18), 250 * 36 ** k, 0.9, 0.5)
    nz = nz / rms(nz) * (k ** 2.6)[:, None]
    sh = shepard(sr, dur, rng) * k ** 2
    sh = np.stack([sh, np.roll(sh, int(0.011 * sr))], 1)
    y = 0.6 * nz + 0.5 * sh / (rms(sh) + 1e-9) * 0.5
    return fade(y, sr, 0.01, 0.006)


def tension_layer(rng):
    sr, N = SR, MUS_N
    dry = np.zeros((N, 2))       # every add() wraps modulo the loop, so tails ring into bar 1
    hall = np.zeros((N, 2))
    # Low strings-like pad.
    for b0, nb, notes, root, stab in CHORDS:
        dur = nb * BAR_N / sr
        for m in notes:
            v = string_note(mtof(m), dur, sr, rng, 6 if m < 45 else 5, 9.0, 1.7, 2.6)
            g = 0.8 if m < 40 else 1.0
            add(dry, v * g, b0 * BAR_N)
            add(hall, v * g * 0.7, b0 * BAR_N)
    # Bowed tremolo clusters (minor seconds) over the A-flat and A bars.
    for b0, pair in ((12, (68, 69)), (14, (69, 70))):
        for m in pair:
            v = string_note(mtof(m), 2 * BAR_N / sr, sr, rng, 4, 6.0, 0.8, 1.5, min(mtof(m) * 9, 5000))
            tr = 0.5 + 0.5 * np.abs(np.sin(np.pi * 8.4 * tt(v.shape[0], sr) + rng.uniform(0, 3))) ** 1.5
            v = v * tr[:, None] * 0.28
            add(dry, v, b0 * BAR_N)
            add(hall, v, b0 * BAR_N)
    # Sparse uneasy pulses (3+3+2) on the root; the last bar gathers speed.
    for bar in range(BARS):
        root = chord_at(bar)[3]
        steps = {0: 1.0, 6: 0.65, 12: 0.75}
        if bar == 15:
            steps = {0: 1.0, 4: 0.6, 8: 0.7, 10: 0.6, 12: 0.8, 14: 0.9}
        for s, vel in steps.items():
            p = sub_pluck(mtof(root), sr, rng, vel)
            add(dry, pan(p, 0) * 0.9, bar * BAR_N + s * STEP_N)
    # Distant glassy pings.
    for bar, beat, m, p in ((1, 2, 74, -0.5), (5, 2, 75, 0.55), (9, 2, 77, -0.35), (13, 0, 68, 0.4)):
        b = bell(mtof(m), sr, rng, 4.0)
        add(dry, pan(b, p) * 0.12, bar * BAR_N + beat * BEAT_N)
        add(hall, pan(b, p) * 0.3, bar * BAR_N + beat * BEAT_N)
    # Risers into bar 9 and into the loop point, each landing on a low boom.
    for end_bar in (8, 16):
        r = riser(sr, rng, 2 * BAR_N / sr)
        add(dry, r * 0.22, (end_bar - 2) * BAR_N)
        add(hall, r * 0.18, (end_bar - 2) * BAR_N)
        bm = boom(sr, rng, 44.0)
        add(dry, pan(bm, 0) * 0.8, end_bar * BAR_N)
        add(hall, pan(bm, 0) * 0.4, end_bar * BAR_N)
    ir = make_ir(sr, rng, rt60=3.0, pre=0.03, lf=1.15, hf=0.5, er=12, er_time=0.07, build_ms=25)
    mix = dry + cconv(hall, ir) * db(-6)
    mix = compress(mix, sr, -22, 1.8, 4.0, circ=True)
    return finish_loop(mix, sr, -21.0, ceil_db=-3.0, hp_hz=28)


_BASS_CACHE = {}


def bass_note(m, vel, sr, rng):
    key = (m, round(vel, 2), int(rng.integers(0, 2)))
    if key in _BASS_CACHE:
        return _BASS_CACHE[key]
    f = mtof(m)
    n = int(0.3 * sr)
    t = tt(n, sr)
    s = 0.5 * saw(f * 2 ** (-6 / 1200), n, sr, rng.random()) + 0.5 * saw(f * 2 ** (6 / 1200), n, sr, rng.random())
    y = svf_lp(s, 180 + (900 + 2600 * vel) * np.exp(-t / 0.055), 1.1, sr)
    sub = np.sin(TAU * (f / 2 if f / 2 >= 30 else f) * t) * 0.3
    amp = env_pts(n, sr, [(0, 0), (0.002, 1), (0.08, 0.75), (0.16, 0.7), (0.22, 0), (0.3, 0)])
    out = sat((y + sub) * amp, 2.2)
    # Parallel grit band so the line reads on small speakers.
    out = out + 0.35 * sat(bp(out, 220, 1600, sr, 2) * 3.0, 2.5)
    _BASS_CACHE[key] = out
    return out


def low_drum(sr, rng, f0=58.0, dur=1.0, vel=1.0):
    n = int(dur * sr)
    t = tt(n, sr)
    body = chirp_sin(f0 * (1 + 1.4 * np.exp(-t / 0.025)), sr) * np.exp(-t / 0.28) * 0.75
    skin = bp(rng.standard_normal(n), 90, 1400, sr, 2) * np.exp(-t / 0.04) * 0.75
    click = hp(rng.standard_normal(n), 2000, sr, 2) * np.exp(-t / 0.004) * 0.3
    shell = sum(np.sin(TAU * f0 * r * t + rng.uniform(0, TAU)) * np.exp(-t / d) * 0.2
                for r, d in ((2.0, 0.2), (3.0, 0.15), (4.6, 0.1)))
    return sat((body + skin + click + shell) * onset(n, sr, 0.8), 1.6) * vel


def metal_snare(sr, rng, vel=1.0):
    n = int(0.9 * sr)
    t = tt(n, sr)
    nz = bp(rng.standard_normal(n), 1200, 7000, sr, 2) * np.exp(-t / 0.09)
    body = chirp_sin(185 + 45 * np.exp(-t / 0.01), sr) * np.exp(-t / 0.06) * 0.8
    imp = np.zeros(n)
    imp[0] = 1
    ring = conv(imp, modal_ir(sr, [(540, 0.3, 1), (870, 0.25, 0.8), (1320, 0.22, 0.6), (1890, 0.18, 0.5), (2650, 0.15, 0.4)], rng))[:n] * 0.06
    return sat((nz + body + ring) * onset(n, sr, 0.5), 1.8) * vel


def hat(sr, rng, open_=False, vel=1.0):
    n = int((0.35 if open_ else 0.09) * sr)
    t = tt(n, sr)
    y = hp(rng.standard_normal(n), 7000, sr, 2) * np.exp(-t / (0.11 if open_ else 0.022))
    return y * onset(n, sr, 0.3) * vel


def impact_hit(sr, rng, dur=3.0):
    n = int(dur * sr)
    t = tt(n, sr)
    sub = chirp_sin(30 + 22 * np.exp(-t / 0.08), sr) * np.exp(-t / 0.9) * 0.55
    crack = bp(rng.standard_normal(n), 300, 6000, sr, 2) * np.exp(-t / 0.05) * 0.9
    crack += bp(rng.standard_normal(n), 120, 600, sr, 2) * np.exp(-t / 0.18) * 0.7
    thunder = lp(np.cumsum(rng.standard_normal(n)) * 0.02, 400, sr, 2) * np.exp(-t / 0.9) * 0.5
    imp = np.zeros(n)
    imp[0] = 1
    sh = conv(imp, modal_ir(sr, plate_modes(220, rng, 10, (1.6, 0.5), 6.0), rng))[:n] * 0.08
    return sat((sub + crack + thunder + sh) * onset(n, sr, 0.6), 1.7)


def metal_stab(f, sr, rng, dur=1.6):
    n = int(dur * sr)
    t = tt(n, sr)
    bend = 1 - 0.012 * (1 - np.exp(-t / 0.25))
    idx = 5.0 * np.exp(-t / 0.06) + 0.9
    fm = np.sin(TAU * np.cumsum(f * bend) / sr + idx * np.sin(TAU * np.cumsum(f * 1.4142 * bend) / sr)) * np.exp(-t / 0.35)
    imp = np.zeros(n)
    imp[0] = 1
    ring = conv(imp, modal_ir(sr, [(f * r, d, g) for r, d, g in ((1, 1.1, 1), (1.47, 0.9, 0.7), (2.09, 0.8, 0.6), (2.56, 0.6, 0.5), (3.39, 0.45, 0.35), (4.21, 0.35, 0.3))], rng))[:n]
    ring = ring / (peak(ring) + 1e-9)
    click = hp(rng.standard_normal(n), 3000, sr, 2) * np.exp(-t / 0.002)
    y = 0.7 * fm + 0.45 * ring + 0.3 * click
    return hp(y * onset(n, sr, 0.3), 180, sr, 2)


def combat_layer(rng):
    sr, N = SR, MUS_N
    dry = np.zeros((N, 2))       # wraps modulo the loop (see tension_layer)
    room = np.zeros((N, 2))
    hall = np.zeros((N, 2))
    accents = {0, 3, 6, 8, 11, 14}
    for bar in range(BARS):
        b0 = bar * BAR_N
        root = chord_at(bar)[3]
        stab_note = chord_at(bar)[4]
        busy = bar >= 4
        # Driving low ostinato in 3+3+2 accents, octave jumps, a flat-two pickup every fourth bar.
        for s in range(16):
            vel = 1.0 if s in accents else (0.45 if s in (1, 9) else 0.62)
            m = root + (12 if s in (6, 14) else 0)
            if bar % 4 == 3 and s == 15:
                m = root + 1
            add(dry, pan(bass_note(m, vel, sr, rng), 0) * 0.55 * vel ** 0.5, b0 + s * STEP_N)
        # Heavy percussion.
        pat = {0: 1.0, 6: 0.8, 10: 0.9} if bar < 8 else {0: 1.0, 3: 0.7, 6: 0.85, 10: 0.9, 11: 0.6}
        if bar in (3, 7, 11):
            pat.update({13: 0.5, 14: 0.6, 15: 0.75})
        if bar == 15:
            pat = {0: 1.0, 6: 0.8}
            for i, s in enumerate(range(8, 16)):
                d = low_drum(sr, rng, 92 - i * 5, 0.8, 0.5 + i * 0.07)
                add(dry, pan(d, (-0.3 + 0.6 * (i % 2))) * 0.7, b0 + s * STEP_N)
                add(room, pan(d, 0) * 0.3, b0 + s * STEP_N)
        for s, vel in pat.items():
            d = low_drum(sr, rng, 56 + rng.uniform(-2, 2), 1.0, vel)
            add(dry, pan(d, 0) * 0.8, b0 + s * STEP_N)
            add(room, pan(d, 0) * 0.35, b0 + s * STEP_N)
        for s in (4, 12):
            if bar == 15 and s == 12:
                continue
            sn = metal_snare(sr, rng, 1.0)
            add(dry, pan(sn, 0.05) * 0.45, b0 + s * STEP_N)
            add(room, pan(sn, 0) * 0.35, b0 + s * STEP_N)
        for s in range(0, 16, 1 if busy and bar % 4 >= 2 else 2):
            o = (s == 14 and bar % 2 == 1)
            vel = 0.55 if s % 4 == 2 else (0.3 if s % 2 else 0.4)
            add(dry, pan(hat(sr, rng, o, vel), 0.25) * 0.22, b0 + s * STEP_N)
        if bar % 4 == 0:
            ih = impact_hit(sr, rng)
            add(dry, pan(ih, 0) * 0.75, b0)
            add(hall, pan(ih, 0) * 0.5, b0)
        # Metallic stabs, alternating sides.
        for i, s in enumerate((14,) if bar % 2 == 0 else (3, 10)):
            st = metal_stab(mtof(stab_note), sr, rng)
            p = 0.45 if (bar + i) % 2 else -0.45
            add(dry, pan(st, p) * 0.3, b0 + s * STEP_N)
            add(hall, pan(st, p) * 0.3, b0 + s * STEP_N)
    # Sub drone on the root of each section, for weight.
    for b0, nb, notes, root, stab in CHORDS:
        f = mtof(root - 12) if mtof(root - 12) >= 30 else mtof(root)
        n = nb * BAR_N + int(0.4 * sr)
        e = env_pts(n, sr, [(0, 0), (0.25, 1), (n / sr - 0.4, 1), (n / sr, 0)])
        tone = sat(np.sin(TAU * f * tt(n, sr)) * e, 1.5)
        add(dry, pan(tone, 0) * 0.1, b0 * BAR_N)
    # Reverse swell into bar 1 and bar 9.
    for end_bar in (8, 16):
        burst = rng.standard_normal(int(0.06 * sr)) * np.exp(-tt(int(0.06 * sr), sr) / 0.015)
        rv = conv(bp(burst, 300, 8000, sr, 2), make_ir(sr, rng, 2.2, 0.0, 1.0, 0.7, 4, 0.03, build_ms=5))
        rv = rv[:int(1.4 * sr)][::-1]
        rv = rv / peak(rv) * np.linspace(0, 1, rv.shape[0])[:, None] ** 2
        add(dry, rv * 0.25, end_bar * BAR_N - rv.shape[0])
    room_ir = make_ir(sr, rng, rt60=1.3, pre=0.008, lf=1.0, hf=0.6, er=14, er_time=0.03, build_ms=6)
    hall_ir = make_ir(sr, rng, rt60=2.8, pre=0.025, lf=1.1, hf=0.5, er=10, er_time=0.06, build_ms=20)
    mix = dry + cconv(room, room_ir) * db(-8) + cconv(hall, hall_ir) * db(-6)
    mix = compress(mix, sr, -18, 2.5, 6.0, circ=True)
    mix = fdfilter(mix, sr, lambda f: bandmag(f, 28, None, 2) * (1 + 0.5 * peakmag(f, 900, 0.8)))
    return finish_loop(sat(mix / peak(mix) * 0.9, 1.3), sr, -18.0, ceil_db=-1.5, hp_hz=28)


@asset("mus_tension", SR, "music", True, META_MUSIC)
def mus_tension(a, rng):
    return tension_layer(rng)


@asset("mus_combat", SR, "music", True, META_MUSIC)
def mus_combat(a, rng):
    return combat_layer(rng)


# ============================================================================ stingers (2D, quantised to the beat)
@asset("stg_engage", SR, "stinger", False, META_SHOT)
def stg_engage(a, rng):
    sr = a.sr
    n = int(3.6 * sr)
    out = np.zeros((n, 2))
    hall = np.zeros((n, 2))
    ih = impact_hit(sr, rng, 3.0)
    add(out, pan(ih, 0) * 0.9, 0, wrap=False)
    add(hall, pan(ih, 0) * 0.5, 0, wrap=False)
    for m, p in ((62, -0.5), (63, 0.5), (68, 0.0)):
        st = metal_stab(mtof(m), sr, rng, 2.0)
        add(out, pan(st, p) * 0.35, int(rng.uniform(0, 0.006) * sr), wrap=False)
        add(hall, pan(st, p) * 0.4, 0, wrap=False)
    d = low_drum(sr, rng, 50, 1.2, 1.0)
    add(out, pan(d, 0) * 0.7, 0, wrap=False)
    ir = make_ir(sr, rng, rt60=3.2, pre=0.02, lf=1.2, hf=0.45, er=10, er_time=0.06, build_ms=20)
    y = out + conv(hall, ir)[:n] * db(-4)
    return finish_shot(y, sr, -1.2, 28, fout=0.6)


@asset("stg_clear", SR, "stinger", False, META_SHOT)
def stg_clear(a, rng):
    sr = a.sr
    n = int(4.0 * sr)
    t = tt(n, sr)
    e = env_pts(n, sr, [(0, 0), (0.18, 1), (1.2, 0.55), (4.0, 0)])
    low = (0.4 * np.sin(TAU * 36.71 * t) + 0.8 * np.sin(TAU * 73.42 * t + 0.4) + 0.45 * np.sin(TAU * 110.0 * t)
           + 0.25 * np.sin(TAU * 146.83 * t + 1.1)) * e
    low = pan(sat(low, 1.3), 0)
    wash = fd_noise(n, sr, rng, lambda f: bandmag(f, 900, 6500, 2), ch=2) * (e ** 1.5)[:, None]
    hi = np.zeros((n, 2))
    for f, p in ((587.33, -0.4), (588.1, 0.4), (880.0, -0.2), (881.2, 0.25)):
        hi += pan(np.sin(TAU * f * t + rng.uniform(0, TAU)) * env_pts(n, sr, [(0, 0), (0.4, 1), (4.0, 0)]) ** 1.5, p)
    y = at_rms(low, -20) + at_rms(wash, -32) + at_rms(hi, -30)
    ir = make_ir(sr, rng, rt60=3.6, pre=0.03, lf=1.1, hf=0.5, er=8, er_time=0.07, build_ms=30)
    y = y + conv(y, ir)[:n] * db(-6)
    return finish_shot(y, sr, -1.2, 28, fin=0.01, fout=0.8)


# ============================================================================ distant one-shots (mono, spatialised in game)
_DIST_IR = {}


def dist_ir(sr, rng):
    if "ir" not in _DIST_IR:
        _DIST_IR["ir"] = make_ir(sr, np.random.default_rng(SEED + 7), rt60=2.6, pre=0.035, lf=1.2, hf=0.4,
                                 er=10, er_time=0.08, build_ms=30, stereo=False, lp_hz=6000)
    return _DIST_IR["ir"]


def distant(x, sr, rng, dur, wet=0.45, air_hz=5500):
    """Bake in distance: air absorption, pre-delayed space, then trim to dur seconds."""
    x = lp(x, air_hz, sr, 2)
    y = (1 - wet) * x / (rms(x) + 1e-9)
    w = conv(x / (rms(x) + 1e-9), dist_ir(sr, rng))
    out = np.zeros(int(dur * sr))
    add(out, y, 0, wrap=False)
    add(out, w * wet, 0, wrap=False)
    return finish_shot(out, sr, -1.2, 30, st_db=-16.0, fout=min(0.8, dur * 0.3))


def dist(name):
    return asset(name, SR, "dist", False, META_SHOT)


@dist("dist_metal_groan_1")
def dist_metal_groan_1(a, rng):
    cr = creak(a.sr, rng, 3.2, [9, 16, 34, 22, 12], beam_modes(118, rng, (1.4, 0.3)), 0.18, 0.5, 1.2)
    return distant(cr, a.sr, rng, 4.6, 0.4, 3500)


@dist("dist_metal_groan_2")
def dist_metal_groan_2(a, rng):
    cr = creak(a.sr, rng, 2.0, [30, 55, 24], beam_modes(205, rng, (0.9, 0.15)), 0.22, 0.3, 1.6)
    return distant(cr, a.sr, rng, 3.6, 0.45, 4500)


@dist("dist_concrete_settle")
def dist_concrete_settle(a, rng):
    sr = a.sr
    n = int(3.0 * sr)
    x = np.zeros(n)
    exc = np.zeros(int(0.01 * sr))
    exc[0] = 1
    add(x, conv(exc, modal_ir(sr, stone_modes(rng, 90, 700, 8, (0.2, 0.05)), rng)) * 1.4, 0, wrap=False)
    add(x, thud(sr, rng, 60, 1.0, 0.18, 0.4, 600) * 0.7, 0, wrap=False)
    add(x, crumble(sr, rng, 2.6, 140, False) * 0.6, int(0.05 * sr), wrap=False)
    return distant(x, sr, rng, 3.6, 0.45, 4500)


@dist("dist_thud_far")
def dist_thud_far(a, rng):
    return distant(thud(a.sr, rng, 46, 2.5, 0.55, 0.9, 450), a.sr, rng, 3.8, 0.55, 2600)


@dist("dist_thud_double")
def dist_thud_double(a, rng):
    sr = a.sr
    x = np.zeros(int(3.0 * sr))
    add(x, thud(sr, rng, 52, 2.0, 0.4, 1.0, 600), 0, wrap=False)
    add(x, thud(sr, rng, 58, 1.6, 0.3, 0.7, 700) * 0.55, int(0.42 * sr), wrap=False)
    add(x, crumble(sr, rng, 1.6, 50) * 0.3, int(0.5 * sr), wrap=False)
    return distant(x, sr, rng, 4.0, 0.5, 2200)


@dist("dist_electric_buzz")
def dist_electric_buzz(a, rng):
    sr = a.sr
    n = int(2.2 * sr)
    bz = buzz_tone(sr, n, rng, 100.0, 9000.0, 0.7, periodic=False)
    bz = peq(bz, rng.uniform(2800, 3600), 1.5, 6, sr)
    g = stutter(n, sr, rng, (6, 18), 0.65) * env_pts(n, sr, [(0, 0), (0.05, 1), (1.6, 0.8), (2.2, 0)])
    x = bz / peak(bz) * g + crackle(sr, rng, 2.2, 70) * 1.5 * g
    return distant(x, sr, rng, 3.0, 0.35, 7500)


@dist("dist_electric_arc")
def dist_electric_arc(a, rng):
    sr = a.sr
    n = int(1.4 * sr)
    x = crackle(sr, rng, 1.4, 120, (900, 12000))
    t = tt(n, sr)
    snap = hp(rng.standard_normal(n), 1500, sr, 2) * np.exp(-t / 0.01) * 3
    hum = np.sin(TAU * 50 * t) * np.exp(-t / 0.3) * 0.4 + buzz_tone(sr, n, rng, 50.0, 4000, 0.9, False) * 0.02 * np.exp(-t / 0.2)
    x = x + snap + hum * stutter(n, sr, rng, (10, 25), 0.5)
    return distant(x, sr, rng, 2.6, 0.4, 8000)


@dist("dist_pressure_swell")
def dist_pressure_swell(a, rng):
    sw = pressure_swell(a.sr, rng, 4.8, 0.5, 32.0, ch=1)
    return distant(sw, a.sr, rng, 5.2, 0.35, 2000)


@dist("dist_debris_trickle_1")
def dist_debris_trickle_1(a, rng):
    x = grains(a.sr, rng, 3.0, 200, 0.0, 0.9, (900, 6500), (0.0005, 0.003), 0.4, bounces=4)
    return distant(x, a.sr, rng, 3.6, 0.4, 5000)


@dist("dist_debris_trickle_2")
def dist_debris_trickle_2(a, rng):
    sr = a.sr
    n = int(3.2 * sr)
    t = tt(n, sr)
    pour = bp(rng.standard_normal(n), 600, 4000, sr, 2) * u01(lfo(n, sr, rng, 25.0)) ** 3 * env_pts(n, sr, [(0, 0), (0.3, 1), (2.0, 0.6), (3.2, 0)])
    x = pour * 0.5 + grains(sr, rng, 3.2, 160, 0.05, None, (1000, 6000), (0.0004, 0.002), 0.3) * env_pts(n, sr, [(0, 0.3), (0.4, 1), (3.2, 0)])
    return distant(x, sr, rng, 3.8, 0.45, 4500)


@dist("dist_pipe_knock")
def dist_pipe_knock(a, rng):
    sr = a.sr
    x = np.zeros(int(2.6 * sr))
    modes = [(f, d, g) for f, d, g in ((310, 1.4, 1), (622, 1.0, 0.7), (941, 0.8, 0.5), (1268, 0.6, 0.35), (1603, 0.45, 0.25))]
    ir = modal_ir(sr, modes, rng)
    tx = 0.0
    for i in range(int(rng.integers(3, 5))):
        exc = np.zeros(int(0.004 * sr))
        exc[0] = 1
        add(x, conv(exc, ir) * rng.uniform(0.6, 1.0), tx * sr, wrap=False)
        add(x, thud(sr, rng, 80, 0.4, 0.06, 0.5, 900) * 0.3, tx * sr, wrap=False)
        tx += rng.uniform(0.22, 0.6)
    return distant(x, sr, rng, 4.0, 0.5, 4000)


@dist("dist_structure_stress")
def dist_structure_stress(a, rng):
    sr = a.sr
    cr = creak(sr, rng, 2.8, [6, 11, 20, 9], beam_modes(64, rng, (1.6, 0.3)), 0.25, 0.6, 1.0)
    x = np.zeros(cr.shape[0] + int(0.5 * sr))
    add(x, cr, 0, wrap=False)
    add(x, thud(sr, rng, 44, 1.6, 0.45, 0.6, 400) * 0.5, int(2.5 * sr), wrap=False)
    return distant(x, sr, rng, 4.8, 0.45, 1600)


@dist("dist_bulkhead")
def dist_bulkhead(a, rng):
    return distant(slam(a.sr, rng, 3.0), a.sr, rng, 3.8, 0.55, 3000)


@dist("dist_resonance")
def dist_resonance(a, rng):
    sr = a.sr
    b = bell(rng.uniform(310, 340), sr, rng, 4.0, (0.6, 2.2))
    add(b, bell(rng.uniform(463, 471), sr, rng, 3.2, (0.5, 1.8)) * 0.4, int(0.004 * sr), wrap=False)
    return distant(b, sr, rng, 4.8, 0.5, 6000)


# ============================================================================ core SFX (in place, mono 44.1 kHz)
def sfx(name):
    return asset(name, SR, "sfx", False, None)


def room_ir_mono(sr, rt=1.0, seed=11):
    return make_ir(sr, np.random.default_rng(SEED + seed), rt60=rt, pre=0.006, lf=1.0, hf=0.55, er=12,
                   er_time=0.03, build_ms=6, stereo=False)


@asset("tk_loop", SR, "sfx_loop", True, None)
def tk_loop(a, rng):
    """Telekinesis hold: throbbing low resonance, FM energy, glinting partials, air and grit (4 s, exact loop)."""
    sr = a.sr
    n = 4 * sr
    t = np.arange(n) / sr
    y = np.zeros(n)
    for f, g in ((73.5, 1.0), (74.0, 0.8), (147.0, 0.45), (147.5, 0.35), (220.5, 0.18), (294.0, 0.1)):
        y += g * psin(f, n, sr, rng.uniform(0, TAU))
    y = sat(y / peak(y), 1.8) * 0.9
    mod = u01(np.sin(TAU * 1.0 * t))
    energy = np.sin(TAU * 294.0 * t + (1.2 + 1.4 * mod) * np.sin(TAU * 147.25 * t)) * (0.6 + 0.4 * u01(np.sin(TAU * 0.5 * t + 1)))
    shim = np.zeros(n)
    for f, r in ((1176.0, 1.25), (1764.0, 2.0), (2352.0, 3.25), (3528.0, 0.75), (4704.0, 2.75)):
        shim += psin(f, n, sr, rng.uniform(0, TAU)) * np.maximum(np.sin(TAU * r * t + rng.uniform(0, TAU)), 0) ** 3 / (f / 1176.0)
    air = fd_noise(n, sr, rng, lambda f: bandmag(f, 600, 4500, 2)) * (0.7 + 0.3 * np.sin(TAU * 2.0 * t))
    rumble = fd_noise(n, sr, rng, lambda f: bandmag(f, 50, 220, 2))
    grit = np.zeros(n)
    for _ in range(90):
        m = int(rng.uniform(0.0004, 0.002) * sr) + 4
        add(grit, rng.standard_normal(m) * np.exp(-tt(m, sr) / 0.0005) * np.exp(rng.normal(0, 0.5)), rng.uniform(0, n))
    grit = fdfilter(grit, sr, lambda f: bandmag(f, 1500, 7000, 2))
    mix = at_rms(y, -20) + at_rms(energy, -27) + at_rms(shim, -33) + at_rms(air, -31) + at_rms(rumble, -30) + at_rms(grit, -36)
    mix = cconv(mix, room_ir_mono(sr, 0.7))[:, 0] * db(-10) + mix
    mix = fdfilter(mix, sr, lambda f: bandmag(f, 35, None, 2))
    # Match the previous hum's loudness (RMS about -18 dBFS under a -3.1 dBFS peak): gentle saturation, then a
    # circular limiter shaves the rare grit/shimmer peaks.
    mix = sat(at_peak(mix, 0.0), 1.4)
    mix = at_rms(mix, -18.5)
    return limiter(mix, sr, -3.1, 6.0, circ=True)


@sfx("grab")
def grab(a, rng):
    sr = a.sr
    n = int(1.35 * sr)
    t = tt(n, sr)
    y = np.zeros(n)
    sw = rng.standard_normal(int(0.04 * sr))
    sw = bp(sw, 900, 4000, sr, 2) * np.linspace(0, 1, sw.shape[0]) ** 2
    add(y, sw * 0.5, 0, wrap=False)
    lock = chirp_sin(95 + 40 * np.exp(-t / 0.02), sr) * np.exp(-t / 0.09)
    click = hp(rng.standard_normal(n), 2500, sr, 2) * np.exp(-t / 0.0015) * 0.6
    exc = np.zeros(int(0.005 * sr))
    exc[0] = 1
    ring = fit(conv(exc, modal_ir(sr, [(523.0, 0.9, 1), (781.0, 0.7, 0.7), (1177.0, 0.5, 0.45), (1569.0, 0.35, 0.3)], rng)), n)
    fm = np.sin(TAU * 1046 * t + 2.0 * np.exp(-t / 0.1) * np.sin(TAU * 523 * t)) * np.exp(-t / 0.25) * 0.2
    rattle = grains(sr, rng, 1.35, 40, 0.03, 0.12, (1500, 7000), tick=0.5)
    k = int(0.035 * sr)
    body = np.zeros(n)
    add(body, (lock + click)[: n - k], k, wrap=False)
    add(body, (ring / (peak(ring) + 1e-9) * 0.35 + fm)[: n - k], k, wrap=False)
    y += body + rattle * 0.4
    y = y + conv(y, room_ir_mono(sr, 0.8))[:n] * db(-14)
    return finish_shot(y, sr, -1.2, 40, fin=0.001, fout=0.25)


@sfx("throw")
def throw(a, rng):
    sr = a.sr
    n = int(1.32 * sr)
    t = tt(n, sr)
    pad = int(0.3 * sr)
    src = rng.standard_normal(n + 2 * pad)
    tp = np.concatenate([np.zeros(pad), t, np.full(pad, t[-1])])
    centre = np.interp(tp, [0, 0.16, 0.5, 1.32], [350, 2600, 1100, 600])
    wh = bank_sweep(src, sr, np.geomspace(200, 6000, 16), centre, 0.8, 0.45)[pad:pad + n]
    wh *= env_pts(n, sr, [(0, 0), (0.06, 0.7), (0.15, 1), (0.45, 0.35), (1.0, 0.05), (1.32, 0)])
    wh *= 1 + 0.35 * lfo(n, sr, rng, 30.0)
    thrum = chirp_sin(78 - 18 * t, sr) * env_pts(n, sr, [(0, 0), (0.03, 1), (0.3, 0.2), (0.6, 0)])
    flutter = bp(rng.standard_normal(n), 300, 900, sr, 2) * u01(np.sin(TAU * 14 * t)) ** 2 * env_pts(n, sr, [(0, 0), (0.08, 1), (0.6, 0)])
    zing = chirp_sin(500 + 1000 * (1 - np.exp(-t / 0.08)), sr) * np.exp(-t / 0.09) * onset(n, sr, 2)
    y = at_rms(wh, -18) + 0.25 * thrum + 0.12 * flutter / (rms(flutter) + 1e-9) * 0.1 + 0.08 * zing
    y = y + conv(y, room_ir_mono(sr, 0.9))[:n] * db(-15)
    return finish_shot(y, sr, -1.2, 40, fin=0.003, fout=0.2)


def push_sfx(sr, rng, heavy):
    dur = 4.28 if heavy else 2.7
    n = int(dur * sr)
    t = tt(n, sr)
    whomp = chirp_sin((30 if heavy else 38) + (75 if heavy else 85) * np.exp(-t / 0.045), sr) * np.exp(-t / (0.5 if heavy else 0.32))
    if heavy:
        w2 = np.zeros(n)
        add(w2, chirp_sin(34 + 60 * np.exp(-t / 0.05), sr) * np.exp(-t / 0.4), int(0.035 * sr), wrap=False)
        whomp = whomp + 0.7 * w2
    whomp = sat(whomp * onset(n, sr, 1.5), 3.2)
    punch = bp(rng.standard_normal(n), 120, 450, sr, 2) * np.exp(-t / (0.12 if heavy else 0.08)) * onset(n, sr, 1.0)
    pad = int(0.25 * sr)
    src = rng.standard_normal(n + 2 * pad)
    tp = np.concatenate([np.zeros(pad), t, np.full(pad, t[-1])])
    centre = 250 + 4750 * np.exp(-tp / (0.14 if heavy else 0.1))
    blast = bank_sweep(src, sr, np.geomspace(150, 7000, 16), centre, 1.0, 0.5)[pad:pad + n]
    blast *= (np.exp(-t / (0.22 if heavy else 0.17)) + 0.18 * np.exp(-t / 0.7)) * onset(n, sr, 2.5)
    crack = hp(rng.standard_normal(n), 2500, sr, 2) * np.exp(-t / 0.008)
    zing = chirp_sin(350 + 1050 * np.exp(-t / 0.1), sr) * np.exp(-t / 0.3) * onset(n, sr, 3)
    rumble = lp(np.cumsum(rng.standard_normal(n)) * 0.01, 160, sr, 2) * np.exp(-t / (1.6 if heavy else 0.9))
    y = (at_peak(whomp) * 0.55 + at_rms(blast, -16) + at_peak(punch) * 0.35 + crack * 0.12
         + zing * (0.12 if heavy else 0.1) + at_rms(rumble, -27 if heavy else -30))
    if heavy:
        y += grains(sr, rng, dur, 160, 0.05, 0.6, (900, 6000), tick=0.4, bounces=4) * 0.6
    y = y + conv(y, room_ir_mono(sr, 2.2 if heavy else 1.4))[:n] * db(-12)
    return finish_shot(y, sr, -1.2, 30, fin=0.001, fout=0.6 if heavy else 0.4)


@sfx("push")
def push(a, rng):
    return push_sfx(a.sr, rng, False)


@sfx("push_heavy")
def push_heavy(a, rng):
    return push_sfx(a.sr, rng, True)


def rock_impact(sr, rng, v):
    n = int(2.52 * sr)
    t = tt(n, sr)
    scale = (0.9, 1.0, 1.15)[v]
    crack = hp(rng.standard_normal(n), 1800 * scale, sr, 2) * np.exp(-t / 0.0016)
    crack = crack + 0.5 * bp(rng.standard_normal(n), 3000, 6500, sr, 2) * np.exp(-t / 0.004)
    exc = rng.standard_normal(int(0.003 * sr)) * np.exp(-tt(int(0.003 * sr), sr) / 0.0008)
    body = conv(exc, modal_ir(sr, stone_modes(rng, 160 * scale, 1100 * scale, 8, (0.16, 0.035)), rng))[:n]
    body = np.concatenate([body, np.zeros(max(0, n - body.shape[0]))])
    thunk = chirp_sin((105 + 20 * v) * (1 + 0.5 * np.exp(-t / 0.01)), sr) * np.exp(-t / 0.07)
    nb = bp(rng.standard_normal(n), 150, 800, sr, 2) * np.exp(-t / 0.08)
    sub = chirp_sin(44 + 18 * np.exp(-t / 0.03), sr) * np.exp(-t / 0.25)
    debris = grains(sr, rng, 2.52, int(60 + 40 * v), 0.012, 0.16 + 0.05 * v, (1200, 7500), tick=0.35, bounces=int(2 + v))
    dry = (crack * 0.5 + at_peak(body) * 0.8 + thunk * 0.55 + at_rms(nb, -21) + sat(sub, 1.5) * 0.3
           + at_rms(debris, -24))
    dry = sat(dry * onset(n, sr, 0.15), 1.3)
    tail = conv(dry, room_ir_mono(sr, 1.1, 13 + v))[:n]
    return finish_shot(dry + tail * db(-15), sr, -1.2, 35, fin=0.0003, fout=0.5)


@sfx("rock_impact_1")
def rock_impact_1(a, rng):
    return rock_impact(a.sr, rng, 0)


@sfx("rock_impact_2")
def rock_impact_2(a, rng):
    return rock_impact(a.sr, rng, 1)


@sfx("rock_impact_3")
def rock_impact_3(a, rng):
    return rock_impact(a.sr, rng, 2)


# ============================================================================ output, meta, verification
# Exactly what Unity 2022.3.62f3 writes for a WAV in this project (AudioImporter serializedVersion 7, per-platform
# preloadAudioData), with only loadType / compressionFormat / quality / preloadAudioData changed. Built line by line
# because the empty "userData: " style lines carry a trailing space.
META_LINES = [
    "fileFormatVersion: 2",
    "guid: {guid}",
    "AudioImporter:",
    "  externalObjects: {{}}",
    "  serializedVersion: 7",
    "  defaultSettings:",
    "    serializedVersion: 2",
    "    loadType: {load}",
    "    sampleRateSetting: 0",
    "    sampleRateOverride: 44100",
    "    compressionFormat: {fmt}",
    "    quality: {q}",
    "    conversionMode: 0",
    "    preloadAudioData: {pre}",
    "  platformSettingOverrides: {{}}",
    "  forceToMono: 0",
    "  normalize: 1",
    "  loadInBackground: 0",
    "  ambisonic: 0",
    "  3D: 1",
    "  userData:\x20",
    "  assetBundleName:\x20",
    "  assetBundleVariant:\x20",
]
META = "\n".join(META_LINES) + "\n"


def write_meta(wav_path, settings):
    """Write (or update) the .meta beside a WAV, keeping an existing GUID (Unity's, if it already imported the file)."""
    path = wav_path + ".meta"
    guid = None
    if os.path.exists(path):
        with open(path, encoding="utf-8") as fh:
            m = re.search(r"^guid:\s*([0-9a-f]{32})\s*$", fh.read(), re.M)
        guid = m.group(1) if m else None
    guid = guid or uuid.uuid4().hex
    load, fmt, q, pre = settings
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(META.format(guid=guid, load=load, fmt=fmt, q=q, pre=pre))


def write_wav(path, x, sr, rng):
    if not np.all(np.isfinite(x)):
        raise ValueError(os.path.basename(path) + ": non-finite samples")
    d = (rng.random(x.shape) - rng.random(x.shape))     # TPDF dither, +-1 LSB
    q = np.clip(np.round(x * 32767.0 + d), -32768, 32767).astype(np.int16)
    wavfile.write(path, sr, q)


def analyse(path, loop):
    sr, q = wavfile.read(path)
    x = q.astype(np.float64) / 32768.0
    ch = 1 if x.ndim == 1 else x.shape[1]
    xs = x if x.ndim == 2 else x[:, None]
    r = {"sr": sr, "ch": ch, "dur": xs.shape[0] / sr, "kb": os.path.getsize(path) / 1024.0,
         "peak": todb(peak(xs)), "rms": todb(rms(xs)), "dc": float(np.max(np.abs(xs.mean(0)))),
         "nan": bool(np.isnan(x).any())}
    if loop:
        d = np.abs(np.diff(xs, axis=0))
        jump = np.abs(xs[0] - xs[-1])
        r["seam"] = float(np.max(jump / (np.percentile(d, 99.9, axis=0) + 1e-9)))
        # Click detector: high-passed energy in the 128 samples straddling the seam vs. the louder of the
        # two neighbouring 2 k-sample contexts (a click spikes here; a downbeat or an event tail does not).
        h = hp(np.concatenate([xs[-8192:], xs[:8192]], 0), 3000.0, sr, 2)
        c = 8192
        seam = np.mean(h[c - 64:c + 64] ** 2)
        ctx = max(np.mean(h[c - 2048:c - 64] ** 2), np.mean(h[c + 64:c + 2048] ** 2))
        r["seam_hf"] = float(seam / (ctx + 1e-15))
        a, b = xs[:int(0.05 * sr)], xs[-int(0.05 * sr):]
        r["seam_lvl"] = abs(todb(rms(a)) - todb(rms(b)))
    return r


def verdict(name, kind, r):
    bad = []
    if r["nan"]:
        bad.append("NaN")
    if r["peak"] >= -1.0:
        bad.append("peak %.2f dBFS" % r["peak"])
    if r["dc"] > 1e-3:
        bad.append("DC %.4f" % r["dc"])
    lo, hi = (-34, -12) if kind in ("bed", "music") else (-40, -8)
    if not (lo <= r["rms"] <= hi):
        bad.append("RMS %.1f dBFS outside [%d, %d]" % (r["rms"], lo, hi))
    if "seam" in r:
        if r["seam"] > 1.0:
            bad.append("seam jump x%.2f" % r["seam"])
        if r["seam_hf"] > 4.0:
            bad.append("seam HF x%.1f" % r["seam_hf"])
        # Continuous textures must not change level across the seam; music may (bar 16 fill -> bar 1 downbeat).
        if kind != "music" and r["seam_lvl"] > 3.0:
            bad.append("seam level %.1f dB" % r["seam_lvl"])
    return bad


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("only", nargs="*", help="asset name prefixes to build (default: all)")
    ap.add_argument("--check", action="store_true", help="verify files on disk without writing")
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--no-meta", action="store_true", help="do not write .meta files")
    ap.add_argument("--meta-only", action="store_true", help="(re)write .meta files only, then verify")
    ap.add_argument("--out", help="write somewhere else (test runs); default Assets/Resonance/Resources/Audio")
    args = ap.parse_args()
    global OUT_DIR
    if args.out:
        OUT_DIR = os.path.abspath(args.out)
    if args.list:
        for a in ASSETS:
            print("%-24s %-8s %5d Hz %s" % (a.name, a.kind, a.sr, "loop" if a.loop else ""))
        return 0
    sel = [a for a in ASSETS if not args.only or any(a.name.startswith(p) for p in args.only)]
    os.makedirs(OUT_DIR, exist_ok=True)
    rows, failures, total = [], 0, 0.0
    t_all = time.time()
    for a in sel:
        path = os.path.join(OUT_DIR, a.name + ".wav")
        took = 0.0
        if args.meta_only:
            if a.meta and os.path.exists(path):
                write_meta(path, a.meta)
        elif not args.check:
            t0 = time.time()
            rng = np.random.default_rng([SEED, zlib.crc32(a.name.encode())])
            x = a.fn(a, rng)
            write_wav(path, x, a.sr, rng)
            if a.meta and not args.no_meta:
                write_meta(path, a.meta)
            took = time.time() - t0
        if not os.path.exists(path):
            print("%-24s MISSING" % a.name)
            failures += 1
            continue
        r = analyse(path, a.loop)
        bad = verdict(a.name, a.kind, r)
        failures += bool(bad)
        total += r["kb"]
        seam = ("seam x%.2f hf x%.2f lvl %.1fdB" % (r["seam"], r["seam_hf"], r["seam_lvl"])) if "seam" in r else ""
        rows.append("%-24s %-7s %5d Hz %d ch %6.2f s %7.0f KB  peak %6.2f  rms %6.1f  dc %.5f  %-32s %s%s" % (
            a.name, a.kind, r["sr"], r["ch"], r["dur"], r["kb"], r["peak"], r["rms"], r["dc"], seam,
            "OK" if not bad else "FAIL: " + "; ".join(bad), ("  (%.1fs)" % took) if took else ""))
        print(rows[-1], flush=True)
    print("-" * 100)
    print("%d assets, %.2f MB, %d failing checks, %.0f s" % (len(rows), total / 1024.0, failures, time.time() - t_all))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
