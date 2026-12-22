"""Lectura y generación de timecode SMPTE en audio (LTC)."""
import numpy as np

SYNC = 0xBFFC  # palabra de sincronía, primer bit recibido = bit 0


class LTCDecoder:
    """Recibe bloques de audio mono y devuelve los cuadros de timecode leídos."""

    def __init__(self, samplerate):
        self.sr = samplerate
        self.reset()

    def reset(self):
        self.level = 0      # último estado (+1 / -1)
        self.pos = 0        # muestras procesadas
        self.last_edge = 0
        self.half = False
        self.reg = 0
        self.nbits = 0
        self.peak = 0.0
        self.dc = 0.0
        self.last_sync = None
        self.fps = None

    def feed(self, x):
        x = np.asarray(x, dtype=np.float32)
        n = len(x)
        if not n:
            return []
        self.dc += (float(x.mean()) - self.dc) * min(1.0, n / (self.sr * 0.2))
        x = x - self.dc
        pk = float(np.abs(x).max())
        self.peak = max(pk, self.peak * 0.5 ** (n / (self.sr * 0.1)))
        out = []
        if self.peak > 0.002:
            th = self.peak * 0.2
            idx = np.flatnonzero(np.abs(x) > th)
            if len(idx):
                s = np.where(x[idx] > 0, 1, -1)
                prev = np.concatenate(([self.level], s[:-1]))
                for e in idx[s != prev].tolist():
                    self._edge(self.pos + e, out)
                self.level = int(s[-1])
        self.pos += n
        return out

    def _edge(self, at, out):
        d = at - self.last_edge
        self.last_edge = at
        if d > self.sr / 1400 or d < self.sr / 8000:   # no es LTC
            self.half = False
            self.nbits = 0
            return
        if d > self.sr / 3000:
            self.half = False
            bit = 0
        elif self.half:
            self.half = False
            bit = 1
        else:
            self.half = True
            return
        self.reg = (self.reg >> 1) | (bit << 79)
        self.nbits += 1
        if self.nbits >= 80 and (self.reg >> 64) == SYNC:
            self.nbits = 0
            f = self._parse(at)
            if f:
                out.append(f)

    def _parse(self, at):
        r = self.reg
        g = lambda b, m: (r >> b) & m
        f = g(0, 15) + 10 * g(8, 3)
        s = g(16, 15) + 10 * g(24, 7)
        m = g(32, 15) + 10 * g(40, 7)
        h = g(48, 15) + 10 * g(56, 3)
        if self.last_sync is not None:
            real = self.sr / (at - self.last_sync)
            for nominal in (24, 25, 30):
                if abs(real - nominal) < 0.45:
                    self.fps = nominal
        self.last_sync = at
        if h > 23 or m > 59 or s > 59 or f > 29:
            return None
        return h, m, s, f


def frame_bits(h, m, s, f):
    v = (f % 10) | (f // 10) << 8 | (s % 10) << 16 | (s // 10) << 24
    v |= (m % 10) << 32 | (m // 10) << 40 | (h % 10) << 48 | (h // 10) << 56
    v |= SYNC << 64
    if bin(v).count("1") % 2:
        v |= 1 << 27
    return [(v >> i) & 1 for i in range(80)]


class LTCGenerator:
    """Genera LTC continuo. Se usa en el simulador."""

    def __init__(self, samplerate, fps=30, start=(1, 0, 0, 0)):
        # 29.97 numera los cuadros como 30, pero corre un poco más lento
        self.sr, self.real, self.fps = samplerate, 30 / 1.001 if fps == 29.97 else fps, round(fps)
        fps = self.fps
        self.buf = np.zeros(0, np.float32)
        h, m, s, f = start
        self.n = (h * 3600 + m * 60 + s) * fps + f
        self.t = 0.0
        self.done = 0
        self.level = 1

    def frame(self):
        fps = self.fps
        s, f = divmod(self.n % (86400 * fps), fps)
        bits = frame_bits(s // 3600, s // 60 % 60, s % 60, f)
        self.n += 1
        T = self.sr / (self.real * 80)
        parts = []
        for b in bits:
            for step in ((T / 2, T / 2) if b else (T,)):
                self.level = -self.level
                self.t += step
                k = round(self.t) - self.done
                self.done += k
                parts.append(np.full(k, self.level, np.float32))
        return np.concatenate(parts) * 0.5

    def read(self, n):
        """Entrega exactamente n muestras."""
        while len(self.buf) < n:
            self.buf = np.concatenate((self.buf, self.frame()))
        out, self.buf = self.buf[:n], self.buf[n:]
        return out
