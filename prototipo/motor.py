"""Decide cuándo lanzar. No sabe nada de audio ni de Arena, para poder probarlo."""
import re

TC = re.compile(r"^(\d{1,2}):(\d{1,2}):(\d{1,2})(?:[:;.](\d{1,2}))?$")


def parse_tc(text):
    m = TC.match(str(text).strip())
    if not m:
        raise ValueError(f"Timecode no válido: {text!r}. Usa HH:MM:SS:FF")
    h, mi, s, f = (int(v or 0) for v in m.groups())
    if h > 23 or mi > 59 or s > 59 or f > 29:
        raise ValueError(f"Timecode fuera de rango: {text}")
    return h, mi, s, f


def fmt(tc):
    return "%02d:%02d:%02d:%02d" % tuple(tc)


def secs(tc, fps):
    h, m, s, f = tc
    return h * 3600 + m * 60 + s + f / fps


class Engine:
    LOSS = 0.5        # segundos sin cuadros = sin señal
    BACK = 2.0        # retroceso que cuenta como "reiniciaron la canción"

    def __init__(self, launch, log):
        self.launch, self.log = launch, log
        self.cues = []
        self.fps = 30
        self.armed = False
        self.stable_s = 0.3
        self.max_s = 600
        self.current = None      # id del cue en el que estamos
        self.last = None         # último timecode estable, en segundos
        self.prev = None
        self.prev_t = None
        self.count = 0
        self.tc = None
        self.lost = True

    def set_cues(self, cues):
        self.cues = sorted(cues, key=lambda c: parse_tc(c["start"]))
        # editar la lista en vivo nunca dispara nada por sí solo
        if self.last is not None:
            c = self.find(self.last)
            self.current = c["id"] if c else None

    def window(self, i):
        c = self.cues[i]
        a = secs(parse_tc(c["start"]), self.fps)
        b = secs(parse_tc(c["end"]), self.fps) if c.get("end") else a + self.max_s
        if i + 1 < len(self.cues):
            b = min(b, secs(parse_tc(self.cues[i + 1]["start"]), self.fps))
        return a, b

    def find(self, t):
        for i in range(len(self.cues) - 1, -1, -1):
            a, b = self.window(i)
            if t >= a - 1e-6:
                return self.cues[i] if t < b - 1e-6 else None
        return None

    def next_in(self):
        if self.last is None or self.lost:
            return None, None
        for i, c in enumerate(self.cues):
            a, _ = self.window(i)
            if a > self.last:
                return c, a - self.last
        return None, None

    def tick(self, now):
        if not self.lost and self.prev_t is not None and now - self.prev_t > self.LOSS:
            self.lost = True
            self.count = 0
            self.log("aviso", "Se perdió la señal SMPTE. No se lanza ni se detiene nada.")

    def frame(self, tc, now, fps=None):
        self.tick(now)
        if fps:
            self.fps = fps
        t = secs(tc, self.fps)
        if self.prev is not None and 0 < t - self.prev <= 4.5 / self.fps and self.count:
            self.count += 1
        else:
            self.count = 1
        self.prev, self.prev_t, self.tc = t, now, tc
        if self.count < max(3, round(self.stable_s * self.fps)):
            return
        if self.lost:
            self.lost = False
            self.log("info", f"Señal SMPTE estable en {fmt(tc)} ({self.fps} fps)")
        self._stable(t)

    def _stable(self, t):
        back = self.last is not None and t < self.last - self.BACK
        self.last = t
        cue = self.find(t)
        cid = cue["id"] if cue else None
        changed = cid != self.current
        self.current = cid
        if not cue or not (changed or back):
            return
        if self.armed:
            self.launch(cue, "automático")
        else:
            self.log("aviso", f"BLOQUEADO: no se lanzó «{cue['name']}»")
