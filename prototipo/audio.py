"""Entrada de audio. Todo lo de ASIO ocurre en un único hilo, porque el driver lo exige."""
import os
import queue
import threading
import time

import numpy as np

from ltc import LTCDecoder, LTCGenerator

os.environ["SD_ENABLE_ASIO"] = "1"   # antes de importar sounddevice
SIM = {"name": "Simulador SMPTE (sin tarjeta)", "api": "Prueba", "channels": 1}


class Audio(threading.Thread):
    def __init__(self, on_frame, log):
        super().__init__(daemon=True)
        self.on_frame, self.log = on_frame, log
        self.cmd = queue.Queue()
        self.blocks = queue.Queue(maxsize=400)
        self.devices, self.outputs = [SIM], []
        self.want = None           # entrada: (nombre, api, canal)
        self.want_out = None       # salida del simulador: (nombre, api, canal)
        self.status, self.out_status = "Sin entrada", "Solo dentro de la app"
        self.level = 0.0
        self.sd = None
        self.streams = []
        self.source = None         # generador que está sonando
        self.out_sr = None         # frecuencia de la salida abierta
        self.last_block = self.last_out = 0
        self.gen = 0
        threading.Thread(target=self._decode, daemon=True).start()

    def select(self, name, api, channel):
        self.cmd.put(("in", (name, api, int(channel))))

    def select_out(self, name, api, channel):
        self.cmd.put(("out", (name, api, int(channel)) if name else None))

    def rescan(self):
        self.cmd.put(("scan", None))

    def simulate(self, tc, fps):
        self.cmd.put(("sim", (tc, fps)))

    def internal(self):
        return bool(self.want and self.want[0] == SIM["name"])

    # --- hilo dueño del driver ---
    def run(self):
        try:
            import sounddevice as sd
            self.sd = sd
            self._scan(False)
        except Exception as e:
            self.status = f"Audio no disponible: {e}"
            self.log("error", self.status)
        retry = 0
        while True:
            free = self.source and not self.out_sr   # sin salida, el reloj es el del computador
            try:
                what, arg = self.cmd.get(timeout=0.02 if free else 0.3)
            except queue.Empty:
                what = None
            if what == "in":
                self.want = arg
                self._open()
            elif what == "out":
                self.want_out = arg
                self._open()
            elif what == "scan":
                self._close()
                self._scan(True)
                self._open()
            elif what == "sim":
                self._simulate(*arg)
            now = time.monotonic()
            if self.source and not self.out_sr:
                n = int((now - self.t0) * 48000) - self.sent
                if n > 0:
                    self.sent += n
                    self._push(self.source.read(n), 48000)
            if now > retry:
                dead_in = self.want and not self.internal() and now - self.last_block > 3
                # con una entrada real abierta, un fallo de la salida nunca la toca
                dead_out = self.want_out and (self.internal() or not self.want) and now - self.last_out > 3
                if dead_in or dead_out:
                    retry = now + 4
                    if self.streams:
                        self.log("error", "La tarjeta dejó de responder. Reintentando…")
                    self._open()

    def _simulate(self, tc, fps):
        if not tc:
            self.source = None
        elif self.want_out and not self.out_sr:
            self.log("error", f"El simulador no arrancó: {self.out_status}")
        elif not self.want_out and not self.internal():
            self.log("error", "El simulador no arrancó: elige una salida, o el simulador como entrada")
        else:
            self.t0, self.sent = time.monotonic(), 0
            self.source = LTCGenerator(self.out_sr or 48000, fps, tc)

    def _scan(self, again):
        if not self.sd:
            return
        try:
            if again:
                self.sd._terminate()
                self.sd._initialize()
            apis = self.sd.query_hostapis()

            def listing(key):
                devs = [{"name": d["name"], "api": apis[d["hostapi"]]["name"], "channels": d[key]}
                        for d in self.sd.query_devices() if d[key] > 0]
                return sorted(devs, key=lambda d: (d["api"] != "ASIO", "soundgrid" not in d["name"].lower()))
            self.devices = listing("max_input_channels") + [SIM]
            self.outputs = listing("max_output_channels")
        except Exception as e:
            self.log("error", f"No se pudieron listar las tarjetas: {e}")

    def _close(self):
        self.gen += 1
        self.source = self.out_sr = None    # cambiar de tarjeta siempre detiene el simulador
        old, self.streams = self.streams, []
        for s in old:
            try:
                s.close()
            except Exception:
                pass

    def _find(self, want, key):
        name, api, ch = want
        apis = self.sd.query_hostapis()
        for i, d in enumerate(self.sd.query_devices()):
            if d["name"] == name and apis[d["hostapi"]]["name"] == api and d[key] > 0:
                if ch > d[key]:
                    raise ValueError(f"«{name}» solo tiene {d[key]} canales")
                asio = api == "ASIO"
                return dict(device=i, sr=d["default_samplerate"], channels=1 if asio else ch,
                            col=0 if asio else ch - 1,
                            extra=self.sd.AsioSettings(channel_selectors=[ch - 1]) if asio else None)
        raise ValueError(f"no encuentro «{name}»")

    def _open(self):
        self._close()
        self.last_block = self.last_out = time.monotonic()
        self.status = "Simulador listo" if self.internal() else "Sin entrada"
        self.out_status = "Solo dentro de la app"
        real_in = self.want if self.want and not self.internal() else None
        out = self.want_out
        if not self.sd:
            if real_in or out:
                self.status = self.out_status = "Audio no disponible"
            return
        # ASIO admite un solo flujo por programa: entrada y salida van juntas
        both = real_in and out and real_in[1] == out[1] == "ASIO"
        if both and real_in[0] != out[0]:
            self.out_status = "Con ASIO, la entrada y la salida deben ser la misma tarjeta"
            self.log("error", self.out_status)
            out, both = None, False
        gen = self.gen

        def common(i):
            return dict(device=i["device"], channels=i["channels"], extra_settings=i["extra"],
                        samplerate=i["sr"], dtype="float32")
        i = o = None
        if real_in:
            try:
                i = self._find(real_in, "max_input_channels")
            except Exception as e:
                self._failed("status", "la entrada", e)
        if out:
            try:
                o = self._find(out, "max_output_channels")
            except Exception as e:
                self._failed("out_status", "la salida", e)

        def cb_in(x, n, t, st):
            if gen == self.gen:
                self._push(x[:, i["col"]].copy(), i["sr"])

        def cb_out(y, n, t, st):
            y.fill(0)
            if gen != self.gen:
                return
            self.last_out = time.monotonic()
            src = self.source
            if src:
                x = src.read(n)
                y[:, o["col"]] = x
                if self.internal():
                    self._push(x.copy(), o["sr"])

        def cb_both(x, y, n, t, st):
            cb_in(x, n, t, st)
            cb_out(y, n, t, st)

        if both and i and o:
            try:
                a, b = common(i), common(o)
                kw = {k: (a[k], b[k]) for k in ("device", "channels", "extra_settings")}
                self._start(self.sd.Stream(samplerate=i["sr"], dtype="float32", callback=cb_both, **kw))
                self._opened_in(real_in, i)
                self._opened_out(out, o)
                return
            except Exception as e:
                self._failed("out_status", "la salida junto con la entrada", e)
                for st in self.streams:
                    st.close()
                self.streams, o = [], None     # la entrada es lo importante: se abre sola
        if i:
            try:
                self._start(self.sd.InputStream(callback=cb_in, **common(i)))
                self._opened_in(real_in, i)
            except Exception as e:
                self._failed("status", "la entrada", e)
        if o:
            try:
                self._start(self.sd.OutputStream(callback=cb_out, **common(o)))
                self._opened_out(out, o)
            except Exception as e:
                self._failed("out_status", "la salida", e)

    def _start(self, stream):
        self.streams.append(stream)
        stream.start()

    def _opened_in(self, want, i):
        self.status = f"Escuchando canal {want[2]} a {i['sr'] / 1000:g} kHz"
        self.log("info", f"{want[0]}: {self.status}")

    def _opened_out(self, want, o):
        self.out_sr = o["sr"]
        self.out_status = f"Salida lista: {want[0]}, canal {want[2]}"
        self.log("info", self.out_status)

    def _failed(self, field, what, e):
        text = f"No se pudo abrir {what}: {e}"
        setattr(self, field, text)
        self.log("error", text)

    def _push(self, x, sr):
        self.last_block = time.monotonic()
        try:
            self.blocks.put_nowait((x, sr, self.gen))
        except queue.Full:
            pass

    # --- hilo que lee el timecode ---
    def _decode(self):
        dec, key = None, None
        while True:
            try:
                x, sr, gen = self.blocks.get(timeout=0.2)
            except queue.Empty:
                self.level = 0.0
                self.on_frame(None, None)
                continue
            if key != (sr, gen):
                dec, key = LTCDecoder(sr), (sr, gen)
            self.level = float(np.abs(x).max()) if len(x) else 0.0
            for tc in dec.feed(x):
                self.on_frame(tc, dec.fps)
            self.on_frame(None, None)
