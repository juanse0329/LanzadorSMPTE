"""Conexión con Resolume Arena (servidor web / REST API, versión 7.8 o superior)."""
import http.client
import json
import threading
import time


class ArenaError(Exception):
    pass


def _val(p):
    return p.get("value") if isinstance(p, dict) else p


class Arena:
    def __init__(self, host="127.0.0.1", port=8080):
        self.host, self.port = host, port
        self.items, self.deck, self.at = [], None, 0
        self.ok, self.error = False, "Sin conectar"
        self.lock = threading.Lock()

    def _req(self, method, path, timeout):
        c = http.client.HTTPConnection(self.host, self.port, timeout=timeout)
        try:
            c.request(method, "/api/v1" + path)
            r = c.getresponse()
            return r.status, r.read()
        finally:
            c.close()

    def refresh(self, timeout=3):
        with self.lock:
            try:
                st, body = self._req("GET", "/composition", timeout)
                if st != 200:
                    raise ArenaError(f"Arena respondió {st}")
                self.items, self.deck = self.read(json.loads(body))
                self.at, self.ok, self.error = time.monotonic(), True, None
            except (OSError, http.client.HTTPException, ValueError, ArenaError) as e:
                self.ok, self.error = False, f"No hay conexión con Arena: {e}"
        return self.ok

    @staticmethod
    def read(comp):
        out = []

        def add(kind, o, where, parent="", path=None):
            state = str(_val(o.get("connected")) or "")
            name = _val(o.get("name")) or ""
            if kind == "clip" and (not name or state == "Empty"):
                return
            out.append(dict(kind=kind, id=o.get("id"), name=name, parent=parent, where=where,
                            on=state.startswith("Connected"), path=path))

        label = lambda o, i, d: (_val(o.get("name")) or d).replace("#", str(i))
        for i, l in enumerate(comp.get("layers") or [], 1):
            for j, c in enumerate(l.get("clips") or [], 1):
                add("clip", c, f"{label(l, i, 'Layer #')} · posición {j}",
                    path=f"/composition/clips/by-id/{c.get('id')}/connect")
        cols = comp.get("columns") or []
        for i, c in enumerate(cols, 1):
            add("column", c, f"posición {i}", path=f"/composition/columns/by-id/{c.get('id')}/connect")
        for g, grp in enumerate(comp.get("layergroups") or [], 1):
            gname = _val(grp.get("name")) or "Group #"
            gcols = grp.get("columns")
            if gcols:
                for i, c in enumerate(gcols, 1):
                    add("group", c, f"{gname.replace('#', str(g))} · posición {i}", gname,
                        f"/composition/columns/by-id/{c.get('id')}/connect")
            else:  # versiones que no publican las columnas del grupo: solo por posición
                for i in range(1, len(cols) + 1):
                    add("group", {"name": {"value": f"Columna {i}"}},
                        f"{gname.replace('#', str(g))} · posición {i}", gname,
                        f"/composition/layergroups/{g}/columns/{i}/connect")
        deck = next((_val(d.get("name")) for d in comp.get("decks") or [] if _val(d.get("selected"))), None)
        return out, deck

    def resolve(self, target):
        """Busca por NOMBRE. El id solo desempata nombres repetidos."""
        hits = [i for i in self.items if (i["kind"], i["name"], i["parent"]) ==
                (target["kind"], target["name"], target.get("parent", ""))]
        if len(hits) > 1:
            same = [i for i in hits if i["id"] is not None and i["id"] == target.get("id")]
            if len(same) != 1:
                return None, "nombre repetido"
            hits = same
        if not hits:
            return None, "no está en el deck activo"
        return hits[0], None

    def fire(self, target):
        """Devuelve 'lanzado' o 'ya estaba activo'. Error -> ArenaError."""
        if time.monotonic() - self.at > 1:
            self.refresh(1.5)      # posiciones frescas; si falla, usa las últimas conocidas
        for attempt in (1, 2):
            item, why = self.resolve(target)
            if not item:
                raise ArenaError(why)
            if item["on"]:
                return "ya estaba activo"
            try:
                # sin cuerpo = un clic completo (presionar y soltar)
                st, _ = self._req("POST", item["path"], 2)
            except ConnectionRefusedError:
                st = "sin conexión"
            except (OSError, http.client.HTTPException) as e:
                raise ArenaError(f"sin confirmación de Arena ({e})")
            if st in (200, 204):
                self.at = 0
                return "lanzado"
            time.sleep(0.2)
            self.refresh(1.5)
        raise ArenaError(f"Arena respondió {st}")
