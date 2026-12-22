"""Lanzador SMPTE para Resolume Arena. Abre la pantalla de control en el navegador."""
import collections
import json
import os
import queue
import sys
import threading
import time
import uuid
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from arena import Arena, ArenaError
from audio import Audio
from motor import Engine, fmt, parse_tc, secs

HERE = Path(__file__).parent
SHOW = Path(os.environ.get("SHOW_FILE", HERE / "show.json"))
PORT = int(os.environ.get("PUERTO", 8787))
DEFAULT = {"arena_host": "127.0.0.1", "arena_port": 8080, "device": None, "out": None,
           "stable_ms": 300, "max_minutes": 10, "cues": []}


class App:
    def __init__(self):
        self.lock = threading.RLock()
        self.logs = collections.deque(maxlen=200)
        self.show = dict(DEFAULT)
        if SHOW.exists():
            self.show.update(json.loads(SHOW.read_text("utf-8")))
        self.jobs = queue.Queue()
        self.engine = Engine(self.launch, self.log)
        self.arena = Arena()
        self.last_launch = None
        self.audio = Audio(self.on_frame, self.log)
        self.apply()

    def start(self):
        self.audio.start()
        for d, use in ((self.show["device"], self.audio.select), (self.show["out"], self.audio.select_out)):
            if d:
                use(d["name"], d["api"], d["channel"])
        threading.Thread(target=self.worker, daemon=True).start()
        threading.Thread(target=self.poll, daemon=True).start()

    def log(self, level, text):
        self.logs.appendleft({"t": time.strftime("%H:%M:%S"), "level": level, "text": text})

    def apply(self):
        s, e = self.show, self.engine
        self.arena.host, self.arena.port = s["arena_host"], int(s["arena_port"])
        e.stable_s, e.max_s = s["stable_ms"] / 1000, s["max_minutes"] * 60
        e.set_cues(s["cues"])

    def save(self):
        tmp = SHOW.with_suffix(".tmp")
        tmp.write_text(json.dumps(self.show, ensure_ascii=False, indent=2), "utf-8")
        if SHOW.exists():
            os.replace(SHOW, SHOW.with_suffix(".anterior.json"))
        os.replace(tmp, SHOW)

    def on_frame(self, tc, fps):
        with self.lock:
            now = time.monotonic()
            if tc:
                self.engine.frame(tc, now, fps)
            else:
                self.engine.tick(now)

    def launch(self, cue, why):
        self.jobs.put((cue, why))

    def worker(self):
        while True:
            cue, why = self.jobs.get()
            bad = False
            for t in cue["targets"]:
                try:
                    r = self.arena.fire(t)
                    self.log("ok", f"«{cue['name']}» → {t['name']}: {r} ({why})")
                except ArenaError as e:
                    bad = True
                    self.log("error", f"«{cue['name']}» → {t['name']}: NO se lanzó, {e}")
                except Exception as e:
                    bad = True
                    self.log("error", f"«{cue['name']}» → {t['name']}: error inesperado, {e}")
            self.last_launch = {"name": cue["name"], "bad": bad, "t": time.strftime("%H:%M:%S")}

    def poll(self):
        was = None
        while True:
            ok = self.arena.refresh()
            if ok != was:
                self.log("info" if ok else "error", "Arena conectado" if ok else self.arena.error)
                was = ok
            with self.lock:
                _, left = self.engine.next_in()
            time.sleep(0.6 if left is not None and left < 4 else 4)

    def state(self):
        with self.lock:
            e = self.engine
            nxt, left = e.next_in()
            cues = []
            for i, c in enumerate(e.cues):
                a, b = e.window(i)
                ts = []
                for t in c["targets"]:
                    item, why = self.arena.resolve(t) if self.arena.at or self.arena.items else (None, "Arena sin conexión")
                    ts.append({**t, "where": item["where"] if item else None, "why": why, "on": bool(item and item["on"])})
                q = round(b)
                cues.append({**c, "targets": ts, "until": "%02d:%02d:%02d" % (q // 3600, q // 60 % 60, q % 60)})
            return {"tc": fmt(e.tc) if e.tc else None, "lost": e.lost, "fps": e.fps, "armed": e.armed,
                    "current": e.current, "next": nxt and nxt["id"], "left": left, "cues": cues,
                    "audio": self.audio.status, "level": self.audio.level, "arena": self.arena.ok,
                    "arena_error": self.arena.error, "deck": self.arena.deck, "last": self.last_launch,
                    "sim": self.audio.source is not None, "out": self.audio.out_status,
                    "logs": list(self.logs)[:60]}

    def options(self):
        return {"devices": self.audio.devices, "outputs": self.audio.outputs, "settings": {k: v for k, v in self.show.items() if k != "cues"},
                "items": [{k: i[k] for k in ("kind", "id", "name", "parent", "where")} for i in self.arena.items]}

    # --- acciones de la pantalla ---
    def act(self, what, d):
        with self.lock:
            if what == "arm":
                self.engine.armed = bool(d["on"])
                self.log("info", "Lanzamiento AUTOMÁTICO" if d["on"] else "Lanzamiento BLOQUEADO")
            elif what == "launch":
                self.launch(next(c for c in self.engine.cues if c["id"] == d["id"]), "manual")
            elif what == "cue":
                self.put_cue(d)
            elif what == "delete":
                self.show["cues"] = [c for c in self.show["cues"] if c["id"] != d["id"]]
                self.apply(), self.save()
            elif what == "device":
                self.show["device"] = {"name": d["name"], "api": d["api"], "channel": max(1, int(d["channel"]))}
                self.audio.select(d["name"], d["api"], self.show["device"]["channel"])
                self.save()
            elif what == "out":
                o = {"name": d["name"], "api": d["api"], "channel": max(1, int(d["channel"]))} if d.get("name") else None
                self.show["out"] = o
                self.audio.select_out(*(o["name"], o["api"], o["channel"]) if o else (None, None, 1))
                self.save()
            elif what == "settings":
                port, ms, mx = int(d["arena_port"]), int(d["stable_ms"]), float(d["max_minutes"])
                if not (0 < port < 65536 and 100 <= ms <= 5000 and 0 < mx <= 240):
                    raise ValueError("Revisa los valores de los ajustes")
                self.show.update(arena_host=str(d["arena_host"]).strip(), arena_port=port, stable_ms=ms, max_minutes=mx)
                self.apply(), self.save()
            elif what == "rescan":
                self.audio.rescan()
            elif what == "sim":
                fps = float(d.get("fps", 30))
                if fps not in (24, 25, 29.97, 30):
                    raise ValueError("Cuadros por segundo no válidos")
                tc = parse_tc(d["tc"]) if d.get("tc") else None
                if tc and tc[3] >= fps:
                    raise ValueError("Ese cuadro no existe a esos cuadros por segundo")
                self.audio.simulate(tc, fps if fps == 29.97 else int(fps))
            else:
                raise ValueError("Acción desconocida")
        if what in ("settings", "refresh"):
            self.arena.refresh()

    def put_cue(self, d):
        start, end = fmt(parse_tc(d["start"])), ""
        if str(d.get("end") or "").strip():
            end = fmt(parse_tc(d["end"]))
            if secs(parse_tc(end), 30) <= secs(parse_tc(start), 30):
                raise ValueError("La hora final debe ser mayor que la inicial")
        targets = [{"kind": t["kind"], "name": t["name"], "parent": t.get("parent", ""), "id": t.get("id")}
                   for t in d["targets"]]
        if not targets:
            raise ValueError("Elige al menos un video, columna o grupo")
        cid = d.get("id") or uuid.uuid4().hex[:8]
        rest = [c for c in self.show["cues"] if c["id"] != cid]
        if any(c["start"] == start for c in rest):
            raise ValueError(f"Ya hay un cue en {start}")
        name = str(d.get("name") or "").strip() or targets[0]["name"]
        self.show["cues"] = rest + [{"id": cid, "name": name, "start": start, "end": end, "targets": targets}]
        self.apply(), self.save()


class Handler(BaseHTTPRequestHandler):
    app = None

    def log_message(self, *a):
        pass

    def reply(self, code, body, kind="application/json"):
        if kind == "application/json":
            body = json.dumps(body, ensure_ascii=False).encode()
        self.send_response(code)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def local(self):
        """Solo atiende a la propia pantalla, no a otras páginas abiertas en el navegador."""
        ok = {f"127.0.0.1:{PORT}", f"localhost:{PORT}"}
        origin = self.headers.get("Origin")
        if self.headers.get("Host") in ok and (not origin or origin.removeprefix("http://") in ok):
            return True
        self.reply(403, {"error": "no permitido"})
        return False

    def do_GET(self):
        if not self.local():
            return
        if self.path == "/":
            self.reply(200, (HERE / "pantalla.html").read_bytes(), "text/html")
        elif self.path == "/api/state":
            self.reply(200, self.app.state())
        elif self.path == "/api/options":
            self.reply(200, self.app.options())
        else:
            self.reply(404, {"error": "no existe"})

    def do_POST(self):
        if not self.local():
            return
        try:
            d = json.loads(self.rfile.read(int(self.headers.get("Content-Length") or 0)) or b"{}")
            self.app.act(self.path.rsplit("/", 1)[-1], d)
            self.reply(200, {"ok": True})
        except (ValueError, KeyError, TypeError, StopIteration) as e:
            self.reply(400, {"error": str(e) or "Solicitud no válida"})


class Server(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = os.name != "nt"   # en Windows permitiría dos copias a la vez


if __name__ == "__main__":
    url = f"http://127.0.0.1:{PORT}"
    try:
        server = Server(("127.0.0.1", PORT), Handler)
    except OSError:
        print("El lanzador ya está abierto. Mostrando la pantalla.")
        webbrowser.open(url)
        sys.exit()
    Handler.app = App()
    Handler.app.start()
    print(f"Lanzador SMPTE funcionando en {url}\nNo cierres esta ventana durante el show.")
    if "--sin-navegador" not in sys.argv:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
