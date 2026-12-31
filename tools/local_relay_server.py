"""Tiny ntfy-compatible WebSocket/HTTP relay for reconnect tests.

Run:  python tools/local_relay_server.py 18999
Then: $env:CODEBRIDGE_TEST_RECONNECT = 'http://127.0.0.1:18999'
      dotnet run --project src/CodeBridge.Tests/CodeBridge.Tests.csproj

Not for production use: it keeps everything in memory, accepts anything, and
exists to exercise NtfyRelayClient's connect/reconnect/dedupe paths.
"""
import asyncio
import json
import sys
import time
import uuid

from aiohttp import web

STORE = {}
SOCKETS = {}


async def publish(request):
    topic = request.match_info["topic"]
    raw = await request.read()
    event = {
        "id": uuid.uuid4().hex[:12],
        "time": int(time.time()),
        "event": "message",
        "topic": topic,
        "message": raw.decode("utf-8", "replace"),
    }
    STORE.setdefault(topic, []).append(event)
    for socket in list(SOCKETS.get(topic, [])):
        try:
            await socket.send_str(json.dumps(event))
        except Exception:
            pass
    return web.json_response(event)


async def websocket_handler(request):
    topic = request.match_info["topic"]
    socket = web.WebSocketResponse(heartbeat=30)
    await socket.prepare(request)
    SOCKETS.setdefault(topic, set()).add(socket)
    try:
        since_raw = request.query.get("since")
        if since_raw is not None:
            try:
                since = int(since_raw)
            except ValueError:
                since = None
            if since is not None:
                for event in STORE.get(topic, []):
                    if event["time"] >= since:
                        await socket.send_str(json.dumps(event))
        await socket.send_str(json.dumps({
            "id": uuid.uuid4().hex[:12],
            "time": int(time.time()),
            "event": "open",
            "topic": topic,
        }))
        async for _ in socket:
            pass
    finally:
        SOCKETS.get(topic, set()).discard(socket)
    return socket


async def close_websockets(request):
    closed = 0
    for topic_sockets in list(SOCKETS.values()):
        for socket in list(topic_sockets):
            try:
                await socket.close(code=1011, message=b"test drop")
                closed += 1
            except Exception:
                pass
    return web.json_response({"closed": closed})


def main():
    port = int(sys.argv[1]) if len(sys.argv) > 1 else 18999
    app = web.Application()
    app.router.add_post("/_control/close", close_websockets)
    app.router.add_post("/{topic}", publish)
    app.router.add_get("/{topic}/ws", websocket_handler)
    print(f"local relay on http://127.0.0.1:{port}", flush=True)
    web.run_app(app, host="127.0.0.1", port=port, print=None)


if __name__ == "__main__":
    main()
