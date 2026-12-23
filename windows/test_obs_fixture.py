"""Local obs-websocket v5 fixture: real framing/auth, delayed transitions, no OBS installation."""
import base64
import hashlib
import json
from pathlib import Path
import socketserver
import struct
import sys
import threading

lock = threading.Lock()
state = {"active": False, "starts": 0, "stops": 0, "connections": 0, "disconnects": 0, "clean_closes": 0}
output_file = None
salt, challenge = "test-salt", "test-challenge"
password = "fixture-password"


def state_path():
    return Path(output_file or sys.argv[2])


def panel_response(request):
    name = request['requestType']
    fields = request.get('requestData', {})
    state.setdefault('scene', 'Program')
    state.setdefault('sources', {1: True, 2: False, 3: True, 4: True, 5: True})
    if name == 'GetSceneList':
        return {'currentProgramSceneName': state['scene'], 'scenes': [{'sceneName': 'Backup'}, {'sceneName': 'Program'}]}
    if name == 'SetCurrentProgramScene':
        assert fields['sceneName'] in ('Program', 'Backup')
        state['scene'] = fields['sceneName']
        return {}
    if name in ('GetSceneItemList', 'GetGroupSceneItemList'):
        group = name == 'GetGroupSceneItemList'
        assert fields['sceneName'] in ('Program', 'Backup', 'Cameras')
        choices = [(5, 'NestedCam', 'dshow_input', False)] if group else [
            (4, 'Cameras', 'group', True), (3, 'Overlay', 'image_source', False),
            (2, 'Camera 2', 'dshow_input', False), (1, 'Camera 1', 'dshow_input', False)]
        return {'sceneItems': [{'sourceName': label, 'inputKind': kind, 'isGroup': grouped,
                               'sceneItemId': key, 'sceneItemEnabled': state['sources'][key]}
                              for key, label, kind, grouped in choices]}
    if name == 'SetSceneItemEnabled':
        key = fields['sceneItemId']
        if state.get('fail_item') == key:
            state.pop('fail_item')
            raise ValueError('Injected source switch failure')
        state['sources'][key] = fields['sceneItemEnabled']
        state['source_changes'] = state.get('source_changes', 0) + 1
        return {}
    return None


def digest(value):
    return base64.b64encode(hashlib.sha256(value.encode()).digest()).decode()


class Handler(socketserver.StreamRequestHandler):
    def receive(self):
        header = self.rfile.read(2)
        if len(header) != 2:
            raise EOFError
        opcode, size = header[0] & 15, header[1] & 127
        if size == 126:
            size = struct.unpack("!H", self.rfile.read(2))[0]
        elif size == 127:
            size = struct.unpack("!Q", self.rfile.read(8))[0]
        if size > 65536:
            raise ValueError("oversize request")
        mask = self.rfile.read(4) if header[1] & 128 else None
        raw = self.rfile.read(size)
        if mask:
            raw = bytes(value ^ mask[i % 4] for i, value in enumerate(raw))
        if opcode == 8:
            self.wfile.write(bytes([0x88,len(raw)])+raw);self.wfile.flush()
            with lock:
                state['clean_closes']+=1
                state_path().write_text(json.dumps(state))
            raise EOFError
        if opcode in (9,10):
            if opcode==9:self.wfile.write(bytes([0x8a,len(raw)])+raw);self.wfile.flush()
            return self.receive()
        return json.loads(raw)

    def send(self, value):
        raw = json.dumps(value).encode()
        header = bytes([0x81, len(raw)]) if len(raw) < 126 else bytes([0x81, 126]) + struct.pack("!H", len(raw))
        self.wfile.write(header + raw)
        self.wfile.flush()

    def handle(self):
        self.connection.settimeout(10)
        try:
            headers = {}
            while line := self.rfile.readline():
                if line == b"\r\n":
                    break
                if b":" in line:
                    name, value = line.decode().split(":", 1)
                    headers[name.lower()] = value.strip()
            accept = base64.b64encode(hashlib.sha1((headers["sec-websocket-key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()).decode()
            self.wfile.write(f"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n".encode())
            with lock:
                state['connections']+=1
                state_path().write_text(json.dumps(state))
            self.send({"op": 0, "d": {"rpcVersion": 1, "authentication": {"salt": salt, "challenge": challenge}}})
            identify = self.receive()
            if identify["d"].get("authentication") != digest(digest(password + salt) + challenge):
                reason = struct.pack('!H', 4009) + b'Authentication failed'
                self.wfile.write(bytes([0x88, len(reason)]) + reason)
                self.wfile.flush()
                return
            self.send({"op": 2, "d": {"negotiatedRpcVersion": 1}})
            while True:
                request = self.receive()["d"]
                name = request["requestType"]
                with lock:
                    status = {'result': True, 'code': 100}
                    if name == "StartStream":
                        state["active"] = True
                        state["starts"] += 1
                    elif name == "StopStream":
                        state["active"] = False
                        state["stops"] += 1
                    try:
                        response = {"outputActive": state["active"], "outputReconnecting": False} if name == "GetStreamStatus" else panel_response(request) or {}
                    except ValueError:
                        status = {'result': False, 'code': 500}
                        response = {}
                    state_path().write_text(json.dumps(state))
                self.send({"op": 7, "d": {"requestId": request["requestId"], "requestStatus": status, "responseData": response}})
        except (EOFError, ConnectionError, TimeoutError):
            pass
        finally:
            with lock:
                state['disconnects']+=1
                state_path().write_text(json.dumps(state))


if __name__ == "__main__":
    with socketserver.ThreadingTCPServer(("127.0.0.1", 0), Handler) as server:
        server.daemon_threads = True
        Path(sys.argv[1]).write_text(str(server.server_address[1]))
        server.serve_forever()
