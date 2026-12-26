#!/usr/bin/env python3
"""Local HTTP server for the SharpExplorer vs rustyfiles Q&A board.

Serves static files from this directory and exposes GET/POST /api/decisions so
browser localStorage answers automatically persist to decisions.json on disk.
Zero external dependencies (Python stdlib only).
"""
from __future__ import annotations

import json
import os
from datetime import datetime, timezone
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse

HOST = "127.0.0.1"
PORT = 8089
BASE_DIR = Path(__file__).resolve().parent
DECISIONS_PATH = BASE_DIR / "decisions.json"
MAX_BODY_BYTES = 2 * 1024 * 1024  # 2 MiB


def is_answered_entry(entry: object) -> bool:
    if not isinstance(entry, dict):
        return False
    note = entry.get("note")
    return bool(
        entry.get("priority")
        or entry.get("designAnswer")
        or entry.get("implId")
        or entry.get("implemented")
        or (isinstance(note, str) and note.strip())
    )


class GapQaHandler(SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=str(BASE_DIR), **kwargs)

    def end_headers(self):
        parsed_path = urlparse(self.path).path
        if (
            parsed_path == "/"
            or parsed_path.startswith("/api/")
            or parsed_path.endswith((".html", ".js", ".css", ".json"))
        ):
            self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def _send_json(self, status: int, payload: dict) -> None:
        raw = json.dumps(payload, ensure_ascii=False, indent=2).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        if urlparse(self.path).path == "/api/decisions":
            if DECISIONS_PATH.exists():
                try:
                    data = json.loads(DECISIONS_PATH.read_text(encoding="utf-8"))
                    if not isinstance(data, dict):
                        data = {"decisions": {}, "updatedAt": None}
                    if not isinstance(data.get("decisions"), dict):
                        data["decisions"] = {}
                    self._send_json(200, data)
                    return
                except Exception as exc:
                    self._send_json(500, {"ok": False, "error": f"Failed to read decisions.json: {exc}"})
                    return
            self._send_json(200, {"decisions": {}, "updatedAt": None})
            return
        super().do_GET()

    def do_POST(self):
        if urlparse(self.path).path != "/api/decisions":
            self._send_json(404, {"ok": False, "error": "Not found"})
            return

        length_hdr = self.headers.get("Content-Length", "")
        try:
            length = int(length_hdr)
        except ValueError:
            self._send_json(400, {"ok": False, "error": "Invalid Content-Length"})
            return
        if length < 0 or length > MAX_BODY_BYTES:
            self._send_json(413, {"ok": False, "error": "Payload too large"})
            return

        body = self.rfile.read(length)
        try:
            parsed = json.loads(body.decode("utf-8"))
        except Exception:
            self._send_json(400, {"ok": False, "error": "Invalid JSON body"})
            return

        if not isinstance(parsed, dict) or not isinstance(parsed.get("decisions"), dict):
            self._send_json(400, {"ok": False, "error": "Expected JSON object with 'decisions' dict"})
            return

        decisions = parsed["decisions"]
        theme = parsed.get("theme") if parsed.get("theme") in ("dark", "light") else None
        updated_at = parsed.get("updatedAt")
        if not isinstance(updated_at, str) or not updated_at:
            updated_at = datetime.now(timezone.utc).isoformat()

        doc: dict = {"decisions": decisions, "updatedAt": updated_at}
        if theme is not None:
            doc["theme"] = theme

        tmp_path = DECISIONS_PATH.with_name(DECISIONS_PATH.name + ".tmp")
        try:
            tmp_path.write_text(json.dumps(doc, ensure_ascii=False, indent=2), encoding="utf-8")
            os.replace(tmp_path, DECISIONS_PATH)
        except Exception as exc:
            try:
                if tmp_path.exists():
                    tmp_path.unlink()
            except OSError:
                pass
            self._send_json(500, {"ok": False, "error": f"Failed to save decisions.json: {exc}"})
            return

        saved_count = sum(1 for v in decisions.values() if is_answered_entry(v))
        self._send_json(200, {"ok": True, "savedCount": saved_count})

    def log_message(self, format: str, *args):
        super().log_message(format, *args)


class ReusableThreadingHTTPServer(ThreadingHTTPServer):
    allow_reuse_address = True


def main() -> None:
    server = ReusableThreadingHTTPServer((HOST, PORT), GapQaHandler)
    print(f"Serving {BASE_DIR} at http://{HOST}:{PORT}/ (auto-sync -> {DECISIONS_PATH.name})", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
