"""A stand-in for the Anthropic Messages API, for smoke.vbs. It needs no key and answers by simple rules.

Usage: python stand_in.py [port]
"""
import json
import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


def text_of(content):
    if isinstance(content, str):
        return content
    return " ".join(b.get("text") or text_of(b.get("content") or "") for b in content if b["type"] in ("text", "tool_result"))


class StandIn(BaseHTTPRequestHandler):
    def do_POST(self):
        request = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        last = request["messages"][-1]
        said = text_of(last["content"])
        answered = isinstance(last["content"], list) and any(b["type"] == "tool_result" for b in last["content"])

        if "wrong key" in said:
            return self.answer(401, {"type": "error", "error": {"type": "authentication_error", "message": "invalid x-api-key"}})
        if "slow" in said:
            time.sleep(20)

        reason, content = "end_turn", [{"type": "text", "text": f"You said: {said}"}]
        if "cut off" in said:
            reason = "max_tokens"
        elif request.get("tools") and "weather" in said and not answered:
            reason, content = "tool_use", [{"type": "tool_use", "id": "toolu_1", "name": "get_weather", "input": {"city": "M\u00e1laga"}}]
        self.answer(200, {"id": "msg_1", "type": "message", "role": "assistant", "model": request["model"], "content": content,
                          "stop_reason": reason, "stop_sequence": None, "usage": {"input_tokens": 1, "output_tokens": 1}})

    def answer(self, status, body):
        data = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, *args):
        pass


if __name__ == "__main__":
    ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1]) if len(sys.argv) > 1 else 8099), StandIn).serve_forever()
